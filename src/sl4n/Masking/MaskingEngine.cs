using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Sl4n;

/// <summary>
/// Applies the masking rules to a log entry's fields. Matching is by field NAME, first rule wins,
/// and the per-key decision is cached — key names repeat across entries while values change, so the
/// rule scan does not belong on the hot path.
///
/// It never throws: a custom-mask failure or a regex timeout redacts that field fail-secure and
/// reports through the error hook.
/// </summary>
public sealed class MaskingEngine
{
    /// <summary>Value substituted for a non-string under a sensitive key, or a masking failure.</summary>
    internal const string Redacted = "[REDACTED]";

    /// <summary>
    /// Cap for the per-key-name decision cache. Bounded so attacker-controlled key names
    /// (a hostile payload generating unique keys per log) cannot grow memory: past the cap,
    /// new keys still mask correctly — they just pay the rule scan, uncached.
    /// </summary>
    internal const int DecisionCacheMax = 4096;

    private readonly IReadOnlyList<MaskingRule>     _rules;
    private readonly Action<Exception, string>?     _onMaskingError;

    // Per-key-name decision cache: key → matched rule (or null for "no rule matched").
    // Field NAMES repeat across log entries while values change, yet every key paid the
    // full rule scan per log — and custom config rules are runtime-interpreted regexes.
    // Caching the DECISION (never the value) removes the scan from the hot path. Family
    // fix (found by the Java port's JMH suite; landed in JS and Python the same day).
    // Deterministic by design: the decision depends only on the key name and the rule
    // set, which is immutable after construction — so no invalidation is ever needed.
    private readonly ConcurrentDictionary<string, MaskingRule?> _decisionCache = new();

    /// <summary>Builds an engine over an explicit rule list. Prefer <see cref="Create"/> to go through configuration.</summary>
    /// <param name="rules">Evaluated in order; the first match wins. Copied: a rule added to the
    /// caller's list afterwards never applies (the decision cache depends on a fixed rule set).</param>
    /// <param name="onMaskingError">Called with the exception and the field name when masking a field fails.</param>
    public MaskingEngine(IReadOnlyList<MaskingRule> rules, Action<Exception, string>? onMaskingError = null)
    {
        _rules          = rules.ToArray();   // R15, review 2026-12-12: the caller's list kept, the cache went stale
        _onMaskingError = onMaskingError;
    }

    /// <summary>
    /// Builds an engine from configuration: the custom rules first, each compiled with the
    /// configured ReDoS timeout, then the built-in ones when enabled. The first match wins, so a
    /// custom rule decides its field even when a built-in one also matches it (since 1.3.0; until
    /// then the built-in rules went first and a custom rule could never override one).
    /// </summary>
    /// <param name="config">The masking section.</param>
    /// <param name="onMaskingError">Overrides <see cref="MaskingConfig.OnMaskingError"/> when supplied.</param>
    /// <exception cref="Sl4nConfigurationException">A rule has no pattern (missing, empty, or written
    /// as an array or an object, which binds as none). Or a rule's strategy is not a member of
    /// <see cref="MaskingStrategy"/> — a cast in code. From <c>AddSl4n(IConfiguration)</c> such a
    /// value is rejected earlier, on the text as written. Raised where the services are built, at
    /// host start, never from the logging path.</exception>
    public static MaskingEngine Create(MaskingConfig config, Action<Exception, string>? onMaskingError = null)
    {
        List<MaskingRule> rules = new();

        TimeSpan timeout = config.RegexTimeoutMs > 0
            ? TimeSpan.FromMilliseconds(config.RegexTimeoutMs)
            : Regex.InfiniteMatchTimeout;

        for (int i = 0; i < config.Rules.Count; i++)
        {
            MaskingRuleConfig rc = config.Rules[i];

            // A rule with no pattern masks nothing: skipping it left the field it was written for in
            // clear, with no word (a typo in the key, an array, an empty string). As in Node, a rule
            // needs a pattern.
            if (string.IsNullOrWhiteSpace(rc.Pattern))
                throw new Sl4nConfigurationException(
                    $"Masking rule {i} has no pattern, so it would mask nothing. Write \"pattern\" as one " +
                    "regular expression for the field names it covers, e.g. \"^(cvv|cvc)$\". An array, an " +
                    "object or an empty string binds as no pattern.");

            // An undefined strategy has no safe guess: until 1.3.0 it let the value through in clear.
            if (!MaskingRule.IsKnown(rc.Strategy))
                throw new Sl4nConfigurationException(
                    $"Masking rule {i} (pattern '{rc.Pattern}') has strategy '{rc.Strategy}', which is not a " +
                    $"{nameof(MaskingStrategy)}. Use one of: {MaskingRule.KnownNames}.");

            // Runtime regex (no RegexOptions.Compiled → stays AOT-safe); timeout guards ReDoS.
            Regex pattern = new(rc.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, timeout);

            // An explicit spec wins over the strategy's preset, as in SyntropyLog.
            if (rc.Spec is not null)
            {
                rules.Add(new MaskingRule(pattern, rc.Spec));
                continue;
            }

            // Custom cannot carry a function from config → fail-safe to FullMask (over-mask).
            MaskingStrategy strategy = rc.Strategy == MaskingStrategy.Custom
                ? MaskingStrategy.FullMask
                : rc.Strategy;
            rules.Add(new MaskingRule(pattern, strategy));
        }

        // After the custom rules: whoever writes a rule for a field decides that field.
        if (config.EnableDefaultRules)
            rules.AddRange(DefaultRules.Build());

        return new MaskingEngine(rules, onMaskingError ?? config.OnMaskingError);
    }

