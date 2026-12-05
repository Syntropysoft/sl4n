namespace Sl4n;

/// <summary>
/// A declarative custom masking rule, bindable from configuration.
/// </summary>
public sealed class MaskingRuleConfig
{
    /// <summary>
    /// Regex matched (case-insensitively) against the field <b>name</b>. Anchor it for exact
    /// matches, e.g. <c>^(cvv|cvc|securityCode)$</c>, or use <see cref="MaskKeys.Pattern"/>.
    /// </summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>
    /// Strategy applied to matched string values. <see cref="MaskingStrategy.Custom"/> needs a
    /// function, which configuration cannot carry: from configuration it runs
    /// <see cref="MaskingStrategy.FullMask"/>. To describe a mask of your own, use <see cref="Spec"/>.
    /// </summary>
    public MaskingStrategy Strategy { get; set; } = MaskingStrategy.FullMask;

    /// <summary>
    /// A mask of your own, as data: <c>"spec": { "scope": "digits", "unmaskStart": 2, "unmaskEnd": 1 }</c>.
    /// When set it wins over <see cref="Strategy"/>, as in SyntropyLog. A field name inside it that
    /// is not one of <see cref="MaskSpec"/>'s is ignored, as in SyntropyLog too.
    /// </summary>
    public MaskSpec? Spec { get; set; }
}
