using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ObjectPool;
using Xunit;

namespace Sl4n.Tests;

public sealed class Sl4nTransportWorkerTests
{
    private sealed class CapturingTransport : ITransport
    {
        public List<Dictionary<string, object?>> Entries { get; } = new();
        // Copy the dict — worker reuses the same instance across entries
        public void Log(IReadOnlyDictionary<string, object?> entry) =>
            Entries.Add(new Dictionary<string, object?>(entry));
    }

    private static Channel<RawLogEvent> UnboundedChannel() =>
        Channel.CreateUnbounded<RawLogEvent>();

    private static MaskingEngine NoOpMasking() =>
        MaskingEngine.Create(new MaskingConfig { EnableDefaultRules = false });

    private static MaskingEngine DefaultMasking() =>
        MaskingEngine.Create(new MaskingConfig { EnableDefaultRules = true });

    private static ObjectPool<List<KeyValuePair<string, object?>>> DefaultPool() =>
        new DefaultObjectPool<List<KeyValuePair<string, object?>>>(new DefaultPooledObjectPolicy<List<KeyValuePair<string, object?>>>());

    private static RawLogEvent SimpleEvent(
        string message      = "test",
        LogLevel level      = LogLevel.Information,
        string category     = "TestCategory") =>
        new(level, category, message, null, null, null);

    // ── Build + delivery ──────────────────────────────────────────────────────