    /// <summary>
    /// Projects <paramref name="state"/> with every value masked according to its key. Lazy: nothing
    /// runs until the sequence is enumerated, and with no rules configured the input is returned
    /// as-is, allocating nothing.
    /// </summary>
    public IEnumerable<KeyValuePair<string, object?>> Apply(
        IEnumerable<KeyValuePair<string, object?>> state)
    {
        if (_rules.Count == 0) return state;
        return state.Select(kv => KeyValuePair.Create(kv.Key, MaskValue(kv.Key, kv.Value)));
    }

    /// <summary>
    /// True when a masking rule applies to this key name — served from the decision cache,
    /// so callers (e.g. the worker deciding whether to re-render the message from masked
    /// values) pay a dictionary hit. A regex timeout answers <c>true</c>: fail-secure,
    /// assume sensitive.
    /// </summary>
    public bool HasRuleFor(string key)
    {
        try
        {
            return FindMatchingRule(key) is not null;
        }
        catch (RegexMatchTimeoutException ex)
        {
            _onMaskingError?.Invoke(ex, key);
            return true; // fail-secure; transient → not cached
        }
    }

    /// <summary>
    /// Masks one value by its key — the per-pair form of <see cref="Apply"/>, for a caller that
    /// needs the raw and the masked value out of a SINGLE pass over the state (the worker building
    /// a masked and an unmasked projection at once). Same decision, same cache, same fail-secure
    /// behaviour; equivalence with <see cref="Apply"/> is pinned by test.
    /// </summary>
    internal object? MaskOne(string key, object? value) =>
        _rules.Count == 0 ? value : MaskValue(key, value);

    /// <summary>
    /// <see cref="MaskOne(string, object)"/> that also says whether a rule applies to the key — what
    /// <see cref="HasRuleFor"/> answers — from ONE evaluation. Asked separately, a regex timeout (never
    /// cached) ran twice per field: reported twice, counted twice, twice the time (R12, review
    /// 2026-12-12). The rule is evaluated even for a null value, as <see cref="HasRuleFor"/> did.
    /// </summary>
    internal object? MaskOne(string key, object? value, out bool hasRule)
    {
        hasRule = false;
        if (_rules.Count == 0) return value;

        MaskingRule? rule;
        try
        {
            rule = FindMatchingRule(key);
        }
        catch (RegexMatchTimeoutException ex)
        {
            _onMaskingError?.Invoke(ex, key);
            hasRule = true;                              // fail-secure: assume sensitive
            return value is null ? null : Redacted;
        }

        hasRule = rule is not null;
        return value is null ? null : ApplyRule(rule, key, value);
    }

    private object? MaskValue(string key, object? value)
    {
        if (value is null) return null;

        MaskingRule? rule;
        try
        {
            rule = FindMatchingRule(key);
        }
        catch (RegexMatchTimeoutException ex)
        {
            _onMaskingError?.Invoke(ex, key);
            return Redacted; // fail-secure: couldn't evaluate the rule → redact
        }

        return ApplyRule(rule, key, value);
    }

    private object? ApplyRule(MaskingRule? rule, string key, object value)
    {
        if (rule is null) return value;

        // A non-string value under a sensitive key is fully redacted — never stringify-then-mask,
        // so an object/array/number under a sensitive-named field can't leak its contents.
        if (value is not string s) return Redacted;

        try
        {
            return rule.Apply(s);
        }
        catch (Exception ex)
        {
            _onMaskingError?.Invoke(ex, key);
            return Redacted; // masking never throws — logging keeps working
        }
    }

    /// <summary>
    /// First rule whose key-pattern matches (order preserved → first wins), served from the
    /// bounded decision cache when the key name has been seen before. A ReDoS timeout during
    /// the scan propagates WITHOUT being cached — a transient failure must not poison the
    /// decision for a key that would normally evaluate fine.
    /// </summary>
    private MaskingRule? FindMatchingRule(string key)
    {
        if (_decisionCache.TryGetValue(key, out MaskingRule? cached))
            return cached; // null here means cached "no rule matched"

        MaskingRule? found = ScanRules(key); // may throw RegexMatchTimeoutException — bypasses the cache
        if (_decisionCache.Count < DecisionCacheMax)
            _decisionCache.TryAdd(key, found);

        return found;
    }

    /// <summary>The uncached scan: every rule, in order. Depends only on key + rule set.</summary>
    private MaskingRule? ScanRules(string key)
    {
        for (int i = 0; i < _rules.Count; i++)
        {
            if (_rules[i].Matches(key)) return _rules[i];
        }
        return null;
    }

    /// <summary>Entries currently held by the decision cache (test hook).</summary>
    internal int DecisionCacheSize => _decisionCache.Count;
}
