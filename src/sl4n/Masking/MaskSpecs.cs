using System.Text;

namespace Sl4n;

/// <summary>
/// Interprets a <see cref="MaskSpec"/> — SyntropyLog's <c>applyMask</c> (<c>maskSpec.ts</c>), kept
/// equivalent to it case for case: <c>mask-parity-cases.json</c> pins it here as in every port.
/// Pure and static; guard clauses. Characters are code points, as in JS (<c>Array.from</c>), Rust
/// and Python: a .NET <see cref="string"/> counts UTF-16 units, which would split an emoji.
/// </summary>
internal static class MaskSpecs
{
    /// <summary>SyntropyLog's <c>maskDefaultCapLength</c>: the masked run's cap without <c>PreserveLength</c>.</summary>
    internal const int CapLength = 8;

    // The built-in strategies as the family's presets (SyntropyLog's strategyToSpec). Shared and
    // never handed out, so nobody can change them.
    internal static readonly MaskSpec FullMask = new();
    internal static readonly MaskSpec Email    = new() { UnmaskStart = 1, KeepAfter = "@" };
    internal static readonly MaskSpec LastFour = new() { Scope = MaskScope.Digits, UnmaskEnd = 4 };
    internal static readonly MaskSpec Redact   = new() { Redact = true };

    /// <summary>Masks <paramref name="value"/> as <paramref name="spec"/> declares.</summary>
    public static string Apply(string value, MaskSpec spec)
    {
        if (spec.Redact) return MaskingEngine.Redacted;

        string maskChar = spec.MaskChar ?? "*";
        // From configuration a negative count stops the start; one built in code masks as zero.
        int start = Math.Max(spec.UnmaskStart, 0);
        int end   = Math.Max(spec.UnmaskEnd, 0);

        int tailAt = TailStart(value, spec.KeepAfter);
        string head = value[..tailAt];
        string tail = value[tailAt..];

        string masked = spec.Scope == MaskScope.Digits
            ? MaskDigits(head, start, end, maskChar)
            : MaskChars(head, start, end, maskChar, spec.PreserveLength);

        return masked + tail;
    }

    // Where the kept tail starts: the first occurrence of the delimiter, ordinal — as JS indexOf.
    private static int TailStart(string value, string? delimiter)
    {
        if (string.IsNullOrEmpty(delimiter)) return value.Length;
        int at = value.IndexOf(delimiter, StringComparison.Ordinal);
        return at < 0 ? value.Length : at;
    }

    private static string MaskChars(string s, int start, int end, string maskChar, bool preserveLength)
    {
        int n = CodePoints(s);
        int keepStart = Math.Min(start, n);
        int keepEnd   = Math.Min(end, n - keepStart);
        int maskedCount = n - keepStart - keepEnd;
        int bodyLength  = preserveLength ? maskedCount : Math.Min(maskedCount, CapLength);

        int headEnd   = IndexOfCodePoint(s, keepStart);
        int tailStart = IndexOfCodePoint(s, n - keepEnd);

        StringBuilder sb = new(headEnd + bodyLength * maskChar.Length + (s.Length - tailStart));
        sb.Append(s, 0, headEnd);
        for (int i = 0; i < bodyLength; i++) sb.Append(maskChar);
        sb.Append(s, tailStart, s.Length - tailStart);
        return sb.ToString();
    }

    private static string MaskDigits(string s, int start, int end, string maskChar)
    {
        int digits = 0;
        foreach (char c in s)
            if (IsAsciiDigit(c)) digits++;

        int keepStart = Math.Min(start, digits);
        int keepEnd   = Math.Min(end, digits - keepStart);
        int maskUntil = digits - keepEnd;

        StringBuilder sb = new(s.Length);
        int digit = 0;
        foreach (char c in s)
        {
            if (!IsAsciiDigit(c)) { sb.Append(c); continue; }
            if (digit >= keepStart && digit < maskUntil) sb.Append(maskChar);
            else sb.Append(c);
            digit++;
        }
        return sb.ToString();
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    // A surrogate pair is one code point; a lone surrogate counts as one, as Array.from does.
    private static bool IsPairAt(string s, int i) =>
        char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]);

    private static int CodePoints(string s)
    {
        int count = 0;
        for (int i = 0; i < s.Length; i += IsPairAt(s, i) ? 2 : 1) count++;
        return count;
    }

    // The UTF-16 index where code point number `codePoint` starts (s.Length past the last).
    private static int IndexOfCodePoint(string s, int codePoint)
    {
        int i = 0;
        for (int seen = 0; seen < codePoint && i < s.Length; seen++)
            i += IsPairAt(s, i) ? 2 : 1;
        return i;
    }
}
