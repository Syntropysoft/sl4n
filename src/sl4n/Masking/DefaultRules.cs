namespace Sl4n;

/// <summary>
/// The built-in rules, in SyntropyLog's order (identifiers first, then credentials) — the first
/// match wins, so the order decides a name that contains two terms (<c>email_password</c> is an
/// email). Identifiers keep a hint for debugging; credentials are redacted whole, with no length.
/// </summary>
internal static class DefaultRules
{
    public static IReadOnlyList<MaskingRule> Build() =>
    [
        new MaskingRule(MaskingPatterns.CreditCardField(), MaskingStrategy.LastFour),
        new MaskingRule(MaskingPatterns.SsnField(),        MaskingStrategy.LastFour),
        new MaskingRule(MaskingPatterns.EmailField(),      MaskingStrategy.Email),
        new MaskingRule(MaskingPatterns.PhoneField(),      MaskingStrategy.LastFour),
        new MaskingRule(MaskingPatterns.PasswordField(),   MaskingStrategy.Redact),
        new MaskingRule(MaskingPatterns.TokenField(),      MaskingStrategy.Redact),
        new MaskingRule(MaskingPatterns.CredentialField(), MaskingStrategy.Redact),
    ];
}
