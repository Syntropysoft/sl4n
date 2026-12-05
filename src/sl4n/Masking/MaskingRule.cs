using System.Text.RegularExpressions;

namespace Sl4n;

/// <summary>
/// One masking rule: a field-NAME pattern plus how to redact the values under it. Rules are matched
/// against the key, never against the value's contents, and the first match wins.
/// </summary>
public sealed class MaskingRule
{
    private readonly Regex                _keyPattern;
    private readonly MaskSpec?            _spec;       // null only for Custom: its function decides
    private readonly Func<string, string>? _customMask;

    /// <summary>Builds a rule.</summary>
    /// <param name="keyPattern">Matched against the field name. Prefer <see cref="MaskingPatterns"/>' source-generated regexes.</param>
    /// <param name="strategy">How to redact a matching value.</param>
    /// <param name="customMask">Required when <paramref name="strategy"/> is <see cref="MaskingStrategy.Custom"/>. It must not throw; if it does, the field is redacted fail-secure and <c>OnMaskingError</c> fires.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="strategy"/> is not a member of
    /// <see cref="MaskingStrategy"/> (a cast such as <c>(MaskingStrategy)99</c>): there is no way to
    /// know how it should redact, and until 1.3.0 such a rule let the value through in clear.</exception>
    public MaskingRule(Regex keyPattern, MaskingStrategy strategy, Func<string, string>? customMask = null)
    {
        if (!IsKnown(strategy))
            throw new ArgumentOutOfRangeException(nameof(strategy), strategy,
                $"Not a {nameof(MaskingStrategy)}. Use one of: {KnownNames}.");

        _keyPattern = keyPattern;
        _spec       = PresetOf(strategy);
        _customMask = customMask;
    }

    /// <summary>Builds a rule that masks with its own <see cref="MaskSpec"/>.</summary>
    /// <param name="keyPattern">Matched against the field name.</param>
    /// <param name="spec">How to mask a matching value. Copied: changing it afterwards does not change the rule.</param>
    public MaskingRule(Regex keyPattern, MaskSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        _keyPattern = keyPattern;
        _spec       = spec.Copy();
    }

    // The built-in strategies are the family's presets (SyntropyLog's strategyToSpec).
    private static MaskSpec? PresetOf(MaskingStrategy strategy) => strategy switch
    {
        MaskingStrategy.FullMask => MaskSpecs.FullMask,
        MaskingStrategy.Email    => MaskSpecs.Email,
        MaskingStrategy.LastFour => MaskSpecs.LastFour,
        MaskingStrategy.Redact   => MaskSpecs.Redact,
        _                        => null, // Custom
    };

    /// <summary>True when this rule governs <paramref name="key"/>.</summary>
    public bool Matches(string key) => _keyPattern.IsMatch(key);

    /// <summary>Redacts <paramref name="value"/> according to this rule's strategy or spec.</summary>
    public string Apply(string value)
    {
        if (_spec is not null) return MaskSpecs.Apply(value, _spec);
        // Custom: its function decides. Built without one, it masks every character — SyntropyLog's
        // strategyToSpec falls to the same preset for Custom with no function.
        return _customMask is not null ? _customMask(value) : MaskSpecs.Apply(value, MaskSpecs.FullMask);
    }

    /// <summary>
    /// True for a member of <see cref="MaskingStrategy"/>. An enum accepts any number — and both
    /// configuration binders produce one from <c>"99"</c> or <c>"Redact, LastFour"</c> — so a
    /// strategy is checked before a rule is built. Listed by hand: no reflection, Native AOT safe.
    /// </summary>
    internal static bool IsKnown(MaskingStrategy strategy) => strategy is
        MaskingStrategy.FullMask or MaskingStrategy.Email or MaskingStrategy.LastFour
        or MaskingStrategy.Custom or MaskingStrategy.Redact;

    /// <summary>The strategies' names, in the enum's order. <c>nameof</c>, not reflection.</summary>
    internal static readonly string[] KnownNameList =
    [
        nameof(MaskingStrategy.FullMask), nameof(MaskingStrategy.Email), nameof(MaskingStrategy.LastFour),
        nameof(MaskingStrategy.Custom), nameof(MaskingStrategy.Redact),
    ];

    internal static readonly string KnownNames = string.Join(", ", KnownNameList);

    /// <summary>
    /// Whether <paramref name="text"/> is exactly one strategy's name, in any case. A number, a
    /// comma list or padding is not, though <c>Enum.Parse</c> — and so both configuration binders —
    /// would turn it into some strategy.
    /// </summary>
    internal static bool IsOneName(string text) =>
        Array.Exists(KnownNameList, name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));
}
