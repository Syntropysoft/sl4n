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
        IConfigurationSection? rules = Child(Child(section, nameof(Sl4nConfig.Masking)), nameof(MaskingConfig.Rules));
        if (rules is null) return invalid;
        foreach (IConfigurationSection rule in rules.GetChildren())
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

    // Found among the children, not with GetSection: the path then carries each key as the user
    // wrote it, and the error message points at their own text.
    private static IConfigurationSection? Child(IConfiguration? parent, string key) =>
        parent?.GetChildren().FirstOrDefault(child =>
            string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase));
}
