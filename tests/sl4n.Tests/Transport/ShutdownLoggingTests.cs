using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sl4n.Testing;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// After the worker stopped, a log went into a channel nobody read: IsEnabled still said yes, and
/// no counter moved. In a generic host that is the stop log of any hosted service registered
/// before AddSl4n (stopped after the worker), and the «shutting down» line after RunAsync returns.
/// Decided (2026-12-12, Gabriel): after the worker stops, an entry is written synchronously on the
/// caller's thread through the same pipeline, masking included, until dispose; after dispose it is
/// counted as dropped. R4 of the 2026-12-12 review.
/// </summary>
public sealed class ShutdownLoggingTests
{
    private sealed class ChattyOnStop(ILogger<ChattyOnStop> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken)
        {
            logger.LogInformation("chatty stopping");
            return Task.CompletedTask;
        }
    }

    private static IHost Build(SpyTransport spy) => new HostBuilder()
        .ConfigureServices(services =>
        {
            services.AddHostedService<ChattyOnStop>();   // before AddSl4n: stops AFTER the worker
            services.AddSl4n(_ => { });
            services.UseSpyTransport(spy);
        })
        .Build();

    [Fact]
    public async Task A_hosted_service_that_stops_after_the_worker_still_gets_its_stop_log_out()
    {
        SpyTransport spy = new();
        using IHost host = Build(spy);

        await host.StartAsync();
        await host.StopAsync();

        spy.AnyMessageContains("information", "chatty stopping").Should().BeTrue();
    }

    [Fact]
    public async Task A_log_after_the_host_stopped_is_written_and_masked()
    {
        SpyTransport spy = new();
        using IHost host = Build(spy);
        ILogger logger = host.Services.GetRequiredService<ILogger<ShutdownLoggingTests>>();

        await host.StartAsync();
        await host.StopAsync();
        logger.LogInformation("shutting down for {password}", "hunter2");

        IReadOnlyDictionary<string, object?> entry =
            spy.Entries.Single(e => (e["message"] as string)?.StartsWith("shutting down") == true);
        entry["password"].Should().NotBe("hunter2");
        (entry["message"] as string).Should().NotContain("hunter2");
    }

    [Fact]
    public async Task A_log_after_dispose_is_counted_as_dropped_and_never_throws()
    {
        SpyTransport spy = new();
        IHost host = Build(spy);
        ILogger logger = host.Services.GetRequiredService<ILogger<ShutdownLoggingTests>>();
        Sl4nStats stats = host.Services.GetRequiredService<Sl4nStats>();

        await host.StartAsync();
        await host.StopAsync();
        host.Dispose();

        Action log = () => logger.LogInformation("after dispose");

        log.Should().NotThrow();
        spy.AnyMessageContains("information", "after dispose").Should().BeFalse();
        stats.Snapshot().DroppedEntries.Should().Be(1);
    }
}
