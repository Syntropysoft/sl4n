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
        // A negative count is read as zero: it masks more, never less. (From configuration it
        // never gets here: Sl4nConfigurationValidator rejects it at start.)
        int start = Math.Max(spec.UnmaskStart, 0);
        int end   = Math.Max(spec.UnmaskEnd, 0);

        // The value is [head to mask][kept tail from KeepAfter on]; the result is built in ONE
        // string of the exact length — this runs for every masked value on the worker.
        int headLength = TailStart(value, spec.KeepAfter);

        return spec.Scope == MaskScope.Digits
            ? MaskDigits(value, headLength, start, end, maskChar)
            : MaskChars(value, headLength, start, end, maskChar, spec.PreserveLength);
    }

    // Where the kept tail starts: the first occurrence of the delimiter, ordinal — as JS indexOf.
    private static int TailStart(string value, string? delimiter)
    {
        if (string.IsNullOrEmpty(delimiter)) return value.Length;
        int at = value.IndexOf(delimiter, StringComparison.Ordinal);
        return at < 0 ? value.Length : at;
    }

    private static string MaskChars(string value, int headLength, int start, int end, string maskChar, bool preserveLength)
    {
        ReadOnlySpan<char> head = value.AsSpan(0, headLength);
        int n = CodePoints(head);
        int keepStart = Math.Min(start, n);
        int keepEnd   = Math.Min(end, n - keepStart);
        int maskedCount = n - keepStart - keepEnd;
        int bodyLength  = preserveLength ? maskedCount : Math.Min(maskedCount, CapLength);

        // [value up to keptHead][body of mask chars][value from keptFrom on: the head's kept end
        // and the KeepAfter tail, which follow each other].
        int keptHead = IndexOfCodePoint(head, keepStart);
        int keptFrom = IndexOfCodePoint(head, n - keepEnd);
        int length   = keptHead + bodyLength * maskChar.Length + (value.Length - keptFrom);

        return string.Create(length, (value, keptHead, keptFrom, bodyLength, maskChar), static (dst, s) =>
        {
            s.value.AsSpan(0, s.keptHead).CopyTo(dst);
            int at = s.keptHead;
            for (int i = 0; i < s.bodyLength; i++, at += s.maskChar.Length)
                s.maskChar.AsSpan().CopyTo(dst[at..]);
            s.value.AsSpan(s.keptFrom).CopyTo(dst[at..]);
        });
    }

    private static string MaskDigits(string value, int headLength, int start, int end, string maskChar)
    {
        int digits = 0;
        foreach (char c in value.AsSpan(0, headLength))
            if (IsAsciiDigit(c)) digits++;

        int keepStart = Math.Min(start, digits);
        int keepEnd   = Math.Min(end, digits - keepStart);
        int maskUntil = digits - keepEnd;
        int length    = value.Length + (maskUntil - keepStart) * (maskChar.Length - 1);

        return string.Create(length, (value, headLength, keepStart, maskUntil, maskChar), static (dst, s) =>
        {
            int at = 0, digit = 0;
            foreach (char c in s.value.AsSpan(0, s.headLength))
            {
                bool masked = IsAsciiDigit(c) && digit >= s.keepStart && digit < s.maskUntil;
                if (IsAsciiDigit(c)) digit++;
                if (!masked) { dst[at++] = c; continue; }
                s.maskChar.AsSpan().CopyTo(dst[at..]);
                at += s.maskChar.Length;
            }
            s.value.AsSpan(s.headLength).CopyTo(dst[at..]);
        });
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    // A surrogate pair is one code point; a lone surrogate counts as one, as Array.from does.
    private static bool IsPairAt(ReadOnlySpan<char> s, int i) =>
        char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]);

    private static int CodePoints(ReadOnlySpan<char> s)
    {
        int count = 0;
        for (int i = 0; i < s.Length; i += IsPairAt(s, i) ? 2 : 1) count++;
        return count;
    }

    // The UTF-16 index where code point number `codePoint` starts (s.Length past the last).
    private static int IndexOfCodePoint(ReadOnlySpan<char> s, int codePoint)
    {
        int i = 0;
        for (int seen = 0; seen < codePoint && i < s.Length; seen++)
            i += IsPairAt(s, i) ? 2 : 1;
        return i;
    }
}
