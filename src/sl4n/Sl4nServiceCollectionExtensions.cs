using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Sl4n;

/// <summary>Registers sl4n: the pipeline, the transport worker and the MEL provider.</summary>
public static class Sl4nServiceCollectionExtensions
{
    /// <summary>
    /// Registers sl4n, binding <see cref="Sl4nConfig"/> from configuration — usually
    /// <c>builder.Configuration.GetSection("sl4n")</c>. Native AOT safe: the binding is source
    /// generated, not reflection. The delegates (<see cref="Sl4nConfig.OnLogFailure"/>,
    /// <see cref="MaskingConfig.OnMaskingError"/>) cannot come from configuration; set them with
    /// <c>services.Configure&lt;Sl4nConfig&gt;(…)</c>.
    /// <para>A configuration that would not bind as written fails when the options are first read,
    /// at host start: a value that does not convert — inside a masking rule or a retention policy
    /// too — throws <see cref="InvalidOperationException"/>, and a <c>loggingMatrix</c> level that is
    /// not a non-empty array, a masking rule's <c>strategy</c> that is not exactly one
    /// <see cref="MaskingStrategy"/> name (a number or a comma list would bind as another strategy),
    /// or a <c>spec</c> that would not run as written (a <c>scope</c> that is not one name, a
    /// negative count, an empty <c>maskChar</c>, a list where a value goes) throws
    /// <see cref="OptionsValidationException"/>. A retention policy with more than one unit
    /// throws <see cref="Sl4nConfigurationException"/> when the services are built.</para>
    /// </summary>
    public static IServiceCollection AddSl4n(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // What Configure<Sl4nConfig>(configuration) does — bind, and reload with the configuration —
        // plus one step: "spec": {} is a spec in SyntropyLog (every character masked), but an empty
        // section does not bind, so those rules get their empty spec here. The binder appends the
        // configured rules after any already in the list (an earlier Configure, AddSl4n(Action)):
        // counted first, so each empty spec lands on its own rule.
        services.AddOptions<Sl4nConfig>().Configure(config =>
        {
            int before = config.Masking.Rules.Count;
            configuration.Bind(config);
            foreach (int position in Sl4nConfigurationValidator.RulesWithAnEmptySpec(configuration))
                if (before + position < config.Masking.Rules.Count)
                    config.Masking.Rules[before + position].Spec ??= new MaskSpec();
        });
        services.AddSingleton<IOptionsChangeTokenSource<Sl4nConfig>>(
            new ConfigurationChangeTokenSource<Sl4nConfig>(Options.DefaultName, configuration));
        services.AddSingleton<IValidateOptions<Sl4nConfig>>(new Sl4nConfigurationValidator(configuration));
        return services.AddSl4nCore();
    }

    /// <summary>
    /// Registers sl4n with configuration built in code — the way to set the delegates, and the
    /// overload for a matrix built with <see cref="MatrixBuilder"/>. Native AOT safe, as the
    /// <see cref="IConfiguration"/> one is.
    /// </summary>
    public static IServiceCollection AddSl4n(
        this IServiceCollection services,
        Action<Sl4nConfig> configure)
    {
        services.Configure(configure);
        return services.AddSl4nCore();
    }

    private static IServiceCollection AddSl4nCore(this IServiceCollection services)
    {
        // Runtime counters (getStats equivalent)
        services.TryAddSingleton<Sl4nStats>();

        // Checks on the bound options, however they were written; runs at the first .Value.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<Sl4nConfig>, Sl4nOptionsValidator>());

        // Masking engine — masking failures also bump the stats counter, then the user's hook fires
        services.TryAddSingleton<MaskingEngine>(sp =>
        {
            MaskingConfig config = sp.GetRequiredService<IOptions<Sl4nConfig>>().Value.Masking;
            Sl4nStats stats = sp.GetRequiredService<Sl4nStats>();
            Action<Exception, string>? userHook = config.OnMaskingError;
            return MaskingEngine.Create(config, (ex, key) =>
            {
                stats.IncrMaskingFailures();
                userHook?.Invoke(ex, key);
            });
        });

        // Logging matrix — per-level context field whitelist
        services.TryAddSingleton<LoggingMatrix>(sp =>
            LoggingMatrix.Create(sp.GetRequiredService<IOptions<Sl4nConfig>>().Value.LoggingMatrix));

        // Retention registry — resolves policy names to compliance metadata
        services.TryAddSingleton<RetentionRegistry>(sp =>
            RetentionRegistry.Create(sp.GetRequiredService<IOptions<Sl4nConfig>>().Value.RetentionPolicies));

        // Async transport channel
        services.TryAddSingleton(sp => Sl4nChannel.Create(stats: sp.GetRequiredService<Sl4nStats>()));

        // Transport worker — owns masking, matrix filtering, sanitization + dict building
        services.TryAddSingleton<Sl4nTransportWorker>(sp =>
        {
            Sl4nConfig cfg = sp.GetRequiredService<IOptions<Sl4nConfig>>().Value;
            return new Sl4nTransportWorker(
                sp.GetRequiredService<Channel<RawLogEvent>>().Reader,
                sp.GetServices<ITransport>(),
                sp.GetRequiredService<MaskingEngine>(),
                sp.GetRequiredService<LoggingMatrix>(),
                sp.GetRequiredService<Sl4nStats>(),
                cfg.OnLogFailure,
                sp.GetRequiredService<RetentionRegistry>(),
                // Sinks registered under Sl4nTransportKeys.Unmasked. Keyed services do NOT come
                // back from GetServices<ITransport>(), so the framework hands us the two groups
                // already separated — no marker type and no reference matching of our own.
                sp.GetKeyedServices<ITransport>(Sl4nTransportKeys.Unmasked),
                // Lets the worker close the channel once it stops, so what is logged afterwards
                // takes the synchronous path instead of waiting in a channel nobody reads.
                sp.GetRequiredService<Channel<RawLogEvent>>().Writer);
        });

        services.AddHostedService(sp => sp.GetRequiredService<Sl4nTransportWorker>());

        // Default transport (overridable by the user)
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITransport, ConsoleTransport>());

        // Logger provider — hot path only, no masking
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.Services.TryAddSingleton<Sl4nLoggerProvider>(sp =>
                new Sl4nLoggerProvider(
                    sp.GetRequiredService<Channel<RawLogEvent>>(),
                    sp.GetRequiredService<Sl4nStats>(),
                    sp.GetRequiredService<IOptions<Sl4nConfig>>().Value.OnLogFailure,
                    // Resolved only when used — at shutdown — so a transport that takes an ILogger
                    // in its constructor does not make the provider depend on the worker.
                    entry => sp.GetRequiredService<Sl4nTransportWorker>().WriteAfterStop(entry)));
            builder.Services.TryAddEnumerable(
                ServiceDescriptor.Singleton<ILoggerProvider, Sl4nLoggerProvider>(
                    sp => sp.GetRequiredService<Sl4nLoggerProvider>()));
        });

        return services;
    }
}
