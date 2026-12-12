using System.Text.Json;

namespace Sl4n;

/// <summary>
/// Writes one entry value with <c>Utf8JsonWriter</c> — no reflection, AOT-safe. Shared by
/// <see cref="ConsoleTransport"/> and <see cref="DurableFileTransport"/>, so a value cannot be
/// written one way to stdout and another to the spool.
/// </summary>
internal static class JsonValueWriter
{
    internal static void Write(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:        writer.WriteNullValue();                   break;
            case bool b:      writer.WriteBooleanValue(b);               break;
            case int i:       writer.WriteNumberValue(i);                break;
            case long l:      writer.WriteNumberValue(l);                break;
            case double d:    WriteFloating(writer, d);                  break;
            case float f:     WriteFloating(writer, f);                  break;
            case decimal dec: writer.WriteNumberValue(dec);              break;
            case string s:    writer.WriteStringValue(s);                break;
            default:          writer.WriteStringValue(value.ToString()); break;
        }
    }

    // JSON has no NaN or Infinity: WriteNumberValue throws on them, and the whole line was lost.
    // Written as strings so the value survives (R8, review 2026-12-12, Gabriel's call; Node's
    // JSON.stringify writes null and loses it).
    private static void WriteFloating(Utf8JsonWriter writer, double d)
    {
        if (double.IsFinite(d)) { writer.WriteNumberValue(d); return; }
        writer.WriteStringValue(NonFiniteName(d));
    }

    private static void WriteFloating(Utf8JsonWriter writer, float f)
    {
        if (float.IsFinite(f)) { writer.WriteNumberValue(f); return; }
        writer.WriteStringValue(NonFiniteName(f));
    }

    // Fixed names, not ToString(): a culture can render infinity as "∞".
    internal static string NonFiniteName(double d) =>
        double.IsNaN(d) ? "NaN" : d > 0 ? "Infinity" : "-Infinity";
}
