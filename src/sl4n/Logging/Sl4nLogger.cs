using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Sl4n;

internal sealed class Sl4nLogger : ILogger
{
    private readonly string                      _categoryName;
    private readonly ChannelWriter<RawLogEvent>  _writer;
    private readonly Task                        _completion;
    private readonly IExternalScopeProvider      _scopeProvider;
    private readonly Sl4nStats?                  _stats;
    private readonly Action<Exception, string>?  _onLogFailure;
    private readonly Func<RawLogEvent, bool>?    _afterClose;

    // Cached static delegate — allocated once, never per-call
    private static readonly Action<object?, List<KeyValuePair<string, object?>>> _collectScope =
        static (scope, list) =>
        {
            if (scope is IEnumerable<KeyValuePair<string, object?>> kvScope)
                foreach (KeyValuePair<string, object?> kv in kvScope)
                    list.Add(kv);
            else if (scope is IEnumerable<KeyValuePair<string, string>> strScope)
                foreach (KeyValuePair<string, string> kv in strScope)
                    list.Add(KeyValuePair.Create(kv.Key, (object?)kv.Value));
        };

    internal Sl4nLogger(
        string                     categoryName,
        ChannelWriter<RawLogEvent> writer,
        Task                       completion,
        IExternalScopeProvider     scopeProvider,
        Sl4nStats?                 stats        = null,
        Action<Exception, string>? onLogFailure = null,
        Func<RawLogEvent, bool>?   afterClose   = null)
    {
        _categoryName  = categoryName;
        _writer        = writer;
        _completion    = completion;
        _scopeProvider = scopeProvider;
        _stats         = stats;
        _onLogFailure  = onLogFailure;
        _afterClose    = afterClose;
    }

    // With somewhere to go once the channel is closed (the worker's synchronous path), the logger
    // stays enabled: a line logged at shutdown is written, or counted as dropped — never lost in
    // silence (R4, review 2026-12-12). Without it, a closed channel means MEL skips everything.
    public bool IsEnabled(LogLevel logLevel) =>
        logLevel != LogLevel.None && (_afterClose is not null || !_completion.IsCompleted);

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        => _scopeProvider.Push(state);

    // Everything that reads the caller's data happens HERE, on the logging thread, while that data
    // is still alive. The worker only ever sees copies. MEL's state can be a view over live objects —
    // ASP.NET's "Request finished" state reads the request's HttpContext when enumerated, and Kestrel
    // recycles that context as soon as the request ends; read later, it is another request's, or a
    // half-reset one that throws (stockflow, 2026-12-04, against 1.1.0: it killed the worker).
    //
    // Logging never throws: if reading the state, rendering the message or snapshotting the scope
    // throws, the line still goes out with what could be read, and the failure is counted
    // (FailedEntries) and reported through OnLogFailure — once per entry.
    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;

        Exception? failure = null;

        KeyValuePair<string, object?>[]? fields = null;
        if (state is IEnumerable<KeyValuePair<string, object?>> kvs)
        {
            try { fields = Copy(kvs); }
            catch (Exception ex) { failure = ex; }   // emitted without its fields
        }

        string message;
        try { message = formatter(state, exception); }
        catch (Exception ex)
        {
            failure ??= ex;
            message = OriginalFormat(fields) ?? string.Empty;   // the template is the best left
        }

        // Snapshot scope now — AsyncLocal values are invisible to the background worker.
        List<KeyValuePair<string, object?>>? scope = new(4);
        try { _scopeProvider.ForEachScope(_collectScope, scope); }
        catch (Exception ex)
        {
            failure ??= ex;
            scope = null;
        }

        if (failure is not null) Report(failure);

        RawLogEvent entry = new(
            logLevel,
            _categoryName,
            message,
            fields,
            exception,
            scope is { Count: > 0 } ? scope : null,
            DateTimeOffset.UtcNow);

        // The bounded channel never refuses while open (it drops the oldest, counted): false means
        // it is closed, and the worker has stopped.
        if (_writer.TryWrite(entry)) return;
        WriteAfterClose(entry);
    }

    private void WriteAfterClose(RawLogEvent entry)
    {
        try
        {
            if (_afterClose?.Invoke(entry) == true) return;
        }
        catch
        {
            // The container may already be gone at the very end of the process: that is a drop,
            // counted below, never an exception for the caller.
        }
        _stats?.IncrDroppedEntries();
    }

    // MEL's own states (FormattedLogValues, the source-generated ones, ASP.NET's) are
    // IReadOnlyList: size the copy once and read by index, no enumerator allocated.
    private static KeyValuePair<string, object?>[] Copy(IEnumerable<KeyValuePair<string, object?>> state)
    {
        if (state is not IReadOnlyList<KeyValuePair<string, object?>> list) return state.ToArray();

        int count = list.Count;
        if (count == 0) return [];
        KeyValuePair<string, object?>[] copy = new KeyValuePair<string, object?>[count];
        for (int i = 0; i < count; i++) copy[i] = list[i];
        return copy;
    }

    private static string? OriginalFormat(KeyValuePair<string, object?>[]? fields)
    {
        if (fields is null) return null;
        foreach (KeyValuePair<string, object?> kv in fields)
            if (kv.Key == "{OriginalFormat}") return kv.Value as string;
        return null;
    }

    private void Report(Exception failure)
    {
        _stats?.IncrFailedEntries();
        try { _onLogFailure?.Invoke(failure, nameof(Sl4nLogger)); }
        catch { /* the user's hook throwing must not reach the caller either */ }
    }
}
