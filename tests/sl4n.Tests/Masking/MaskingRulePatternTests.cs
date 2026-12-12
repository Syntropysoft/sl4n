using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// A masking rule with no usable <c>pattern</c> was skipped, and the host started: a typo in the key
/// (<c>"patterns"</c>), an array, an empty string or no pattern at all left <c>cvv=123</c> in clear,
/// with no word. The Node reference requires a string or RegExp pattern at init
/// (<c>config.validator.ts</c>, <c>validateMaskingRule</c>). R3 of the 2026-12-12 review; same
/// decision as the strategy and the spec (2026-12-04): the declaration is what runs, or the host
/// does not start.
/// </summary>
public sealed class MaskingRulePatternTests
{
    private static IConfiguration Json(string rule) => new ConfigurationBuilder()
        .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
            $$"""{ "sl4n": { "masking": { "enableDefaultRules": false, "rules": [ {{rule}} ] } } }""")))
        .Build();

    [Theory]
    [InlineData("""{ "patterns": "^cvv$", "strategy": "Redact" }""")]   // typo in the key
    [InlineData("""{ "pattern": ["^cvv$"], "strategy": "Redact" }""")]  // an array binds as no pattern
    [InlineData("""{ "pattern": { "re": "^cvv$" }, "strategy": "Redact" }""")]
    [InlineData("""{ "strategy": "Redact" }""")]                        // no pattern at all
    [InlineData("""{ "pattern": "", "strategy": "Redact" }""")]
    [InlineData("""{ "pattern": "   ", "strategy": "Redact" }""")]
    public void A_rule_with_no_usable_pattern_stops_the_host_from_starting(string rule)
    {
        ServiceCollection services = new();
        services.AddSl4n(Json(rule).GetSection(Sl4nConfig.SectionName));
        using ServiceProvider provider = services.BuildServiceProvider();

        // What the host does when it starts: resolve the hosted services (the transport worker,
        // which owns the masking engine).
        Action start = () => provider.GetServices<IHostedService>().ToList();

        start.Should().Throw<Sl4nConfigurationException>()
            .Which.Message.Should().Contain("Masking rule 0").And.Contain("pattern");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public void A_rule_built_in_code_with_no_pattern_is_rejected(string? pattern)
    {
        MaskingConfig config = new()
        {
            EnableDefaultRules = false,
            Rules = { new MaskingRuleConfig { Pattern = pattern!, Strategy = MaskingStrategy.Redact } },
        };

        Action create = () => MaskingEngine.Create(config);

        create.Should().Throw<Sl4nConfigurationException>().Which.Message.Should().Contain("Masking rule 0");
    }

    [Fact]
    public void A_rule_with_a_pattern_still_masks()
    {
        MaskingEngine engine = MaskingEngine.Create(new MaskingConfig
        {
            EnableDefaultRules = false,
            Rules = { new MaskingRuleConfig { Pattern = "^cvv$", Strategy = MaskingStrategy.Redact } },
        });

        engine.Apply(new[] { KeyValuePair.Create("cvv", (object?)"123") }).Single().Value
            .Should().NotBe("123");
    }
}
