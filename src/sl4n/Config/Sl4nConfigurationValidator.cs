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

        IReadOnlyList<string> invalid = MatrixLevelsThatAreNotArrays(_section);
        if (invalid.Count == 0) return ValidateOptionsResult.Success;

        return ValidateOptionsResult.Fail(invalid.Select(path =>
            $"{path} must be an array of field names, e.g. [\"*\"]. A single value or an empty array " +
            "would leave that level with no context fields."));
    }

    /// <summary>
    /// Paths of the <c>loggingMatrix</c> levels that are not a non-empty array. The source-generated
    /// binder binds <c>"error": "*"</c> (or <c>sl4n__loggingMatrix__error=*</c>) and
    /// <c>"error": []</c> as an EMPTY level — no context field at that level, silently — and a single
    /// value laid over an array (an environment variable over appsettings) is ignored.
    /// </summary>
    internal static IReadOnlyList<string> MatrixLevelsThatAreNotArrays(IConfiguration section)
    {
        // Found among the children, not with GetSection: the path then carries the key as the user
        // wrote it ("loggingMatrix"), and the error message points at their own text.
        IConfigurationSection? matrix = section.GetChildren().FirstOrDefault(child =>
            string.Equals(child.Key, nameof(Sl4nConfig.LoggingMatrix), StringComparison.OrdinalIgnoreCase));
        List<string> invalid = new();
        if (matrix is null) return invalid;
        foreach (IConfigurationSection level in matrix.GetChildren())
        {
            bool isNonEmptyArray = level.Value is null && level.GetChildren().Any();
            if (!isNonEmptyArray) invalid.Add(level.Path);
        }
        return invalid;
    }
}
