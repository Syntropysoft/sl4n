using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// A <see cref="MaskingStrategy"/> outside the enum used to fall through <c>MaskingRule.Apply</c>'s
/// default arm and return the value as it came — in clear. Both configuration binders produce one:
/// <c>"strategy": "99"</c> binds as <c>(MaskingStrategy)99</c> and <c>"Redact, LastFour"</c> as
/// <c>(MaskingStrategy)6</c>. Since 1.3.0 custom rules run before the defaults, so such a rule for
/// <c>password</c> also beat the default <c>[REDACTED]</c>. Decided (2026-12-04): it fails at startup.
/// </summary>
public sealed class MaskingStrategyOutsideEnumTests
{
    private static object? Mask(MaskingEngine engine, string key, object? value) =>
        engine.Apply(new[] { KeyValuePair.Create(key, value) }).Single().Value;

    [Fact]
    public void A_config_rule_with_a_strategy_outside_the_enum_fails_at_startup_instead_of_leaving_the_value_in_clear()
    {
        MaskingConfig config = new()
        {
            Rules = { new MaskingRuleConfig { Pattern = "^password$", Strategy = (MaskingStrategy)99 } },
        };

        Action create = () => MaskingEngine.Create(config);

        create.Should().Throw<Sl4nConfigurationException>()
            .Which.Message.Should().Contain("^password$").And.Contain("99").And.Contain("Redact");
    }

    [Theory]
    [InlineData("99")]
    [InlineData("Redact, LastFour")]
    public void A_strategy_outside_the_enum_in_appsettings_stops_the_host_from_starting(string strategy)
    {
        string json = $$"""{ "sl4n": { "masking": { "rules": [ { "pattern": "^password$", "strategy": "{{strategy}}" } ] } } }""";
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json)))
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        using ServiceProvider provider = services.BuildServiceProvider();

        // What the host does when it starts: resolve the hosted services (the transport worker,
        // which owns the masking engine).
        Action start = () => provider.GetServices<IHostedService>().ToList();

        start.Should().Throw<Sl4nConfigurationException>();
    }

    [Fact]
    public void A_rule_built_in_code_with_a_strategy_outside_the_enum_is_rejected()
    {
        Action build = () => new MaskingRule(new Regex("^password$"), (MaskingStrategy)99);

        build.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("strategy");
    }

    [Fact]
    public void Every_defined_strategy_changes_the_value_so_none_can_fall_through_in_clear()
    {
        // Guards the next member someone adds to the enum: if it is left out of IsKnown the
        // constructor rejects it here, and if Apply has no arm for it the default redacts. Either
        // way its value cannot come out as it went in.
        foreach (MaskingStrategy strategy in Enum.GetValues<MaskingStrategy>())
        {
            MaskingRule rule = new(new Regex("^secret$"), strategy, value => "custom-masked");
            MaskingEngine engine = new(new[] { rule });

            // Digits and an "@": every preset has something to mask in it. (LastFour leaves a value
            // with four digits or fewer as it is — the family's preset, MaskSpecTests.)
            Mask(engine, "secret", "hunter12345@example.com").Should()
                .NotBe("hunter12345@example.com", $"strategy {strategy} must not emit the value as it came");
        }
    }

    [Fact]
    public void The_names_the_error_offers_are_exactly_the_members_of_the_enum()
    {
        MaskingRule.KnownNames.Split(", ").Should().Equal(Enum.GetNames<MaskingStrategy>());
    }
}
