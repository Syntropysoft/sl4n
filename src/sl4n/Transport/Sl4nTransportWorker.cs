using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Sl4n;

/// <summary>
/// Drains the log channel and builds each entry — matrix filtering, retention stamping, masking,
/// sanitization, message re-rendering — then hands it to every transport. Runs as a hosted service
/// on a single reader thread, off the caller's path.
/// </summary>
public sealed class Sl4nTransportWorker : IHostedService, IAsyncDisposable
{
    private readonly ChannelReader<RawLogEvent>  _reader;
    private readonly ChannelWriter<RawLogEvent>? _writer;
    private readonly IReadOnlyList<ITransport>   _transports;
    private readonly IReadOnlyList<ITransport>   _unmasked;
    private readonly MaskingEngine               _masking;
    private readonly LoggingMatrix               _matrix;
    private readonly RetentionRegistry           _retention;
    private readonly Sl4nStats                    _stats;
    private readonly Action<Exception, string>?  _onLogFailure;
    private readonly CancellationTokenSource     _cts         = new();
    private Task                                 _executeTask = Task.CompletedTask;

    // Reused across every log entry — safe because SingleReader channel + synchronous transport.
    // Transport.Log() must not hold a reference to the dictionary after returning.
    private readonly Dictionary<string, object?> _dict = new(16);

    // Second projection, carrying the values as they arrived. Allocated only when a sink is
    // registered under Sl4nTransportKeys.Unmasked — null is the common case and costs nothing.
    private readonly Dictionary<string, object?>? _rawDict;

    internal Sl4nTransportWorker(
        ChannelReader<RawLogEvent>  reader,
        IEnumerable<ITransport>     transports,
        MaskingEngine               masking,
        LoggingMatrix?              matrix       = null,
        Sl4nStats?                  stats        = null,
        Action<Exception, string>?  onLogFailure = null,
        RetentionRegistry?          retention    = null,
        IEnumerable<ITransport>?    unmasked     = null,
        ChannelWriter<RawLogEvent>? writer       = null)
    {
        _reader       = reader;
        _writer       = writer;
        _transports   = transports.ToList();
        _unmasked     = unmasked?.ToList() ?? [];
        _rawDict      = _unmasked.Count > 0 ? new Dictionary<string, object?>(16) : null;
        _masking      = masking;
        _matrix       = matrix ?? LoggingMatrix.Empty;
        _retention    = retention ?? RetentionRegistry.Empty;
        _stats        = stats ?? new Sl4nStats();
        _onLogFailure = onLogFailure;
    }

    /// <summary>Starts draining the channel.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _executeTask = RunAsync(_cts.Token);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Signals the drain loop to stop and waits for it, up to <paramref name="cancellationToken"/>.
    /// Once it has stopped, the channel is closed and what is still logged is written synchronously
    /// on the caller's thread (<see cref="WriteAfterStop"/>) until the worker is disposed.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopCalled = true;
        _cts.Cancel();
        try { await _executeTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { }

        // Only when the loop has really ended: the buffers are single-threaded, and a loop still
        // running (a sink stuck past the host's timeout) keeps reading the channel as before.
        if (_executeTask.IsCompleted)
            lock (_syncGate)
            {
                if (!_disposed) DrainLeftovers();
            }
    }

    /// <summary>
    /// Writes one entry on the caller's thread, through the same pipeline as the drain loop —
    /// matrix, retention, masking, sanitization. Used by the logger once the channel is closed: a
    /// hosted service that stops after this one, or a line logged after the host stopped, would
    /// otherwise sit in a channel nobody reads (R4, review 2026-12-12, Gabriel's call). False once
    /// the worker is disposed, or while the loop still owns the buffers: the logger counts it dropped.
    /// </summary>
    internal bool WriteAfterStop(RawLogEvent entry)
    {
        lock (_syncGate)
        {
            if (_disposed || !_stopped) return false;
            Process(in entry);
            return true;
        }
    }

    // Closes the channel and writes what was queued between the loop's last read and the close.
    // Called under _syncGate, only after the drain loop has ended.
    private void DrainLeftovers()
    {
        _writer?.TryComplete();
        while (_reader.TryRead(out RawLogEvent entry)) Process(in entry);
        _stopped = true;
    }

