using System.Collections;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// The state MEL hands the logger can read live data when it is enumerated — ASP.NET's
/// "Request finished" state (<c>HostingRequestFinishedLog</c>) reads the request's
/// <c>HttpContext</c>, which Kestrel recycles as soon as the request ends. If the worker reads the
/// state later, it reads someone else's request, or a half-reset one that throws.
///
/// Reported by stockflow on 2026-12-04 against 1.1.0 (its fichas 029 and 043): a
/// <c>NullReferenceException</c> from <c>HostingRequestFinishedLog.get_Item</c> inside
/// <c>Sl4nTransportWorker.Build</c> ended the worker, and not one more line was written for the
/// life of the process. These tests pin the fix: the state is read on the logging thread, and no
/// entry — broken on either thread — kills the worker or reaches the caller.
/// </summary>
public sealed class StateLifetimeTests
{
    private sealed class CapturingTransport : ITransport
    {
        public List<Dictionary<string, object?>> Entries { get; } = new();
        public void Log(IReadOnlyDictionary<string, object?> entry) =>
            Entries.Add(new Dictionary<string, object?>(entry));
    }

    /// <summary>Stands in for a pooled <c>HttpContext</c>: reused across requests, reset in between.</summary>
    private sealed class PooledContext
    {
        public string? Path { get; set; }
        public void Recycle() => Path = null;
    }

    /// <summary>
    /// Stands in for <c>HostingRequestFinishedLog</c>: an <see cref="IReadOnlyList{T}"/> whose
    /// indexer reads the context NOW, and throws like the real one when the context was reset.
    /// </summary>
    private sealed class LiveRequestState : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly PooledContext _context;
        public LiveRequestState(PooledContext context) => _context = context;

        public int Count => 2;

