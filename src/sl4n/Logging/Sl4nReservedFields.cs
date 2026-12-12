namespace Sl4n;

/// <summary>
/// The fields sl4n writes into every entry itself. A placeholder or scope key with one of these
/// names would overwrite the framework's value — <c>LogInformation("charged {level}", "gold")</c>
/// would turn an Information entry into a <c>gold</c> one — so the framework's value wins, and the
/// user's is dropped and reported (<see cref="Sl4nReservedFieldException"/>). The SL4N001 analyzer,
/// shipped in the package, flags a constant template that uses one at compile time. Compared
/// exactly: <c>Level</c> is the user's.
/// </summary>
public static class Sl4nReservedFields
{
    /// <summary>Every reserved name, in the order an entry carries them.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "timestamp", "level", "category", "message", "exception",
        "retention", "retentionClass", "retentionDays", "retentionUntil",
    ];

    // Called for every field on the logging thread: a switch, not a set lookup.
    internal static bool IsReserved(string key) => key switch
    {
        "timestamp" or "level" or "category" or "message" or "exception"
            or "retention" or "retentionClass" or "retentionDays" or "retentionUntil" => true,
        _ => false,
    };
}

/// <summary>
/// Reported through <c>OnLogFailure</c> — never thrown to the caller — when a log call or a scope
/// carried a field under a name sl4n writes itself (<see cref="Sl4nReservedFields"/>). The entry
/// is still written, with the framework's value; the user's was dropped. Reported once per name;
/// every occurrence is counted in <see cref="Sl4nStatsSnapshot.ReservedFieldDrops"/>.
/// </summary>
public sealed class Sl4nReservedFieldException : Exception
{
    /// <param name="fieldName">The reserved name the dropped value was logged under.</param>
    public Sl4nReservedFieldException(string fieldName)
        : base($"'{fieldName}' is a field sl4n writes itself, so it is reserved and cannot be overlapped: " +
               $"the value logged under it was dropped and the framework's kept. Rename the placeholder " +
               $"or scope key. Reserved: {string.Join(", ", Sl4nReservedFields.Names)}.")
        => FieldName = fieldName;

    /// <summary>The reserved name the dropped value was logged under.</summary>
    public string FieldName { get; }
}