    /// <summary>Stops the drain loop and releases the cancellation source. Idempotent — see below.</summary>
    public async ValueTask DisposeAsync()
    {
        // Idempotent: the worker is registered both as a singleton and as its own
        // IHostedService (two descriptors, one instance), so the ServiceProvider disposes
        // it twice — the second pass must not touch the already-disposed CTS. Found by
        // the AOT smoke: a clean host shutdown crashed with ObjectDisposedException.
        if (_disposeStarted) return;
        _disposeStarted = true;
        _cts.Cancel();

        // Bounded (R13, review 2026-12-12): a transport stuck in Log held dispose for as long as it
        // stayed stuck. After StopAsync the host has already spent its shutdown timeout waiting, so
        // dispose does not wait again; without a stop it waits up to the host's default timeout.
        TimeSpan wait = _stopCalled ? TimeSpan.Zero : DisposeWaitWithoutStop;
        try { await _executeTask.WaitAsync(wait).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (TimeoutException) { }

        bool loopEnded = _executeTask.IsCompleted;
        lock (_syncGate)
        {
            // The buffers are the loop's while it runs: leftovers are written only once it ended.
            // A loop still stuck in a sink ends at its next read (cancelled), and what is still
            // queued then is not written — the price of not hanging the host on a dead sink.
            if (loopEnded) DrainLeftovers();
            _disposed = true;   // from here on the logger counts what arrives as dropped
        }
        if (loopEnded) _cts.Dispose();   // a stuck loop still holds its token
    }

    // The default of HostOptions.ShutdownTimeout (30 s since .NET 6), for a dispose with no stop
    // before it: the only budget a host would have given the loop.
    internal static readonly TimeSpan DisposeWaitWithoutStop = TimeSpan.FromSeconds(30);

    private bool _disposeStarted;
    private volatile bool _stopCalled;

    // Guards the reused buffers once the drain loop has ended: from then on entries arrive from any
    // caller's thread (WriteAfterStop). Never taken while the loop runs — the hot path stays lock-free.
    private readonly object _syncGate = new();
    private bool _stopped;    // the loop has ended and the channel is closed; under _syncGate
    private bool _disposed;   // under _syncGate

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (RawLogEvent entry in _reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            Process(in entry);
    }

    private void Process(in RawLogEvent entry)
    {
        _stats.IncrLogsProcessed();

        try
        {
            Build(in entry);
        }
        catch (Exception ex)
        {
            // No entry kills the worker. The state is already a copy (Sl4nLogger.Log), so what
            // can still throw here is a value or an exception that fails to render. Skip the
            // entry, count it, say so, and keep draining — a dead worker writes nothing more for
            // the life of the process (stockflow, 2026-12-04, against 1.1.0).
            _stats.IncrFailedEntries();
            ReportFailure(ex, nameof(Sl4nTransportWorker));
            _dict.Clear();
            _rawDict?.Clear();
            return;
        }

        Deliver(_transports, _dict);
        if (_rawDict is not null) Deliver(_unmasked, _rawDict);

        _dict.Clear();
        _rawDict?.Clear();
    }

    // Per-transport isolation — one transport throwing must not kill the worker or starve the
    // others. Count it, surface it via OnLogFailure, and keep going.
    private void Deliver(IReadOnlyList<ITransport> transports, Dictionary<string, object?> entry)
    {
        foreach (ITransport transport in transports)
        {
            try
            {
                transport.Log(entry);
            }
            catch (Exception ex)
            {
                _stats.IncrTransportFailures();
                ReportFailure(ex, transport.GetType().Name);
            }
        }
    }

    // The user's hook runs on the worker thread: if it throws, the worker must survive that too.
    private void ReportFailure(Exception ex, string source)
    {
        try { _onLogFailure?.Invoke(ex, source); }
        catch { /* nothing left to report it to */ }
    }

    /// <summary>
    /// Runs the build pipeline for one event and hands back the buffer — measurement hook.
    /// Channel and delivery are deliberately excluded: this is the only way to attribute cost to
    /// the pipeline itself (matrix, retention, masking, sanitization, re-render, dual projection),
    /// which a benchmark over ILogger.Log cannot see — that call only writes to the channel.
    /// </summary>
    internal IReadOnlyDictionary<string, object?> BuildOnly(in RawLogEvent e)
    {
        _dict.Clear();
        _rawDict?.Clear();
        Build(in e);
        return _dict;
    }

    private void Build(in RawLogEvent e)
    {
        string level = LevelName(e.Level);
        if (e.Timestamp != default) Put("timestamp", e.Timestamp.ToString("O"));
        Put("level",    level);
        Put("category", e.Category);
        // MEL's own message, interpolated with the RAW values. The masked projection overwrites it
        // below when a key is maskable (7.5); the unmasked one keeps it — that is the whole point.
        Put("message",  Sanitizer.Clean(e.Message));

        // Scope (context) fields are masked like the call's own state — BeginScope carries user data
        // too ("Checkout for {Email}"), and Node masks the whole entry, context included (R1, review
        // 2026-12-12, Gabriel's call). They are also filtered by the Logging Matrix for this level.
        // allowed == null means "allow all" (no matrix, or level maps to "*").
        string? retentionName = null;
        if (e.ScopeFields is not null)
        {
            HashSet<string>? allowed = _matrix.AllowedFields(level);
            foreach (KeyValuePair<string, object?> kv in e.ScopeFields)
            {
                if (kv.Key == Sl4nRetention.Field)          // structural tag — consumed, never emitted raw
                {
                    retentionName = kv.Value?.ToString();
                    continue;
                }
                if (allowed is not null && !allowed.Contains(kv.Key)) continue;
                if (_rawDict is not null) _rawDict[kv.Key] = Sanitize(kv.Value);
                _dict[kv.Key] = Sanitize(_masking.MaskOne(kv.Key, kv.Value));
            }
        }

        // Retention metadata bypasses the matrix — it is a compliance tag, not user context.
        if (retentionName is not null)
        {
            Put("retention", retentionName);
            if (_retention.TryResolveKept(retentionName, out RetentionPolicy? policy))
            {
                Put("retentionClass", policy.Class);
                Put("retentionDays",  policy.Days);

                // Materialise the end of the window at WRITE time, so a sweep is an indexable range
                // scan (retention_until < now()) that stays correct across revisions of the policy.
                // Anchored to the event's own timestamp, not to now: the worker can be seconds
                // behind under backlog, and the window belongs to the moment the log happened.
                // No timestamp means no anchor — the field is omitted rather than guessed.
                if (e.Timestamp != default)
                {
                    DateOnly? until = RetentionWindow.Until(
                        DateOnly.FromDateTime(e.Timestamp.UtcDateTime), policy);
                    if (until is not null) Put("retentionUntil", RetentionWindow.ToIso(until.Value));
                }
            }
        }

        if (e.StructuredState is not null)
        {
            string? originalFormat = null;
            bool maskable = false;
            // ONE pass over the state, masking per key with MaskOne rather than projecting twice
            // through Apply. Since 1.2.0 the state is a copy taken on the logging thread, so a second
            // pass would only cost time — MaskOne is Apply pair-for-pair; equivalence is pinned by test.
            foreach (KeyValuePair<string, object?> kv in e.StructuredState)
            {
                if (kv.Key == "{OriginalFormat}") { originalFormat = kv.Value as string; continue; }
                if (_rawDict is not null) _rawDict[kv.Key] = Sanitize(kv.Value);
                _dict[kv.Key] = Sanitize(_masking.MaskOne(kv.Key, kv.Value, out bool hasRule));
                if (hasRule) maskable = true;
            }

            // MEL pre-formats the message with RAW values (Sl4nLogger stores formatter(state)),
            // so a template like "charged {Email}" would leak in `message` the very value the
            // Email field masks. When any state key is maskable, re-render the message from the
            // MASKED values — the README quick start is the contract. Re-rendering loses custom
            // format specifiers on these entries (honesty over fidelity); entries with no
            // maskable key keep MEL's exact formatting, byte for byte.
            if (maskable && originalFormat is not null)
                _dict["message"] = Sanitizer.Clean(RenderTemplate(originalFormat, _dict));
        }

        // Exception blob is left intact — its newlines carry the stack trace.
        if (e.Exception is not null)
            Put("exception", e.Exception.ToString());
    }

    // Writes to both projections. The unmasked one only exists when a sink is registered under
    // Sl4nTransportKeys.Unmasked; otherwise this is a plain dictionary write.
    private void Put(string key, object? value)
    {
        _dict[key] = value;
        if (_rawDict is not null) _rawDict[key] = value;
    }

    // Re-renders a MEL message template using the (already masked + sanitized) dict values.
    // AOT-safe token substitution: "{Name[,align][:format]}" → dict["Name"], "{{"/"}}" are
    // literal braces (MEL escaping), unknown tokens are left verbatim, null renders "(null)".
    private static string RenderTemplate(string format, IReadOnlyDictionary<string, object?> values)
    {
        StringBuilder sb = new(format.Length + 16);
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c == '{')
            {
                if (i + 1 < format.Length && format[i + 1] == '{') { sb.Append('{'); i++; continue; }
                int end = format.IndexOf('}', i + 1);
                if (end < 0) { sb.Append(format, i, format.Length - i); break; }
                string token = format.Substring(i + 1, end - i - 1);
                int cut = token.IndexOfAny([',', ':']);
                string name = cut < 0 ? token : token[..cut];
                if (values.TryGetValue(name, out object? v))
                    sb.Append(v switch
                    {
                        null => "(null)",                // MEL renders null as "(null)"
                        // Invariant, like MEL's template formatter — a masked message must not
                        // change shape with the server's locale (299.9 vs "299,9").
                        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                        _ => v.ToString(),
                    });
                else
                    sb.Append(format, i, end - i + 1);   // unknown token → verbatim
                i = end;
            }
            else if (c == '}' && i + 1 < format.Length && format[i + 1] == '}')
            {
                sb.Append('}'); i++;
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    // Strips control chars / ANSI from string values; non-strings pass through untouched.
    private static object? Sanitize(object? value) =>
        value is string s ? Sanitizer.Clean(s) : value;

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Trace       => "trace",
        LogLevel.Debug       => "debug",
        LogLevel.Information => "information",
        LogLevel.Warning     => "warning",
        LogLevel.Error       => "error",
        LogLevel.Critical    => "critical",
        _                    => level.ToString().ToLowerInvariant()
    };
}
