using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// A masking rule's <c>strategy</c> in configuration means exactly what is written: one strategy,
/// by name. Both configuration binders parse it as <c>Enum.Parse</c> does — a number, or a comma
/// list ORed into one value — so <c>"FullMask, Email"</c> became <c>Email</c> (the password came out
/// as <c>h*****2@example.com</c>) and <c>"4"</c> became <c>Redact</c>, with no word. The Node
/// reference accepts only one of the enum's values (<c>config.validator.ts</c>,
/// <c>oneOf(Object.values(MaskingStrategy))</c>). Decided (2026-12-04): the declaration is what
/// runs, or the host does not start.
/// </summary>
public sealed class MaskingStrategyAsWrittenTests
{
    private const string Path = "sl4n:masking:rules:0:strategy";

    private static ServiceProvider Build(IConfiguration configuration)
    {
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        return services.BuildServiceProvider();
    }

    private static IConfiguration Json(string strategy) => new ConfigurationBuilder()
        .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
            $$"""{ "sl4n": { "masking": { "enableDefaultRules": false, "rules": [ { "pattern": "^accountNote$", "strategy": "{{strategy}}" } ] } } }""")))
        .Build();

    private static object? Mask(ServiceProvider provider, string key, object? value) =>
        provider.GetRequiredService<MaskingEngine>()
            .Apply(new[] { KeyValuePair.Create(key, value) }).Single().Value;

    [Theory]
    [InlineData("FullMask, Email")]   // → Email: the value came out partly in clear
    [InlineData("FullMask, LastFour")] // → LastFour
    [InlineData("FullMask, Redact")]  // → Redact
    [InlineData("Email, LastFour")]   // → Custom
    [InlineData("Redact, LastFour")]  // → 6, outside the enum
    [InlineData("4")]                 // → Redact
    [InlineData("0")]                 // → FullMask
    [InlineData("99")]                // → outside the enum
    [InlineData(" Redact ")]          // Enum.Parse trims; what is written is not a name
    public void A_strategy_that_is_not_exactly_one_name_stops_the_host_from_starting(string strategy)
    {
        using ServiceProvider provider = Build(Json(strategy));

        // What the host does when it starts: resolve the hosted services (the transport worker,
        // which owns the masking engine, which reads the options).
        Action start = () => provider.GetServices<IHostedService>().ToList();

        start.Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain(Path, "the message names the key as it was written")
            .And.Contain($"'{strategy}'", "and the value as it was written, not what it parsed into")
            .And.Contain(MaskingRule.KnownNames);
    }

    [Theory]
    [InlineData("""[ "Redact" ]""")]            // ran FullMask: the value's length showed
    [InlineData("""[ "FullMask", "Email" ]""")]
    [InlineData("""{ "x": "Email" }""")]
    public void A_strategy_written_as_an_array_or_an_object_stops_the_host_from_starting(string strategy)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                $$"""{ "sl4n": { "masking": { "rules": [ { "pattern": "^accountNote$", "strategy": {{strategy}} } ] } } }""")))
            .Build();
        using ServiceProvider provider = Build(configuration);

        Action start = () => provider.GetServices<IHostedService>().ToList();

        start.Should().Throw<OptionsValidationException>().WithMessage($"*{Path}*");
    }

    [Fact]
    public void A_strategy_entry_set_by_an_environment_variable_over_a_name_stops_the_host()
    {
        // appsettings says Redact; sl4n__masking__rules__0__strategy__0=Email makes it a list.
        // With children under the key the binder dropped the value, and the rule ran FullMask.
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                """{ "sl4n": { "masking": { "rules": [ { "pattern": "^accountNote$", "strategy": "Redact" } ] } } }""")))
            .AddInMemoryCollection(new Dictionary<string, string?> { [Path + ":0"] = "Email" })
            .Build();
        using ServiceProvider provider = Build(configuration);

        Action start = () => provider.GetServices<IHostedService>().ToList();

        start.Should().Throw<OptionsValidationException>().WithMessage($"*{Path}*");
    }

    [Fact]
    public void The_check_finds_the_strategy_under_PascalCase_keys_as_dotnet_appsettings_write_them()
    {
        // "Masking", "Rules", "Strategy": how an appsettings.json is usually written in .NET. If the
        // lookup became case-sensitive, every other test here would still pass.
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                """{ "Sl4n": { "Masking": { "Rules": [ { "Pattern": "^accountNote$", "Strategy": "FullMask, Email" } ] } } }""")))
            .Build();
        using ServiceProvider provider = Build(configuration);

        Action start = () => provider.GetServices<IHostedService>().ToList();

        start.Should().Throw<OptionsValidationException>()
            .WithMessage("*Sl4n:Masking:Rules:0:Strategy*'FullMask, Email'*");
    }

    [Fact]
    public void A_number_set_by_an_environment_variable_over_a_name_in_appsettings_stops_the_host()
    {
        // appsettings says Redact; sl4n__masking__rules__0__strategy=4 says it again, as a number.
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                """{ "sl4n": { "masking": { "rules": [ { "pattern": "^accountNote$", "strategy": "Redact" } ] } } }""")))
            .AddInMemoryCollection(new Dictionary<string, string?> { [Path] = "4" })
            .Build();
        using ServiceProvider provider = Build(configuration);

        Action start = () => provider.GetServices<IHostedService>().ToList();

        start.Should().Throw<OptionsValidationException>().WithMessage($"*{Path}*'4'*");
    }

    [Theory]
    [InlineData("Redact")]
    [InlineData("redact")]
    [InlineData("REDACT")]
    public void One_name_in_any_case_is_accepted_and_does_what_it_says(string strategy)
    {
        // The configuration's keys are case-insensitive in .NET; the strategy's name is too. Any
        // case still names exactly one strategy, so nothing is guessed.
        using ServiceProvider provider = Build(Json(strategy));

        Mask(provider, "accountNote", "hunter2").Should().Be(MaskingEngine.Redacted);
    }

    [Fact]
    public void A_rule_without_a_strategy_keeps_the_documented_default_FullMask()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                """{ "sl4n": { "masking": { "enableDefaultRules": false, "rules": [ { "pattern": "^accountNote$" } ] } } }""")))
            .Build();
        using ServiceProvider provider = Build(configuration);

        Mask(provider, "accountNote", "hunter2").Should().Be("*******");
    }
}
