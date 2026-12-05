using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// The family's declarative masking primitive. A <see cref="MaskSpec"/> describes how to mask a
/// string as data, and every port interprets it the same way: <c>mask-parity-cases.json</c> is the
/// fixture SyntropyLog (TS, Rust), its Python and its Java ports assert, copied here byte for byte.
/// The built-in strategies are presets that expand to one spec each, as in SyntropyLog's
/// <c>strategyToSpec</c> (decided 2026-12-04: the presets are the family's).
/// </summary>
public sealed class MaskSpecTests
{
    // SHA-256 of syntropylog-native/tests/mask-parity-cases.json (SyntropyLog 543508d, 2026-06-14);
    // the Python and Java copies are the same bytes. A change here is a change to the family's
    // contract: bring it from SyntropyLog, do not edit it in place.
    private const string FixtureSha256 = "eb1fc476fee2ef850831528120e688ea85ecc86ab4ecbf7a995532a8f97e9886";

    private static string FixturePath => Path.Combine(AppContext.BaseDirectory, "Masking", "mask-parity-cases.json");

    public static TheoryData<string, string, string> FamilyCases()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(FixturePath));
        TheoryData<string, string, string> data = new();
        foreach (JsonElement c in doc.RootElement.EnumerateArray())
            data.Add(c.GetProperty("value").GetString()!, c.GetProperty("spec").GetRawText(), c.GetProperty("expected").GetString()!);
        return data;
    }

    // The fixture's spec, read field by field: the names are the family's, in camelCase.
    private static MaskSpec SpecOf(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement s = doc.RootElement;
        MaskSpec spec = new();
        if (s.TryGetProperty("redact", out JsonElement redact)) spec.Redact = redact.GetBoolean();
        if (s.TryGetProperty("unmaskStart", out JsonElement start)) spec.UnmaskStart = start.GetInt32();
        if (s.TryGetProperty("unmaskEnd", out JsonElement end)) spec.UnmaskEnd = end.GetInt32();
        if (s.TryGetProperty("scope", out JsonElement scope))
            spec.Scope = scope.GetString() == "digits" ? MaskScope.Digits : MaskScope.All;
        if (s.TryGetProperty("keepAfter", out JsonElement keepAfter)) spec.KeepAfter = keepAfter.GetString();
        if (s.TryGetProperty("maskChar", out JsonElement maskChar)) spec.MaskChar = maskChar.GetString()!;
        if (s.TryGetProperty("preserveLength", out JsonElement preserve)) spec.PreserveLength = preserve.GetBoolean();
        return spec;
    }

    [Fact]
    public void The_fixture_is_the_familys_byte_for_byte()
    {
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(FixturePath))).ToLowerInvariant()
            .Should().Be(FixtureSha256);
    }

    [Theory]
    [MemberData(nameof(FamilyCases))]
    public void A_spec_masks_as_every_port_of_the_family_does(string value, string spec, string expected)
    {
        MaskSpecs.Apply(value, SpecOf(spec)).Should().Be(expected);
    }

    [Theory]
    [InlineData(MaskingStrategy.FullMask, "hunter2", "*******")]
    [InlineData(MaskingStrategy.Email, "john@example.com", "j***@example.com")]
    [InlineData(MaskingStrategy.Email, "ab@example.com", "a*@example.com")]
    [InlineData(MaskingStrategy.Email, "notanemail", "n*********")]
    [InlineData(MaskingStrategy.LastFour, "4111-1111-1111-1234", "****-****-****-1234")]
    [InlineData(MaskingStrategy.LastFour, "+14155551234", "+*******1234")]
    [InlineData(MaskingStrategy.LastFour, "20-30405060-7", "**-*****060-7")]
    [InlineData(MaskingStrategy.Redact, "hunter2", "[REDACTED]")]
    public void Each_strategy_is_the_familys_preset(MaskingStrategy strategy, string value, string expected)
    {
        // FullMask → {}, Email → { unmaskStart: 1, keepAfter: "@" },
        // LastFour → { scope: digits, unmaskEnd: 4 }, Redact → { redact: true }.
        new MaskingRule(new Regex("^k$"), strategy).Apply(value).Should().Be(expected);
    }

    [Theory]
    [InlineData(MaskingStrategy.Email, "ab@x.com", "a*@x.com")]
    [InlineData(MaskingStrategy.Email, "not-an-email", "n***********")]
    [InlineData(MaskingStrategy.Email, "a@x.com", "a@x.com")]
    [InlineData(MaskingStrategy.LastFour, "ABCD-1234-5678", "ABCD-****-5678")]
    [InlineData(MaskingStrategy.LastFour, "12", "12")]
    public void The_CHANGELOGs_migrating_table_is_what_comes_out(MaskingStrategy strategy, string value, string expected)
    {
        // Email shows a one-character local part, and LastFour letters, separators and a value
        // with four digits or fewer, as the family does (decided 2026-12-04); the CHANGELOG's
        // Migrating table says so, row by row.
        new MaskingRule(new Regex("^k$"), strategy).Apply(value).Should().Be(expected);
    }

    [Fact]
    public void A_spec_counts_characters_not_utf16_units()
    {
        // JS (Array.from), Rust (chars) and Python count code points. "😀" is two UTF-16 units in
        // .NET: counted as two, the last one would be half an emoji.
        MaskSpecs.Apply("ab😀", new MaskSpec { UnmaskEnd = 1 }).Should().Be("**😀");
        MaskSpecs.Apply("😀ab", new MaskSpec { UnmaskStart = 1 }).Should().Be("😀**");
    }

    [Fact]
    public void KeepAfter_is_found_ordinally_not_by_culture()
    {
        // string.IndexOf(string) compares by the current culture, where a soft hyphen (U+00AD) is
        // ignorable — found at 0 in "x­y". The family's indexOf is ordinal.
        MaskSpecs.Apply("ab­cd", new MaskSpec { KeepAfter = "­" }).Should().Be("**­cd");
        MaskSpecs.Apply("abcd", new MaskSpec { KeepAfter = "­" }).Should().Be("****");
    }

    [Fact]
    public void Only_ascii_digits_are_digits()
    {
        // Arabic-Indic digits are not 0-9: the family masks only ASCII digits.
        MaskSpecs.Apply("٣٤-1234", new MaskSpec { Scope = MaskScope.Digits }).Should().Be("٣٤-****");
    }

    [Fact]
    public void Digits_are_masked_only_before_KeepAfter_and_the_tail_is_kept_as_it_is()
    {
        MaskSpecs.Apply("ab12@34", new MaskSpec { Scope = MaskScope.Digits, KeepAfter = "@" })
            .Should().Be("ab**@34");
        MaskSpecs.Apply("ab12@34", new MaskSpec { Scope = MaskScope.Digits, KeepAfter = "@", MaskChar = "##" })
            .Should().Be("ab####@34");
    }

    [Fact]
    public void Custom_built_in_code_without_a_function_masks_every_character_as_SyntropyLog_does()
    {
        new MaskingRule(new Regex("^k$"), MaskingStrategy.Custom).Apply("hunter2").Should().Be("*******");
    }

    [Fact]
    public void A_negative_count_in_code_masks_as_zero()
    {
        // A negative count is read as zero, so it masks more, never less. (From configuration it
        // is rejected at start: MaskSpecAsWrittenTests.)
        MaskSpecs.Apply("secret", new MaskSpec { UnmaskStart = -3, UnmaskEnd = -1 }).Should().Be("******");
    }

    [Fact]
    public void A_spec_given_to_a_rule_is_copied_so_changing_it_later_changes_nothing()
    {
        MaskSpec spec = new() { Redact = true };
        MaskingRule rule = new(new Regex("^k$"), spec);

        spec.Redact = false;

        rule.Apply("hunter2").Should().Be("[REDACTED]");
    }

    private static MaskingEngine EngineFrom(string rulesJson)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                $$"""{ "sl4n": { "masking": { "enableDefaultRules": false, "rules": {{rulesJson}} } } }""")))
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        return services.BuildServiceProvider().GetRequiredService<MaskingEngine>();
    }

    private static object? Mask(MaskingEngine engine, string key, object? value) =>
        engine.Apply(new[] { KeyValuePair.Create(key, value) }).Single().Value;

    [Fact]
    public void A_rule_in_appsettings_describes_its_own_mask_with_a_spec()
    {
        MaskingEngine engine = EngineFrom(
            """[ { "pattern": "^cuit$", "spec": { "scope": "digits", "unmaskStart": 2, "unmaskEnd": 1 } } ]""");

        Mask(engine, "cuit", "20-12345678-9").Should().Be("20-********-9");
    }

    [Fact]
    public void A_spec_wins_over_the_strategy_written_next_to_it()
    {
        // As in SyntropyLog: an explicit spec wins over the strategy's preset (decided 2026-12-04).
        MaskingEngine engine = EngineFrom(
            """[ { "pattern": "^email$", "strategy": "Email", "spec": { "redact": true } } ]""");

        Mask(engine, "email", "john@example.com").Should().Be("[REDACTED]");
    }

    [Fact]
    public void A_misspelled_key_inside_a_spec_is_ignored_as_in_SyntropyLog()
    {
        // "unmaskEnds" is not a spec field: like SyntropyLog, it has no effect, and the spec that
        // is left masks every character (decided 2026-12-04).
        MaskingEngine engine = EngineFrom(
            """[ { "pattern": "^cuit$", "spec": { "unmaskEnds": 4 } } ]""");

        Mask(engine, "cuit", "20-12345678-9").Should().Be("*************");
    }

    [Fact]
    public void Custom_from_configuration_without_a_spec_still_runs_FullMask()
    {
        // A function cannot come from configuration; Custom with no spec over-masks, as SyntropyLog
        // does (decided 2026-12-04).
        MaskingEngine engine = EngineFrom("""[ { "pattern": "^note$", "strategy": "Custom" } ]""");

        Mask(engine, "note", "hunter2").Should().Be("*******");
    }

    [Fact]
    public void A_non_string_under_a_spec_rule_is_redacted_whole()
    {
        MaskingEngine engine = EngineFrom(
            """[ { "pattern": "^cuit$", "spec": { "scope": "digits", "unmaskEnd": 1 } } ]""");

        Mask(engine, "cuit", 20123456789L).Should().Be("[REDACTED]");
    }
}