        public KeyValuePair<string, object?> this[int index] => index switch
        {
            0 => KeyValuePair.Create<string, object?>(
                "Path", _context.Path ?? throw new NullReferenceException("context was recycled")),
            1 => KeyValuePair.Create<string, object?>("{OriginalFormat}", "Request finished {Path}"),
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>An exception whose rendering throws — the worker calls ToString() on it in Build.</summary>
    private sealed class UnprintableException : Exception
    {
        public override string ToString() => throw new InvalidOperationException("cannot render");
    }

    /// <summary>logger → channel → worker → transport, sharing one Sl4nStats and one failure hook.</summary>
    private sealed class Pipeline
    {
        public Channel<RawLogEvent>              Channel   { get; }
        public Sl4nStats                         Stats     { get; } = new();
        public CapturingTransport                Transport { get; } = new();
        public List<(Exception Error, string Source)> Failures { get; } = new();
        public Sl4nLoggerProvider                Provider  { get; }
        public Sl4nTransportWorker               Worker    { get; }

        public Pipeline(Channel<RawLogEvent>? channel = null)
        {
            Channel = channel ?? System.Threading.Channels.Channel.CreateUnbounded<RawLogEvent>();
            Action<Exception, string> onFailure = (ex, source) => { lock (Failures) Failures.Add((ex, source)); };
            Provider = new Sl4nLoggerProvider(Channel, Stats, onFailure);
            Worker   = new Sl4nTransportWorker(
                Channel.Reader, [Transport],
                MaskingEngine.Create(new MaskingConfig { EnableDefaultRules = true }),
                stats: Stats, onLogFailure: onFailure);
        }

        public ILogger Logger(string category = "Microsoft.AspNetCore.Hosting.Diagnostics") =>
            Provider.CreateLogger(category);

        /// <summary>
        /// Drains everything written so far. Returns false — instead of hanging the test run — when
        /// the worker died before reaching the end of the channel, which is exactly the bug.
        /// </summary>
        public async Task<bool> DrainAsync()
        {
            Channel.Writer.TryComplete();
            await Worker.StartAsync(CancellationToken.None);
            bool drained = await Task.WhenAny(Channel.Reader.Completion, Task.Delay(TimeSpan.FromSeconds(5)))
                           == Channel.Reader.Completion;
            try { await Worker.StopAsync(CancellationToken.None); }
            catch { drained = false; }   // a worker that died rethrows its exception here
            return drained;
        }
    }

    private static void LogRequestFinished(ILogger logger, LiveRequestState state) =>
        logger.Log(LogLevel.Information, new EventId(2, "RequestFinished"), state, null,
            static (_, _) => "Request finished");

    // ── The state is read on the logging thread ──────────────────────────────────────

    [Fact]
    public async Task State_IsReadOnTheLoggingThread_NotWhenTheWorkerGetsToIt()
    {
        Pipeline pipeline = new();
        PooledContext context = new() { Path = "/productos" };

        LogRequestFinished(pipeline.Logger(), new LiveRequestState(context));
        context.Path = "/pedidos";                 // the pooled context now serves the next request

        (await pipeline.DrainAsync()).Should().BeTrue();
        pipeline.Transport.Entries.Single()["Path"].Should().Be("/productos",
            "the line belongs to the request that logged it, not to whoever reuses its context");
    }

    [Fact]
    public async Task StateThatThrowsWhenReadLate_DoesNotKillTheWorker_AndTheNextLinesAreWritten()
    {
        Pipeline pipeline = new();
        PooledContext context = new() { Path = "/productos" };
        ILogger logger = pipeline.Logger();

        LogRequestFinished(logger, new LiveRequestState(context));
        context.Recycle();                         // request over: reading the state now throws
        logger.LogInformation("after {Step}", 1);
        logger.LogInformation("after {Step}", 2);

        (await pipeline.DrainAsync()).Should().BeTrue("one broken state must not end the worker");
        pipeline.Transport.Entries.Select(e => e["message"]).Should()
            .Equal("Request finished", "after 1", "after 2");
        pipeline.Transport.Entries[0]["Path"].Should().Be("/productos");
        pipeline.Stats.Snapshot().FailedEntries.Should().Be(0, "nothing failed: the state was read in time");
    }

    // ── Broken on the logging thread: never reaches the caller, the line still goes out ──

    [Fact]
    public async Task StateThatThrowsWhenCopied_EmitsTheLineWithoutTheState_CountsItAndReportsIt()
    {
        Pipeline pipeline = new();
        PooledContext context = new() { Path = null };   // already broken when the log call happens

        Action log = () => LogRequestFinished(pipeline.Logger(), new LiveRequestState(context));
        log.Should().NotThrow("logging never throws to the caller");

        (await pipeline.DrainAsync()).Should().BeTrue();
        Dictionary<string, object?> entry = pipeline.Transport.Entries.Single();
        entry["message"].Should().Be("Request finished");
        entry["level"].Should().Be("information");
        entry["category"].Should().Be("Microsoft.AspNetCore.Hosting.Diagnostics");
        entry.Should().NotContainKey("Path");
        pipeline.Stats.Snapshot().FailedEntries.Should().Be(1);
        pipeline.Failures.Should().ContainSingle()
            .Which.Source.Should().Be("Sl4nLogger");
    }

    [Fact]
    public async Task FormatterThatThrows_DoesNotReachTheCaller_AndTheLineKeepsItsTemplate()
    {
        Pipeline pipeline = new();
        KeyValuePair<string, object?>[] state =
        [
            KeyValuePair.Create<string, object?>("OrderId", "ord-1"),
            KeyValuePair.Create<string, object?>("{OriginalFormat}", "Order {OrderId} placed"),
        ];

        Action log = () => pipeline.Logger("Orders").Log(LogLevel.Information, default, state, null,
            static (_, _) => throw new FormatException("bad format"));
        log.Should().NotThrow("logging never throws to the caller");

        (await pipeline.DrainAsync()).Should().BeTrue();
        Dictionary<string, object?> entry = pipeline.Transport.Entries.Single();
        entry["message"].Should().Be("Order {OrderId} placed", "the template is the best message left");
        entry["OrderId"].Should().Be("ord-1");
        pipeline.Stats.Snapshot().FailedEntries.Should().Be(1);
        pipeline.Failures.Should().ContainSingle()
            .Which.Source.Should().Be("Sl4nLogger");
    }

    // ── Broken on the worker thread: skipped and counted, the worker keeps going ──────

    [Fact]
    public async Task EntryThatThrowsWhileBuilt_IsSkippedAndCounted_AndTheNextOneIsDelivered()
    {
        Pipeline pipeline = new();
        ILogger logger = pipeline.Logger("Orders");

        logger.LogError(new UnprintableException(), "payment failed");
        logger.LogInformation("next one");

        (await pipeline.DrainAsync()).Should().BeTrue("an entry that throws must not end the worker");
        pipeline.Transport.Entries.Select(e => e["message"]).Should().Equal("next one");
        pipeline.Stats.Snapshot().FailedEntries.Should().Be(1);
        pipeline.Failures.Should().ContainSingle()
            .Which.Source.Should().Be("Sl4nTransportWorker");
    }

    // ── The user's failure hook is code too: if it throws, nothing else may break ─────

    private sealed class ThrowingTransport : ITransport
    {
        public void Log(IReadOnlyDictionary<string, object?> entry) => throw new IOException("sink down");
    }

    [Fact]
    public async Task ThrowingOnLogFailureHook_DoesNotKillTheWorker()
    {
        Channel<RawLogEvent> channel = Channel.CreateUnbounded<RawLogEvent>();
        Sl4nStats stats = new();
        CapturingTransport healthy = new();
        Sl4nTransportWorker worker = new(
            channel.Reader, [new ThrowingTransport(), healthy],
            MaskingEngine.Create(new MaskingConfig()),
            stats: stats, onLogFailure: static (_, _) => throw new InvalidOperationException("hook bug"));
        ILogger logger = new Sl4nLoggerProvider(channel).CreateLogger("Orders");

        logger.LogInformation("first");
        logger.LogInformation("second");
        channel.Writer.TryComplete();
        await worker.StartAsync(CancellationToken.None);
        bool drained = await Task.WhenAny(channel.Reader.Completion, Task.Delay(TimeSpan.FromSeconds(5)))
                       == channel.Reader.Completion;
        Func<Task> stop = () => worker.StopAsync(CancellationToken.None);

        await stop.Should().NotThrowAsync("the hook's exception must not end the worker");
        drained.Should().BeTrue();
        healthy.Entries.Select(e => e["message"]).Should().Equal("first", "second");
        stats.Snapshot().TransportFailures.Should().Be(2);
    }

    [Fact]
    public void ThrowingOnLogFailureHook_DoesNotReachTheCaller()
    {
        Channel<RawLogEvent> channel = Channel.CreateUnbounded<RawLogEvent>();
        ILogger logger = new Sl4nLoggerProvider(
                channel, new Sl4nStats(), static (_, _) => throw new InvalidOperationException("hook bug"))
            .CreateLogger("Orders");

        Action log = () => logger.Log(LogLevel.Information, default, "state", null,
            static (_, _) => throw new FormatException("bad format"));

        log.Should().NotThrow("logging never throws to the caller, whatever the hook does");
    }

    // ── The bounded channel counts what DropOldest throws away ───────────────────────

    [Fact]
    public void FullChannel_CountsEveryEntryDropOldestDiscards()
    {
        Sl4nStats stats = new();
        Channel<RawLogEvent> channel = Sl4nChannel.Create(capacity: 4, stats: stats);
        ILogger logger = new Sl4nLoggerProvider(channel, stats).CreateLogger("Burst");

        for (int i = 0; i < 10; i++) logger.LogInformation("line {I}", i);   // no worker draining

        stats.Snapshot().ChannelDrops.Should().Be(6, "10 written into room for 4");
        stats.Snapshot().FailedEntries.Should().Be(0, "a full channel is pressure, not a broken entry");
    }

    [Fact]
    public void AddSl4n_WiresTheProductionChannelToTheResolvedStats()
    {
        ServiceCollection services = new();
        services.AddSl4n(_ => { });
        using ServiceProvider sp = services.BuildServiceProvider();
        ILogger logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Burst");
        Sl4nStats stats = sp.GetRequiredService<Sl4nStats>();

        // The hosted worker is not started, so nothing drains: capacity is 4096.
        for (int i = 0; i < 5000; i++) logger.LogInformation("line {I}", i);

        stats.Snapshot().ChannelDrops.Should().Be(5000 - 4096);
    }
}
