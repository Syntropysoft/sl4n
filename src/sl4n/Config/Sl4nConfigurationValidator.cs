using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Sl4n;

/// <summary>
/// Rejects, when the options are read, a configuration whose shape the binder would turn into
/// something other than what was written. Registered by <c>AddSl4n(IConfiguration)</c> only: it
/// checks the configuration, not the bound object, so a value set in code is never rejected here.
/// </summary>
internal sealed class Sl4nConfigurationValidator : IValidateOptions<Sl4nConfig>
{
    private readonly IConfiguration _section;

    public Sl4nConfigurationValidator(IConfiguration section) => _section = section;

    public ValidateOptionsResult Validate(string? name, Sl4nConfig options)
    {
        if (name is not null && name != Options.DefaultName) return ValidateOptionsResult.Skip;

        List<string> failures = new();
        failures.AddRange(MatrixLevelsThatAreNotArrays(_section).Select(path =>
            $"{path} must be an array of field names, e.g. [\"*\"]. A single value or an empty array " +
            "would leave that level with no context fields."));
        failures.AddRange(StrategiesThatAreNotOneName(_section).Select(s =>
            $"{s.Path} is '{s.Value}', which is not one {nameof(MaskingStrategy)} name. Write exactly one " +
            $"of: {MaskingRule.KnownNames}. A number or a comma list would run a strategy other than the " +
            "one written."));
        failures.AddRange(SpecFieldsNotAsWritten(_section).Select(f => $"{f.Path} is {f.Written}: {f.Problem}"));

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>
    /// Paths of the <c>loggingMatrix</c> levels that are not a non-empty array. The source-generated
    /// binder binds <c>"error": "*"</c> (or <c>sl4n__loggingMatrix__error=*</c>) and
    /// <c>"error": []</c> as an EMPTY level — no context field at that level, silently — and a single
    /// value laid over an array (an environment variable over appsettings) is ignored.
    /// </summary>
    internal static IReadOnlyList<string> MatrixLevelsThatAreNotArrays(IConfiguration section)
    {
        IConfigurationSection? matrix = Child(section, nameof(Sl4nConfig.LoggingMatrix));
        List<string> invalid = new();
        if (matrix is null) return invalid;
        foreach (IConfigurationSection level in matrix.GetChildren())
        {
            bool isNonEmptyArray = level.Value is null && level.GetChildren().Any();
            if (!isNonEmptyArray) invalid.Add(level.Path);
        }
        return invalid;
    }

    /// <summary>
    /// Masking rules whose <c>strategy</c>, as written, is not exactly one strategy's name. Both
    /// binders parse it as <c>Enum.Parse</c> does: <c>"4"</c> binds as <c>Redact</c> and
    /// <c>"FullMask, Email"</c> as <c>Email</c> (the values ORed) — a strategy other than the one
    /// written, with no word. An array or an object under the key (or an environment variable such
    /// as <c>…__strategy__0</c>) binds as no strategy at all, so the rule runs the default. A rule
    /// with no strategy keeps the default and is not listed.
    /// </summary>
    internal static IReadOnlyList<(string Path, string Value)> StrategiesThatAreNotOneName(IConfiguration section)
    {
        List<(string Path, string Value)> invalid = new();
        foreach (IConfigurationSection rule in Rules(section))
        {
            IConfigurationSection? strategy = Child(rule, nameof(MaskingRuleConfig.Strategy));
            if (strategy is null) continue;

            // Entries under the key — written as an array or an object, or laid over a name by an
            // environment variable — win over any value: the binder drops the value and runs the
            // default. Not one name either way.
            IConfigurationSection[] entries = strategy.GetChildren().ToArray();
            if (entries.Length > 0)
            {
                invalid.Add((strategy.Path, "[" + string.Join(", ", entries.Select(e => e.Value)) + "]"));
                continue;
            }
            if (strategy.Value is null || MaskingRule.IsOneName(strategy.Value)) continue;
            invalid.Add((strategy.Path, strategy.Value));
        }
        return invalid;
    }

    /// <summary>
    /// The fields of a rule's <c>spec</c> that would not run as written. <c>scope</c> is parsed as
    /// <c>Enum.Parse</c> does (<c>"1"</c> and <c>"All, Digits"</c> bind as <c>Digits</c>), so it must
    /// be exactly one name, in any case; a negative count would be read as zero; an empty
    /// <c>maskChar</c> would drop the masked characters. A name that is not a field is not checked:
    /// it is ignored, as in SyntropyLog (decided 2026-12-04).
    /// </summary>
    internal static IReadOnlyList<(string Path, string Written, string Problem)> SpecFieldsNotAsWritten(IConfiguration section)
    {
        List<(string Path, string Written, string Problem)> invalid = new();
        foreach (IConfigurationSection rule in Rules(section))
        {
            IConfigurationSection? spec = Child(rule, nameof(MaskingRuleConfig.Spec));
            if (spec is null) continue;

            // "spec": "digits" binds as no spec, and the rule would run its strategy.
            if (spec.Value is { Length: > 0 } single)
            {
                invalid.Add((spec.Path, $"'{single}'",
                    "a spec is an object of fields, e.g. { \"scope\": \"digits\", \"unmaskEnd\": 4 }."));
                continue;
            }

            // A field with entries under it ("redact": [true]) binds as its default, with no word.
            foreach (string name in SpecFields)
            {
                IConfigurationSection? field = Child(spec, name);
                IConfigurationSection[] entries = field?.GetChildren().ToArray() ?? [];
                if (entries.Length > 0)
                    invalid.Add((field!.Path, "[" + string.Join(", ", entries.Select(e => e.Value)) + "]",
                        "write a single value, not a list or an object."));
            }

            IConfigurationSection? scope = Child(spec, nameof(MaskSpec.Scope));
            if (scope?.Value is { } scopeText && !IsScopeName(scopeText))
                invalid.Add((scope.Path, $"'{scopeText}'", "write exactly one of: All, Digits."));

            foreach (string count in new[] { nameof(MaskSpec.UnmaskStart), nameof(MaskSpec.UnmaskEnd) })
            {
                IConfigurationSection? field = Child(spec, count);
                if (field?.Value is { } text
                    && int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n)
                    && n < 0)
                    invalid.Add((field.Path, $"'{text}'", "a count of characters to keep cannot be negative."));
            }

            IConfigurationSection? maskChar = Child(spec, nameof(MaskSpec.MaskChar));
            if (maskChar?.Value is "")
                invalid.Add((maskChar.Path, "''", "an empty mask character would drop the masked characters; leave it out for '*'."));
        }
        return invalid;
    }

