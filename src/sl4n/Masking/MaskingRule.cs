using System.Text.RegularExpressions;

namespace Sl4n;

/// <summary>
/// One masking rule: a field-NAME pattern plus how to redact the values under it. Rules are matched
/// against the key, never against the value's contents, and the first match wins.
/// </summary>
public sealed class MaskingRule
{
    private readonly Regex                _keyPattern;
    private readonly MaskingStrategy      _strategy;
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
        _strategy   = strategy;
        _customMask = customMask;
    }

    /// <summary>True when this rule governs <paramref name="key"/>.</summary>
    public bool Matches(string key) => _keyPattern.IsMatch(key);

    /// <summary>Redacts <paramref name="value"/> according to this rule's strategy.</summary>
    public string Apply(string value) => _strategy switch
    {
        MaskingStrategy.Email    => MaskEmail(value),
        MaskingStrategy.FullMask => new string('*', value.Length),
        MaskingStrategy.LastFour => MaskLastFour(value),
        MaskingStrategy.Custom   => _customMask!(value),
        MaskingStrategy.Redact   => MaskingEngine.Redacted,
        // Unreachable: the constructor rejects anything else. Fail-secure if it ever is not.
        _                        => MaskingEngine.Redacted
    };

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

    private static string MaskEmail(string value)
    {
        int atIndex = value.IndexOf('@');
        if (atIndex <= 1) return new string('*', value.Length);

        string local  = value[..atIndex];
        string domain = value[atIndex..];

        if (local.Length <= 2) return new string('*', local.Length) + domain;

        return local[0] + new string('*', local.Length - 2) + local[^1] + domain;
    }

    private static string MaskLastFour(string value)
    {
        if (value.Length <= 4) return new string('*', value.Length);
        return new string('*', value.Length - 4) + value[^4..];
    }
}
