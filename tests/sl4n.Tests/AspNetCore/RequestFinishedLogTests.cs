using System.Threading.Channels;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// The real ASP.NET state behind stockflow's report (fichas 029 and 043, 2026-12-04, against 1.1.0):
/// <c>HostingRequestFinishedLog</c> reads the request's <c>HttpContext</c> when enumerated, and
/// once the request is disposed the context is uninitialized — reading it then throws from
/// <c>FeatureReferences.UpdateCached</c>, the frame in stockflow's stack.
///
/// Deterministic on purpose: the worker is started only AFTER every request has ended and the host
/// has stopped, which is the worst case the background worker can hit under load. With the state
/// read on the logging thread, timing no longer matters.
/// </summary>
public sealed class RequestFinishedLogTests
{
    private sealed class CapturingTransport : ITransport
    {
        public List<Dictionary<string, object?>> Entries { get; } = new();
        public void Log(IReadOnlyDictionary<string, object?> entry) =>
            Entries.Add(new Dictionary<string, object?>(entry));
    }

    [Fact]
    public async Task RequestFinishedLog_ReadAfterTheRequestEnded_KeepsItsOwnPath_AndTheWorkerSurvives()
    {
        Channel<RawLogEvent> channel = Channel.CreateUnbounded<RawLogEvent>();
        Sl4nLoggerProvider provider = new(channel);
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(
            channel.Reader, [transport], MaskingEngine.Create(new MaskingConfig()));

        IHost host = await new HostBuilder()
            .ConfigureLogging(logging => logging
                .ClearProviders()
                .AddProvider(provider)
                .SetMinimumLevel(LogLevel.Warning)
                .AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information))
            .ConfigureWebHost(web => web
                .UseTestServer()
                .Configure(app => app.Run(ctx => ctx.Response.WriteAsync("ok"))))
            .StartAsync();

        HttpClient client = host.GetTestClient();
        (await client.GetStringAsync("/productos")).Should().Be("ok");
        (await client.GetStringAsync("/pedidos")).Should().Be("ok");
        await host.StopAsync();      // every request is over and its HttpContext disposed
        host.Dispose();

        channel.Writer.TryComplete();
        await worker.StartAsync(CancellationToken.None);
        bool drained = await Task.WhenAny(channel.Reader.Completion, Task.Delay(TimeSpan.FromSeconds(5)))
                       == channel.Reader.Completion;
        Exception? died = null;
        try { await worker.StopAsync(CancellationToken.None); }
        catch (Exception ex) { died = ex; }

        died.Should().BeNull("an ASP.NET request-finished log must not end the worker");
        drained.Should().BeTrue();
        transport.Entries
            .Where(e => e["message"] is string m && m.StartsWith("Request finished", StringComparison.Ordinal))
            .Select(e => e["Path"])
            .Should().Equal("/productos", "/pedidos");
    }
}
