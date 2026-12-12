namespace Sl4n;

/// <summary>
/// Thread-safe runtime counters for the sl4n pipeline — the .NET equivalent of SyntropyLog's
/// <c>getStats()</c>. Resolve it from DI and call <see cref="Snapshot"/> to read current totals
/// (e.g. from a health endpoint).
/// </summary>
public sealed class Sl4nStats
{
    private long _logsProcessed;
    private long _transportFailures;
    private long _droppedEntries;
    private long _maskingFailures;
    private long _channelDrops;
    private long _failedEntries;

    internal void IncrLogsProcessed()    => Interlocked.Increment(ref _logsProcessed);
    internal void IncrTransportFailures()=> Interlocked.Increment(ref _transportFailures);
    internal void IncrDroppedEntries()   => Interlocked.Increment(ref _droppedEntries);
    internal void IncrMaskingFailures()  => Interlocked.Increment(ref _maskingFailures);
    internal void IncrChannelDrops()     => Interlocked.Increment(ref _channelDrops);
    internal void IncrFailedEntries()    => Interlocked.Increment(ref _failedEntries);

    /// <summary>Reads a consistent point-in-time snapshot of all counters.</summary>
    public Sl4nStatsSnapshot Snapshot() => new(
        Interlocked.Read(ref _logsProcessed),
        Interlocked.Read(ref _transportFailures),
        Interlocked.Read(ref _droppedEntries),
        Interlocked.Read(ref _maskingFailures))
    {
        ChannelDrops  = Interlocked.Read(ref _channelDrops),
        FailedEntries = Interlocked.Read(ref _failedEntries),
    };
}

/// <summary>Immutable snapshot of <see cref="Sl4nStats"/> counters.</summary>
/// <param name="LogsProcessed">Entries pulled from the channel and built.</param>
/// <param name="TransportFailures">Times a transport's <c>Log</c> threw (isolated, non-fatal).</param>
/// <param name="DroppedEntries">Entries logged after the pipeline was disposed, which no transport
/// can receive any more — the very end of the process. Until the worker is disposed, what is logged
/// after it stopped is still written, synchronously. (Before 1.2.0 it counted entries whose lazy
/// state was already disposed; that cannot happen since the state is copied on the logging
/// thread.)</param>
/// <param name="MaskingFailures">Times masking a field failed (custom-mask error or regex timeout).</param>
public readonly record struct Sl4nStatsSnapshot(
    long LogsProcessed,
    long TransportFailures,
    long DroppedEntries,
    long MaskingFailures)
{
    /// <summary>
    /// Entries the bounded channel (4096, drop-oldest) discarded because the worker fell behind —
    /// logging never blocks the app, so under pressure the oldest queued entries go. Since 1.2.0.
    /// </summary>
    public long ChannelDrops { get; init; }

    /// <summary>
    /// Entries that failed while being read or built, each also reported through
    /// <c>OnLogFailure</c>. On the logging thread (source <c>Sl4nLogger</c>: reading the state,
    /// rendering the message or reading the scope threw) the line is still written, without what
    /// could not be read. On the worker (source <c>Sl4nTransportWorker</c>) the entry is skipped and
    /// the worker keeps going. Since 1.2.0.
    /// </summary>
    public long FailedEntries { get; init; }
}