/// <summary>
/// A <c>spec</c> from configuration is read as written, as a <c>strategy</c> is (PR #22): the
/// binder parses <c>scope</c> as <c>Enum.Parse</c> does, so <c>"1"</c> or <c>"All, Digits"</c>
/// became <c>Digits</c>; a negative count was read as zero and an empty <c>maskChar</c> dropped the
/// masked characters. None of them showed more, but none did what was written: they stop the host.
/// </summary>
public sealed class MaskSpecAsWrittenTests
{
    private static ServiceProvider Build(string specJson)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                $$"""{ "sl4n": { "masking": { "enableDefaultRules": false, "rules": [ { "pattern": "^cuit$", "strategy": "LastFour", "spec": {{specJson}} } ] } } }""")))
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        return services.BuildServiceProvider();
    }

    private static object? Mask(ServiceProvider provider, string value) =>
        provider.GetRequiredService<MaskingEngine>()
            .Apply(new[] { KeyValuePair.Create("cuit", (object?)value) }).Single().Value;

    [Theory]
    [InlineData("""{ "scope": "1" }""", "scope", "'1'")]
    [InlineData("""{ "scope": "All, Digits" }""", "scope", "'All, Digits'")]
    [InlineData("""{ "scope": " digits " }""", "scope", "' digits '")]
    [InlineData("""{ "scope": [ "digits" ] }""", "scope", "[digits]")]
    [InlineData("""{ "unmaskStart": -1 }""", "unmaskStart", "'-1'")]
    [InlineData("""{ "unmaskEnd": -4 }""", "unmaskEnd", "'-4'")]
    [InlineData("""{ "maskChar": "" }""", "maskChar", "''")]
    public void A_spec_field_that_cannot_run_as_written_stops_the_host(string spec, string field, string written)
    {
        using ServiceProvider provider = Build(spec);

        Action start = () => provider.GetRequiredService<MaskingEngine>();

        start.Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain($"sl4n:masking:rules:0:spec:{field}").And.Contain(written);
    }

    [Theory]
    [InlineData("""{ "scope": "digits", "unmaskEnd": 1 }""")]
    [InlineData("""{ "scope": "DIGITS", "unmaskEnd": 1 }""")]
    [InlineData("""{ "scope": "Digits", "unmaskEnd": 1, "maskChar": "#" }""")]
    public void A_scope_name_in_any_case_is_accepted(string spec)
    {
        using ServiceProvider provider = Build(spec);

        Mask(provider, "20-12345678-9").As<string>().Should().EndWith("-9").And.NotContain("12345678");
    }

    [Theory]
    [InlineData("""{ "redact": [ true ] }""", "redact")]                // bound as false: showed the length
    [InlineData("""{ "preserveLength": [ false ] }""", "preserveLength")] // kept true: showed the length
    [InlineData("""{ "unmaskEnd": { "x": 4 } }""", "unmaskEnd")]
    public void A_spec_field_written_as_an_array_or_an_object_stops_the_host(string spec, string field)
    {
        using ServiceProvider provider = Build(spec);

        Action start = () => provider.GetRequiredService<MaskingEngine>();

        start.Should().Throw<OptionsValidationException>().WithMessage($"*sl4n:masking:rules:0:spec:{field}*");
    }

    [Fact]
    public void A_spec_written_as_a_single_value_stops_the_host()
    {
        // "spec": "digits" bound as no spec at all: the rule ran LastFour. In JS any spec value is
        // a spec; a single value is not one sl4n can read, so it says so.
        using ServiceProvider provider = Build("\"digits\"");

        Action start = () => provider.GetRequiredService<MaskingEngine>();

        start.Should().Throw<OptionsValidationException>().WithMessage("*sl4n:masking:rules:0:spec*'digits'*");
    }

    [Fact]
    public void An_empty_spec_lands_on_its_own_rule_after_rules_added_in_code()
    {
        // The binder appends the configured rules to the ones already in the list, so the empty
        // spec must be placed counting those (found by the review).
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                """{ "sl4n": { "masking": { "enableDefaultRules": false, "rules": [ { "pattern": "^a$", "strategy": "LastFour", "spec": {} } ] } } }""")))
            .Build();
        ServiceCollection services = new();
        services.Configure<Sl4nConfig>(c => c.Masking.Rules.Add(new MaskingRuleConfig { Pattern = "^x$", Strategy = MaskingStrategy.LastFour }));
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        using ServiceProvider provider = services.BuildServiceProvider();
        MaskingEngine engine = provider.GetRequiredService<MaskingEngine>();

        engine.Apply(new[] { KeyValuePair.Create("a", (object?)"12345678") }).Single().Value.Should().Be("********");
        engine.Apply(new[] { KeyValuePair.Create("x", (object?)"12345678") }).Single().Value.Should().Be("****5678");
    }

    [Fact]
    public void An_empty_spec_lands_on_its_own_rule_when_the_rule_keys_are_not_contiguous()
    {
        // Environment variables can leave gaps (rules__0, rules__5): the binder adds the rules in
        // the order of the section's children, and so is the position counted.
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["sl4n:masking:enableDefaultRules"] = "false",
                ["sl4n:masking:rules:0:pattern"] = "^a$",
                ["sl4n:masking:rules:0:strategy"] = "LastFour",
                ["sl4n:masking:rules:5:pattern"] = "^b$",
                ["sl4n:masking:rules:5:strategy"] = "LastFour",
                ["sl4n:masking:rules:5:spec"] = null,          // how JSON writes "spec": {}
                ["sl4n:masking:rules:10:pattern"] = "^c$",
                ["sl4n:masking:rules:10:strategy"] = "LastFour",
            })
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        using ServiceProvider provider = services.BuildServiceProvider();
        MaskingEngine engine = provider.GetRequiredService<MaskingEngine>();

        object? MaskOf(string key) => engine.Apply(new[] { KeyValuePair.Create(key, (object?)"12345678") }).Single().Value;
        MaskOf("a").Should().Be("****5678");
        MaskOf("b").Should().Be("********");
        MaskOf("c").Should().Be("****5678");
    }

    [Fact]
    public void A_reloaded_configuration_reaches_IOptionsMonitor()
    {
        // AddSl4n(IConfiguration) binds in its own Configure step (to place an empty spec), so it
        // registers the change token Configure<T>(IConfiguration) used to: pinned here.
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["sl4n:masking:regexTimeoutMs"] = "100" })
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        using ServiceProvider provider = services.BuildServiceProvider();
        IOptionsMonitor<Sl4nConfig> monitor = provider.GetRequiredService<IOptionsMonitor<Sl4nConfig>>();
        monitor.CurrentValue.Masking.RegexTimeoutMs.Should().Be(100);

        configuration["sl4n:masking:regexTimeoutMs"] = "250";
        configuration.Reload();

        monitor.CurrentValue.Masking.RegexTimeoutMs.Should().Be(250);
    }

    [Fact]
    public void An_empty_spec_masks_every_character_as_in_SyntropyLog()
    {
        // In JS an empty spec is a spec: every character masked, the strategy beside it ignored.
        // An empty section does not bind, so without care LastFour would have run.
        using ServiceProvider provider = Build("{}");

        Mask(provider, "20-12345678-9").Should().Be("*************");
    }
}
