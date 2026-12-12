using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace Sl4n;

/// <summary>
/// Resolves retention policy names to <see cref="RetentionPolicy"/> metadata — the .NET equivalent
/// of SyntropyLog's retention registry. Built once from <see cref="Sl4nConfig.RetentionPolicies"/>.
/// </summary>
public sealed class RetentionRegistry
{
    private readonly IReadOnlyDictionary<string, RetentionPolicy> _policies;

    /// <summary>An empty registry that resolves no policy.</summary>
    public static readonly RetentionRegistry Empty =
        new(new Dictionary<string, RetentionPolicy>());

    /// <summary>
    /// Builds a registry over a COPY of <paramref name="policies"/>, keyed case-insensitively.
    /// <see cref="Create"/> is the validating entry point.
    /// </summary>
    /// <remarks>
    /// The copy is the point. A compliance registry that could change after construction would let
    /// a window be redefined for records already written under the old one — so neither the caller's
    /// dictionary, nor the caller's policy objects (their setters are public, for binding), nor a
    /// policy the registry hands out can reach inside: each policy is copied in, and copied out
    /// (R14, review 2026-12-12 — until then only the dictionary was copied).
    /// </remarks>
    public RetentionRegistry(IReadOnlyDictionary<string, RetentionPolicy> policies) =>
        _policies = new ReadOnlyDictionary<string, RetentionPolicy>(
            policies.ToDictionary(kv => kv.Key, kv => Copy(kv.Value), StringComparer.OrdinalIgnoreCase));

    private static RetentionPolicy Copy(RetentionPolicy p) =>
        new() { Days = p.Days, Months = p.Months, Years = p.Years, Class = p.Class };

    /// <summary>
    /// Builds a registry (case-insensitive names). Null/empty yields <see cref="Empty"/>.
    /// Throws <see cref="Sl4nConfigurationException"/> if a policy declares more than one unit, or a
    /// window that ends past the last date .NET can represent — see <see cref="Validate"/>.
    /// </summary>
    public static RetentionRegistry Create(IReadOnlyDictionary<string, RetentionPolicy>? policies) =>
        CreateAsOf(policies, DateOnly.FromDateTime(DateTime.UtcNow));

    // `today` is the date the windows are checked from: the host's start, on the public path.
    internal static RetentionRegistry CreateAsOf(IReadOnlyDictionary<string, RetentionPolicy>? policies, DateOnly today)
    {
        if (policies is null || policies.Count == 0) return Empty;
        RetentionRegistry registry = new(policies);   // copy first: what is validated is what is kept
        Validate(registry._policies, today);
        return registry;
    }

    /// <summary>
    /// Rejects a policy that declares Days AND Months AND/OR Years. This runs while the services
    /// are built — at startup, not on the logging path — because an ambiguous compliance window has
    /// no safe default: picking one silently would mean records swept on a date nobody chose.
    /// Failing to start is loud, immediate, and fixable; the alternative is discovered at audit time.
    /// </summary>
    /// <remarks>
    /// A window that ends past <see cref="DateOnly.MaxValue"/> (<c>{ "years": 9999 }</c>, a natural
    /// way to write «keep forever») is rejected here too: computed per entry, it overflowed on the
    /// logging path and every entry it tagged was dropped — the very records it was declared for.
    /// It is checked from the day the host starts.
    /// </remarks>
    private static void Validate(IReadOnlyDictionary<string, RetentionPolicy> policies, DateOnly today)
    {
        foreach (KeyValuePair<string, RetentionPolicy> kv in policies)
        {
            if (RetentionWindow.HasAmbiguousUnit(kv.Value))
                throw new Sl4nConfigurationException(
                    $"Retention policy '{kv.Key}' declares more than one unit " +
                    $"(Days={kv.Value.Days}, Months={kv.Value.Months}, Years={kv.Value.Years}). " +
                    "Declare exactly one: Days, Months or Years.");

            if (!RetentionWindow.IsComputable(today, kv.Value))
                throw new Sl4nConfigurationException(
                    $"Retention policy '{kv.Key}' (Days={kv.Value.Days}, Months={kv.Value.Months}, " +
                    $"Years={kv.Value.Years}) ends past {DateOnly.MaxValue:yyyy-MM-dd}, the last date " +
                    "that can be stamped: every entry tagged with it would be dropped. Declare a window " +
                    "that ends before that date.");
        }
    }

    /// <summary>
    /// Every registered policy, keyed case-insensitively — copies, built on each call. Handing out
    /// the live map or the live policies would let a consumer redefine a compliance window at
    /// runtime, including for records already written under the old one.
    /// </summary>
    public IReadOnlyDictionary<string, RetentionPolicy> Policies =>
        new ReadOnlyDictionary<string, RetentionPolicy>(
            _policies.ToDictionary(kv => kv.Key, kv => Copy(kv.Value), StringComparer.OrdinalIgnoreCase));

    /// <summary>Resolves <paramref name="name"/> to a copy of its policy, if declared. Quiet on a miss.</summary>
    public bool TryResolve(string name, [MaybeNullWhen(false)] out RetentionPolicy policy)
    {
        if (!_policies.TryGetValue(name, out RetentionPolicy? kept)) { policy = null; return false; }
        policy = Copy(kept);
        return true;
    }

    // The logging path reads the kept policy without copying it: it never writes to it, and a copy
    // per tagged entry would be an allocation for nothing.
    internal bool TryResolveKept(string name, [MaybeNullWhen(false)] out RetentionPolicy policy) =>
        _policies.TryGetValue(name, out policy);

    /// <summary>
    /// Resolves <paramref name="name"/>, or throws <see cref="RetentionPolicyNotFoundException"/>.
    /// This is the form for a write path outside the logger: a miss there is a record persisted with
    /// no retention, so it fails loudly instead of returning null. Use <see cref="TryResolve"/> when
    /// a miss is a branch rather than a bug.
    /// </summary>
    public RetentionPolicy Resolve(string name) =>
        _policies.TryGetValue(name, out RetentionPolicy? policy)
            ? Copy(policy)
            : throw new RetentionPolicyNotFoundException(name, _policies.Keys);

    /// <summary>
    /// The date <paramref name="name"/>'s window ends, counted from <paramref name="at"/> in UTC —
    /// the same answer, from the same registry and the same arithmetic, that the logger stamps as
    /// <c>retentionUntil</c>. Null when the policy declares no unit. Throws if the name is unknown.
    /// </summary>
    /// <param name="name">A registered policy name.</param>
    /// <param name="at">When the record is written. Converted to UTC, as on the logging path.</param>
    public DateOnly? Until(string name, DateTimeOffset at) =>
        TryResolveKept(name, out RetentionPolicy? policy)
            ? RetentionWindow.Until(DateOnly.FromDateTime(at.UtcDateTime), policy)
            : throw new RetentionPolicyNotFoundException(name, _policies.Keys);
}
