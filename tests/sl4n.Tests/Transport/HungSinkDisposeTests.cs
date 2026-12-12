using System.Diagnostics;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// R13 (code review 2026-12-12): DisposeAsync awaited the drain loop with no bound, so a transport
/// stuck in Log held dispose for as long as the sink stayed stuck — after StopAsync had already
/// given up at the host's shutdown timeout.
/// </summary>
public sealed class HungSinkDisposeTests
{
    private sealed class StuckTransport : ITransport
    {
        public readonly ManualResetEventSlim Entered = new();
        public readonly ManualResetEventSlim Release = new();

        public void Log(IReadOnlyDictionary<string, object?> entry)
        {
            Entered.Set();
            Release.Wait(TimeSpan.FromSeconds(30));
        }
    }

    [Fact]
    public async Task Dispose_does_not_wait_again_for_a_sink_the_host_already_gave_up_on()
    {
        StuckTransport sink = new();
        Channel<RawLogEvent> channel = Channel.CreateUnbounded<RawLogEvent>();
        Sl4nTransportWorker worker = new(channel.Reader, [sink], MaskingEngine.Create(new MaskingConfig()),
            writer: channel.Writer);
        try
        {
            await worker.StartAsync(CancellationToken.None);
            channel.Writer.TryWrite(new RawLogEvent(LogLevel.Information, "test", "stuck", [], null, null));
            sink.Entered.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();

            using CancellationTokenSource hostTimeout = new(TimeSpan.FromMilliseconds(100));
            await worker.StopAsync(hostTimeout.Token);

            Stopwatch watch = Stopwatch.StartNew();
            await worker.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));

            worker.WriteAfterStop(new RawLogEvent(LogLevel.Information, "test", "late", [], null, null))
                .Should().BeFalse("after dispose an entry is counted as dropped, not written");
        }
        finally { sink.Release.Set(); }
    }
}
