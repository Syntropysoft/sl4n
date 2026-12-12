using FluentAssertions;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// R7 (code review 2026-12-12): with a backlog, Log appended before it drained, so once the spool
/// could not be written (directory not creatable, no permission, disk full) the append threw before
/// the sink was retried — a recovered sink was never used again, and every later entry was lost.
/// </summary>
public sealed class DurableSpoolUnwritableTests
{
    private sealed class FlakyTransport : ITransport
    {
        public bool Up = true;
        public List<string> Delivered { get; } = new();

        public void Log(IReadOnlyDictionary<string, object?> entry)
        {
            if (!Up) throw new IOException("sink down");
            Delivered.Add(entry["message"] as string ?? "");
        }
    }

    private static Dictionary<string, object?> Entry(string message) => new() { ["message"] = message };

    [Fact]
    public void A_spool_that_cannot_be_created_does_not_stop_the_sink_from_being_retried()
    {
        // The spool's directory is a FILE: Directory.CreateDirectory throws on every append.
        string blocker = Path.Combine(Path.GetTempPath(), "sl4n-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "");
        try
        {
            FlakyTransport inner = new() { Up = false };
            DurableFileTransport durable = new(inner, Path.Combine(blocker, "spool.jsonl"));

            Action lost = () => durable.Log(Entry("during the outage"));
            lost.Should().Throw<IOException>("an entry neither delivered nor spooled is a failure the worker counts");

            inner.Up = true;
            durable.Log(Entry("after recovery 1"));
            durable.Log(Entry("after recovery 2"));

            inner.Delivered.Should().Equal("after recovery 1", "after recovery 2");
        }
        finally { File.Delete(blocker); }
    }

    [Fact]
    public void A_spool_that_turned_read_only_is_still_drained_and_the_new_entry_follows_in_order()
    {
        if (OperatingSystem.IsWindows()) return;   // the read-only spool is set up with Unix modes

        string path = Path.Combine(Path.GetTempPath(), "sl4n-durable-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            FlakyTransport inner = new() { Up = false };
            DurableFileTransport durable = new(inner, path);
            durable.Log(Entry("spooled"));
            File.SetUnixFileMode(path, UnixFileMode.UserRead);   // appends now throw

            inner.Up = true;
            durable.Log(Entry("live"));

            inner.Delivered.Should().Equal("spooled", "live");
            File.Exists(path).Should().BeFalse("the backlog drained");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
