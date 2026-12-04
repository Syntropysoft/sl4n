using System.Threading.Channels;

namespace Sl4n;

internal static class Sl4nChannel
{
    // Bounded and DropOldest on purpose: logging must never block the app. What it must not do is
    // drop SILENTLY — every entry the channel discards is counted in Sl4nStats.ChannelDrops.
    public static Channel<RawLogEvent> Create(int capacity = 4096, Sl4nStats? stats = null) =>
        Channel.CreateBounded<RawLogEvent>(
            new BoundedChannelOptions(capacity)
            {
                FullMode     = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            },
            stats is null ? null : _ => stats.IncrChannelDrops());
}