    // MaskSpec's fields, by nameof: no reflection. A name that is not one of them is ignored.
    private static readonly string[] SpecFields =
    [
        nameof(MaskSpec.Redact), nameof(MaskSpec.UnmaskStart), nameof(MaskSpec.UnmaskEnd), nameof(MaskSpec.Scope),
        nameof(MaskSpec.KeepAfter), nameof(MaskSpec.MaskChar), nameof(MaskSpec.PreserveLength),
    ];

    private static bool IsScopeName(string text) =>
        string.Equals(text, nameof(MaskScope.All), StringComparison.OrdinalIgnoreCase)
        || string.Equals(text, nameof(MaskScope.Digits), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Positions, among the rules this section binds, of those whose <c>spec</c> is written empty
    /// (<c>"spec": {}</c>). In SyntropyLog an empty spec is a spec — every character masked, the
    /// rule's strategy ignored — but an empty section does not bind, so the rule would run its
    /// strategy. The binder adds the rules in the order of the section's children, AFTER any rule
    /// already in the list: the caller adds that offset.
    /// </summary>
    internal static IReadOnlyList<int> RulesWithAnEmptySpec(IConfiguration section)
    {
        List<int> positions = new();
        int position = 0;
        foreach (IConfigurationSection rule in Rules(section))
        {
            IConfigurationSection? spec = Child(rule, nameof(MaskingRuleConfig.Spec));
            if (spec is not null && spec.Value is null && !spec.GetChildren().Any()) positions.Add(position);
            position++;
        }
        return positions;
    }

    private static IEnumerable<IConfigurationSection> Rules(IConfiguration section) =>
        Child(Child(section, nameof(Sl4nConfig.Masking)), nameof(MaskingConfig.Rules))?.GetChildren() ?? [];

    // Found among the children, not with GetSection: the path then carries each key as the user
    // wrote it, and the error message points at their own text.
    private static IConfigurationSection? Child(IConfiguration? parent, string key) =>
        parent?.GetChildren().FirstOrDefault(child =>
            string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase));
}
