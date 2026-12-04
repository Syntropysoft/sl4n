using System.Text.RegularExpressions;

namespace Sl4n;

/// <summary>
/// The field-name patterns behind the built-in masking rules, as source-generated regexes — no
/// runtime compilation, AOT-safe, and linear (not subject to the ReDoS timeout). Public so you can
/// reuse one when declaring a rule of your own.
/// </summary>
/// <remarks>
/// Ported from SyntropyLog's default rules (<c>getDefaultMaskingRules</c>, <c>sensitiveKeys.ts</c>):
/// each term matches ANYWHERE in the name, case-insensitive, so <c>RefreshToken</c>,
/// <c>refresh_token</c> and <c>ClientSecret</c> are covered. The price is over-masking — a name
/// that merely contains a term (<c>Monkey</c>, <c>author</c>, <c>passport</c>) is masked too, as
/// in SyntropyLog. Where sl4n differs, it masks more: an underscore is optional everywhere
/// (<c>MobileNumber</c>, <c>ConnectionString</c>), and <c>mail</c>, <c>mobile</c> and <c>tel</c>
/// are matched as the exact name only — as substrings they would mask <c>mailbox</c> or
/// <c>hotel</c>. Until 1.3.0 every pattern was anchored to the exact name.
/// </remarks>
public static partial class MaskingPatterns
{
    /// <summary>Email: <c>email</c> anywhere (<c>user_email</c>, <c>EmailAddress</c>), or exactly <c>mail</c>.</summary>
    [GeneratedRegex(@"email|^mail$", RegexOptions.IgnoreCase)]
    public static partial Regex EmailField();

    /// <summary>Password-like: <c>password</c>, <c>pass</c>, <c>pwd</c>, <c>secret</c> anywhere in the name.</summary>
    [GeneratedRegex(@"password|pass|pwd|secret", RegexOptions.IgnoreCase)]
    public static partial Regex PasswordField();

    /// <summary>
    /// Token-like: <c>token</c>, <c>key</c>, <c>jwt</c>, <c>bearer</c> and their compounds
    /// (<c>access_token</c>, <c>RefreshToken</c>, <c>api_key</c>, <c>privateKey</c>) anywhere in the name.
    /// </summary>
    [GeneratedRegex(@"token|api_?key|auth_?token|jwt|bearer|access_?token|refresh_?token|key|private_?key", RegexOptions.IgnoreCase)]
    public static partial Regex TokenField();

    /// <summary>
    /// The remaining secret-type names: <c>auth</c>, <c>authorization</c>, <c>credential</c>,
    /// connection strings, wallets, client secrets and session ids, anywhere in the name.
    /// </summary>
    [GeneratedRegex(@"auth|authorization|credential|credential_?id|connection_?string|wallet_?location|client_?secret|sentinel_?password|session_?id", RegexOptions.IgnoreCase)]
    public static partial Regex CredentialField();

    /// <summary>Card number: <c>credit_card</c>, <c>card_number</c>, <c>payment_number</c>, with or without the underscore.</summary>
    [GeneratedRegex(@"credit_?card|card_?number|payment_?number", RegexOptions.IgnoreCase)]
    public static partial Regex CreditCardField();

    /// <summary>Social security number: <c>ssn</c>, <c>social_security</c>, <c>security_number</c>, with or without the underscore.</summary>
    [GeneratedRegex(@"ssn|social_?security|security_?number", RegexOptions.IgnoreCase)]
    public static partial Regex SsnField();

    /// <summary>Phone: <c>phone</c> or <c>mobile_number</c> anywhere, or exactly <c>mobile</c> or <c>tel</c>.</summary>
    [GeneratedRegex(@"phone|mobile_?number|^(mobile|tel)$", RegexOptions.IgnoreCase)]
    public static partial Regex PhoneField();
}
