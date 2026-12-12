using Microsoft.Extensions.Options;

namespace Sl4n;

/// <summary>
/// Rejects, when the options are read, a bound configuration that cannot do what it says —
/// whichever way it was written (configuration or code). Registered by every <c>AddSl4n</c>.
/// <see cref="Sl4nConfigurationValidator"/> covers what only the configuration text shows.
/// </summary>
internal sealed class Sl4nOptionsValidator : IValidateOptions<Sl4nConfig>
{
    public ValidateOptionsResult Validate(string? name, Sl4nConfig options)
    {
        if (name is not null && name != Options.DefaultName) return ValidateOptionsResult.Skip;

        List<string> failures = OutboundNamesSharedByTwoFields(options.Context)
            .Select(c =>
                $"Context.Outbound[\"{c.Target}\"] maps {string.Join(" and ", c.Fields)} to the same name " +
                $"'{c.Name}', so only one of them would travel. Give each field its own name.")
            .ToList();

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>
    /// Per target, the outbound names that two or more fields map to. Compared ignoring case: HTTP
    /// header names are case-insensitive, and two names that differ only by case are a slip anywhere.
    /// R6, code review 2026-12-12. Pure.
    /// </summary>
    internal static IReadOnlyList<(string Target, string Name, string[] Fields)> OutboundNamesSharedByTwoFields(
        ContextConfig context) =>
        context.Outbound
            .SelectMany(target => target.Value
                .GroupBy(field => field.Value, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => (target.Key, group.Key, group.Select(field => field.Key).ToArray())))
            .ToList();
}
