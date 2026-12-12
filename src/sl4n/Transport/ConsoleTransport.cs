using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Sl4n;

/// <summary>
/// The default transport: one JSON object per line on stdout, written with <c>Utf8JsonWriter</c> —
/// no reflection, no serializer configuration, AOT-safe. This is what a log shipper expects. For
/// human-readable local output see <see cref="ClassicConsoleTransport"/>.
/// </summary>
public sealed class ConsoleTransport : ITransport
{
    /// <summary>Writes the entry as a single JSON line.</summary>
    public void Log(IReadOnlyDictionary<string, object?> entry)
    {
        ArrayBufferWriter<byte> buffer = new(256);
        using Utf8JsonWriter writer = new(buffer);
        writer.WriteStartObject();
        foreach (KeyValuePair<string, object?> kv in entry)
        {
            writer.WritePropertyName(kv.Key);
            JsonValueWriter.Write(writer, kv.Value);
        }
        writer.WriteEndObject();
        writer.Flush();
        Console.WriteLine(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }
}
