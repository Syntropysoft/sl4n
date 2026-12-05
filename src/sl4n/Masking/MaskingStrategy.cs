namespace Sl4n;

/// <summary>How a value is redacted once its field name matches a masking rule.</summary>
public enum MaskingStrategy
{
    /// <summary>Replace the whole value with asterisks — <c>hunter2</c> becomes <c>*******</c>.</summary>
    FullMask,

    /// <summary>
    /// Keep the first character and everything from the <c>@</c> on — <c>j***@example.com</c>.
    /// The family's preset: <c>{ unmaskStart: 1, keepAfter: "@" }</c>.
    /// </summary>
    Email,

    /// <summary>
    /// Mask the digits but the last four, keeping every other character —
    /// <c>****-****-****-1234</c>. The family's preset: <c>{ scope: digits, unmaskEnd: 4 }</c>. A
    /// value with four digits or fewer, or with none, is left as it is.
    /// </summary>
    LastFour,

    /// <summary>
    /// Apply the rule's own function. A rule declared from configuration cannot carry one, so it is
    /// treated as <see cref="FullMask"/> (over-mask rather than under-mask); construct a
    /// <see cref="MaskingRule"/> directly to supply the function, or give the rule a
    /// <see cref="MaskSpec"/>.
    /// </summary>
    Custom,

    /// <summary>
    /// Replace the whole value with <c>[REDACTED]</c>, whatever its length — <c>hunter2</c> and a
    /// 900-character JWT come out the same. The built-in rules use it for credentials, as
    /// SyntropyLog does, because a credential's length already says what kind it is.
    /// </summary>
    Redact
}
