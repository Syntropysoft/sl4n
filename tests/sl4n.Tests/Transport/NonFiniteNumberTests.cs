using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// A <c>double</c> or <c>float</c> NaN or ±Infinity made <c>Utf8JsonWriter.WriteNumberValue</c> throw,
/// so the whole line was lost from the JSON console and from the durable spool — during an outage,
/// the entry that started it was neither delivered nor spooled. Decided (2026-12-12, Gabriel):
/// written as the strings "NaN", "Infinity", "-Infinity" (Node's JSON.stringify gives null and loses
/// the value). R8 of the 2026-12-12 review.
/// </summary>
public sealed class NonFiniteNumberTests
{
    public static TheoryData<object, string> NonFinite => new()
    {
        { double.NaN, "NaN" },
        { double.PositiveInfinity, "Infinity" },
        { double.NegativeInfinity, "-Infinity" },
        { float.NaN, "NaN" },
        { float.PositiveInfinity, "Infinity" },
        { float.NegativeInfinity, "-Infinity" },
    };

    // The line ConsoleTransport writes, built with the writer it uses — without redirecting
    // Console.Out, which is process-wide and raced other tests that redirect it.
    private static string JsonLine(Dictionary<string, object?> entry)
    {
        System.Buffers.ArrayBufferWriter<byte> buffer = new(256);
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            foreach (KeyValuePair<string, object?> kv in entry)
            {
                writer.WritePropertyName(kv.Key);
                JsonValueWriter.Write(writer, kv.Value);
            }
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    [Theory]
    [MemberData(nameof(NonFinite))]
    public void The_line_is_written_with_the_value_as_a_string(object value, string written)
    {
        string line = JsonLine(new Dictionary<string, object?> { ["message"] = "hit rate", ["rate"] = value });

        using JsonDocument doc = JsonDocument.Parse(line);
        doc.RootElement.GetProperty("message").GetString().Should().Be("hit rate");
        doc.RootElement.GetProperty("rate").GetString().Should().Be(written);
    }

    [Fact]
    public void A_finite_number_is_still_a_number()
    {
        string line = JsonLine(new Dictionary<string, object?> { ["rate"] = 0.5 });

        using JsonDocument doc = JsonDocument.Parse(line);
        doc.RootElement.GetProperty("rate").GetDouble().Should().Be(0.5);
    }

    private sealed class FlakyTransport : ITransport
    {
        public bool Up;
        public List<Dictionary<string, object?>> Delivered { get; } = new();

        public void Log(IReadOnlyDictionary<string, object?> entry)
        {
            if (!Up) throw new IOException("sink down");
            Delivered.Add(new Dictionary<string, object?>(entry));
        }
    }

    [Fact]
    public void The_entry_that_starts_an_outage_is_spooled_and_delivered_on_recovery()
    {
        string path = Path.Combine(Path.GetTempPath(), "sl4n-nonfinite-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            FlakyTransport inner = new() { Up = false };
            DurableFileTransport durable = new(inner, path);

            durable.Log(new Dictionary<string, object?> { ["message"] = "m1", ["rate"] = double.NaN });
            inner.Up = true;
            durable.Log(new Dictionary<string, object?> { ["message"] = "m2" });

            inner.Delivered.Select(e => e["message"]).Should().Equal("m1", "m2");
            inner.Delivered[0]["rate"].Should().Be("NaN");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
