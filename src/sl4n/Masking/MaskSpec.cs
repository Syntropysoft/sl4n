namespace Sl4n;

/// <summary>
/// A masking instruction written as data — SyntropyLog's <c>MaskSpec</c>, the primitive every port
/// of the family interprets the same way (a shared fixture asserts it). The built-in strategies are
/// presets that expand to one of these; a rule can also carry its own, from code or from
/// configuration:
/// <code>{ "pattern": "^cuit$", "spec": { "scope": "digits", "unmaskStart": 2, "unmaskEnd": 1 } }</code>
/// turns <c>20-12345678-9</c> into <c>20-********-9</c>.
/// <para>It does what it declares, also when that shows the whole value: <c>"12"</c> with
/// <c>unmaskEnd: 4</c> stays <c>"12"</c>, and a value with no digits is left as it is by
/// <see cref="MaskScope.Digits"/>. Characters are counted as the family counts them, by code point.</para>
/// </summary>
public sealed class MaskSpec
{
    /// <summary>Replace the whole value with <c>[REDACTED]</c>. Wins over everything else.</summary>
    public bool Redact { get; set; }

    /// <summary>Keep the first N units — characters, or digits under <see cref="MaskScope.Digits"/>.</summary>
    public int UnmaskStart { get; set; }

    /// <summary>Keep the last N units — characters, or digits under <see cref="MaskScope.Digits"/>.</summary>
    public int UnmaskEnd { get; set; }

    /// <summary>What is masked: every character, or only the ASCII digits (separators are kept).</summary>
    public MaskScope Scope { get; set; } = MaskScope.All;

    /// <summary>
    /// Keep everything from the first occurrence of this text onward, as written — <c>"@"</c> keeps
    /// an email's domain. Not found, or empty: the whole value is masked.
    /// </summary>
    public string? KeepAfter { get; set; }

    /// <summary>The mask character (default <c>*</c>).</summary>
    public string MaskChar { get; set; } = "*";

    /// <summary>
    /// One mask character per masked character (default). When false, the masked run is capped at
    /// 8, so the length does not show. Ignored under <see cref="MaskScope.Digits"/>.
    /// </summary>
    public bool PreserveLength { get; set; } = true;

    internal MaskSpec Copy() => new()
    {
        Redact = Redact, UnmaskStart = UnmaskStart, UnmaskEnd = UnmaskEnd, Scope = Scope,
        KeepAfter = KeepAfter, MaskChar = MaskChar, PreserveLength = PreserveLength,
    };
}

/// <summary>What a <see cref="MaskSpec"/> masks.</summary>
public enum MaskScope
{
    /// <summary>Every character.</summary>
    All,

    /// <summary>Only the ASCII digits <c>0</c>–<c>9</c>; every other character is kept as it is.</summary>
    Digits,
}
