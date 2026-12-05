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
/// <para>One wait is needed: TestServer completes the response body — so the client's read returns —
/// before it calls <c>DisposeContext</c>, which writes "Request finished" (<c>HttpContextBuilder</c>,
/// aspnetcore release/8.0, lines 129 then 141). Completing the channel right after the requests
/// raced that write and dropped it — red on main's CI once. <see cref="FinishedSignal"/> is
/// registered after sl4n's provider, and MEL calls providers in order, so when it fires sl4n has
/// already written that line to the channel.</para>
/// </summary>
public sealed class RequestFinishedLogTests
{
    private sealed class CapturingTransport : ITransport
    {
        public List<Dictionary<string, object?>> Entries { get; } = new();
        public void Log(IReadOnlyDictionary<string, object?> entry) =>
            Entries.Add(new Dictionary<string, object?>(entry));
    }

    /// <summary>Completes once ASP.NET has written "Request finished" <c>expected</c> times.</summary>
    private sealed class FinishedSignal(int expected) : ILoggerProvider, ILogger
    {
        private int _seen;
        public TaskCompletionSource All { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!formatter(state, exception).StartsWith("Request finished", StringComparison.Ordinal)) return;
            if (Interlocked.Increment(ref _seen) == expected) All.TrySetResult();
        }
    }

    [Fact]
    public async Task RequestFinishedLog_ReadAfterTheRequestEnded_KeepsItsOwnPath_AndTheWorkerSurvives()
    {
        Channel<RawLogEvent> channel = Channel.CreateUnbounded<RawLogEvent>();
        Sl4nLoggerProvider provider = new(channel);
        CapturingTransport transport = new();
        FinishedSignal finished = new(expected: 2);
        Sl4nTransportWorker worker = new(
            channel.Reader, [transport], MaskingEngine.Create(new MaskingConfig()));

        IHost host = await new HostBuilder()
            .ConfigureLogging(logging => logging
                .ClearProviders()
                .AddProvider(provider)
                .AddProvider(finished)             // after sl4n's: see the class summary
                .SetMinimumLevel(LogLevel.Warning)
                .AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information))
            .ConfigureWebHost(web => web
                .UseTestServer()
                .Configure(app => app.Run(ctx => ctx.Response.WriteAsync("ok"))))
            .StartAsync();

        HttpClient client = host.GetTestClient();
        (await client.GetStringAsync("/productos")).Should().Be("ok");
        (await client.GetStringAsync("/pedidos")).Should().Be("ok");
        (await Task.WhenAny(finished.All.Task, Task.Delay(TimeSpan.FromSeconds(5))))
            .Should().BeSameAs(finished.All.Task, "ASP.NET writes Request finished once per request");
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