    [Fact]
    public async Task Worker_BuildsEntry_WithMetadataFields()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], NoOpMasking());

        channel.Writer.TryWrite(new RawLogEvent(
            LogLevel.Warning, "MyService", "Something happened", null, null, null));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        Dictionary<string, object?> entry = transport.Entries.Single();
        entry["level"].Should().Be("warning");
        entry["category"].Should().Be("MyService");
        entry["message"].Should().Be("Something happened");
    }

    [Fact]
    public async Task Worker_DeliversPendingEntries_ToAllTransports()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport1 = new();
        CapturingTransport transport2 = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport1, transport2], NoOpMasking());

        channel.Writer.TryWrite(SimpleEvent("first"));
        channel.Writer.TryWrite(SimpleEvent("second"));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        transport1.Entries.Should().HaveCount(2);
        transport2.Entries.Should().HaveCount(2);
    }

    [Fact]
    public async Task Worker_AppliesMasking_OnStructuredState()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], DefaultMasking());

        KeyValuePair<string, object?>[] state =
        [
            KeyValuePair.Create<string, object?>("Email", "john@example.com"),
            KeyValuePair.Create<string, object?>("{OriginalFormat}", "Charged {Email}")
        ];
        channel.Writer.TryWrite(new RawLogEvent(
            LogLevel.Information, "test", "Charged john@example.com", state, null, null));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        Dictionary<string, object?> entry = transport.Entries.Single();
        entry["Email"].Should().Be("j***@example.com");
        entry.Should().NotContainKey("{OriginalFormat}");
    }

    [Fact]
    public async Task Worker_IncludesScopeFields_ANonSensitiveOneAsWritten()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], DefaultMasking());

        List<KeyValuePair<string, object?>> scope =
        [
            KeyValuePair.Create<string, object?>("correlationId", "req-001")
        ];
        channel.Writer.TryWrite(new RawLogEvent(
            LogLevel.Information, "test", "ok", null, null, scope));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        transport.Entries.Single()["correlationId"].Should().Be("req-001");
    }

    // R1 (code review 2026-12-12, decided by Gabriel: mask the scope). A scope value went out in
    // clear: BeginScope("Checkout for {Email}", "john@example.com") emitted the email, a scope
    // dictionary with "password" emitted the password. Node masks the whole entry, context included
    // (Logger.ts, maskingEngine.process). Scope fields are masked like the call's own state.
    [Theory]
    [InlineData("password", "hunter2")]
    [InlineData("Email", "john@example.com")]
    [InlineData("creditCardNumber", "4111111111111111")]
    public async Task Worker_MasksSensitiveScopeFields_LikeTheCallsOwnState(string key, string value)
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], DefaultMasking());

        List<KeyValuePair<string, object?>> scope = [KeyValuePair.Create<string, object?>(key, value)];
        channel.Writer.TryWrite(new RawLogEvent(LogLevel.Information, "test", "charged", null, null, scope));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        object? emitted = transport.Entries.Single()[key];
        emitted.Should().NotBe(value);
        emitted.Should().Be(DefaultMasking().MaskOne(key, value), "a scope field masks exactly as a state field does");
    }

    [Fact]
    public async Task Worker_ScopeFields_ReachAnUnmaskedSinkAsWritten()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport console = new();
        CapturingTransport ledger  = new();
        Sl4nTransportWorker worker = new(channel.Reader, [console], DefaultMasking(), unmasked: [ledger]);

        List<KeyValuePair<string, object?>> scope = [KeyValuePair.Create<string, object?>("password", "hunter2")];
        channel.Writer.TryWrite(new RawLogEvent(LogLevel.Information, "test", "ok", null, null, scope));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        console.Entries.Single()["password"].Should().NotBe("hunter2");
        ledger.Entries.Single()["password"].Should().Be("hunter2", "the exempt sink gets the truth");
    }

    [Fact]
    public async Task Worker_IncludesException_WhenPresent()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], NoOpMasking());

        Exception ex = new InvalidOperationException("boom");
        channel.Writer.TryWrite(new RawLogEvent(
            LogLevel.Error, "test", "failed", null, ex, null));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        transport.Entries.Single().Should().ContainKey("exception");
    }

    [Fact]
    public async Task Worker_EmptyChannel_DeliversNothing()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], NoOpMasking());

        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        transport.Entries.Should().BeEmpty();
    }

    // ── Graceful shutdown ─────────────────────────────────────────────────────

    [Fact]
    public async Task Worker_StopAsync_DoesNotThrow()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        Sl4nTransportWorker worker = new(channel.Reader, [new CapturingTransport()], NoOpMasking());

        await worker.StartAsync(CancellationToken.None);

        Func<Task> stop = () => worker.StopAsync(CancellationToken.None);
        await stop.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Worker_DisposeAsync_DoesNotThrow()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        Sl4nTransportWorker worker = new(channel.Reader, [new CapturingTransport()], NoOpMasking());

        await worker.StartAsync(CancellationToken.None);

        Func<Task> dispose = async () => await worker.DisposeAsync();
        await dispose.Should().NotThrowAsync();
    }

    // ── Logging matrix (context-field filtering) ──────────────────────────────

    private static async Task<Dictionary<string, object?>> RunSingle(
        RawLogEvent evt, LoggingMatrix matrix)
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], NoOpMasking(), matrix);

        channel.Writer.TryWrite(evt);
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        return transport.Entries.Single();
    }

    private static List<KeyValuePair<string, object?>> Scope(params (string, object?)[] fields) =>
        fields.Select(f => KeyValuePair.Create(f.Item1, f.Item2)).ToList();

    [Fact]
    public async Task Worker_Matrix_FiltersScopeFields_ByLevel()
    {
        LoggingMatrix matrix = LoggingMatrix.Create(new Dictionary<string, string[]>
        {
            ["information"] = ["correlationId"],
        });
        RawLogEvent evt = new(LogLevel.Information, "test", "ok", null, null,
            Scope(("correlationId", "req-001"), ("userId", "usr-42")));

        Dictionary<string, object?> entry = await RunSingle(evt, matrix);

        entry["correlationId"].Should().Be("req-001");
        entry.Should().NotContainKey("userId"); // not whitelisted at information
    }

    [Fact]
    public async Task Worker_Matrix_Wildcard_KeepsAllScopeFields()
    {
        LoggingMatrix matrix = LoggingMatrix.Create(new Dictionary<string, string[]>
        {
            ["default"] = ["correlationId"],
            ["error"]   = ["*"],
        });
        RawLogEvent evt = new(LogLevel.Error, "test", "boom", null, null,
            Scope(("correlationId", "req-001"), ("userId", "usr-42")));

        Dictionary<string, object?> entry = await RunSingle(evt, matrix);

        entry["correlationId"].Should().Be("req-001");
        entry["userId"].Should().Be("usr-42");
    }

    [Fact]
    public async Task Worker_Matrix_Default_AppliesToUnlistedLevel()
    {
        LoggingMatrix matrix = LoggingMatrix.Create(new Dictionary<string, string[]>
        {
            ["default"] = ["correlationId"],
            ["error"]   = ["*"],
        });
        RawLogEvent evt = new(LogLevel.Warning, "test", "hmm", null, null,
            Scope(("correlationId", "req-001"), ("userId", "usr-42")));

        Dictionary<string, object?> entry = await RunSingle(evt, matrix);

        entry["correlationId"].Should().Be("req-001");
        entry.Should().NotContainKey("userId"); // warning falls back to default
    }

    [Fact]
    public async Task Worker_Matrix_DoesNotFilter_StructuredState()
    {
        // information only whitelists correlationId — but per-call structured state is never filtered.
        LoggingMatrix matrix = LoggingMatrix.Create(new Dictionary<string, string[]>
        {
            ["information"] = ["correlationId"],
        });
        KeyValuePair<string, object?>[] state =
        [
            KeyValuePair.Create<string, object?>("amount", 299.90m),
            KeyValuePair.Create<string, object?>("{OriginalFormat}", "Charged {amount}"),
        ];
        RawLogEvent evt = new(LogLevel.Information, "test", "Charged 299.90", state, null,
            Scope(("correlationId", "req-001"), ("userId", "usr-42")));

        Dictionary<string, object?> entry = await RunSingle(evt, matrix);

        entry["correlationId"].Should().Be("req-001"); // context: whitelisted
        entry.Should().NotContainKey("userId");        // context: filtered
        entry["amount"].Should().Be(299.90m);          // per-call state: always emitted
    }

    // ── Sanitization ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Worker_SanitizesMessage_ControlCharsAndAnsi()
    {
        RawLogEvent evt = new(LogLevel.Information, "test", "line1\nline2\x1B[31m!", null, null, null);

        Dictionary<string, object?> entry = await RunSingle(evt, LoggingMatrix.Empty);

        entry["message"].Should().Be("line1line2!");
    }

    [Fact]
    public async Task Worker_SanitizesScopeStringValues()
    {
        RawLogEvent evt = new(LogLevel.Information, "test", "ok", null, null,
            Scope(("correlationId", "req\n001")));

        Dictionary<string, object?> entry = await RunSingle(evt, LoggingMatrix.Empty);

        entry["correlationId"].Should().Be("req001");
    }

    // ── Transport failure isolation + stats ───────────────────────────────────

    private sealed class ThrowingTransport : ITransport
    {
        public void Log(IReadOnlyDictionary<string, object?> entry) =>
            throw new InvalidOperationException("transport boom");
    }

    [Fact]
    public async Task Worker_IsolatesTransportFailure_OtherTransportsStillReceive()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        CapturingTransport healthy = new();
        Sl4nStats stats = new();
        Exception? captured = null;
        string? failedName = null;

        Sl4nTransportWorker worker = new(
            channel.Reader, [new ThrowingTransport(), healthy], NoOpMasking(),
            matrix: null, stats: stats,
            onLogFailure: (ex, name) => { captured = ex; failedName = name; });

        channel.Writer.TryWrite(SimpleEvent("hello"));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        healthy.Entries.Should().HaveCount(1);                 // failure of one didn't starve the other
        captured.Should().BeOfType<InvalidOperationException>();
        failedName.Should().Be(nameof(ThrowingTransport));
        stats.Snapshot().TransportFailures.Should().Be(1);
        stats.Snapshot().LogsProcessed.Should().Be(1);
    }

    [Fact]
    public async Task Worker_Stats_CountLogsProcessed()
    {
        Channel<RawLogEvent> channel = UnboundedChannel();
        Sl4nStats stats = new();
        Sl4nTransportWorker worker = new(
            channel.Reader, [new CapturingTransport()], NoOpMasking(), matrix: null, stats: stats);

        channel.Writer.TryWrite(SimpleEvent("a"));
        channel.Writer.TryWrite(SimpleEvent("b"));
        channel.Writer.TryWrite(SimpleEvent("c"));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        stats.Snapshot().LogsProcessed.Should().Be(3);
        stats.Snapshot().TransportFailures.Should().Be(0);
    }
}
