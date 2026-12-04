using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Sl4n.Tests;

/// <summary>
/// <c>AddSl4n(IConfiguration)</c> binds every bindable member of <see cref="Sl4nConfig"/> — nested
/// classes, a list of objects with an enum, string-keyed dictionaries of dictionaries, of arrays and
/// of objects, and a set. Written against the reflection binder first, so it is the reference the
/// source-generated binder has to match. The delegates (<c>OnLogFailure</c>,
/// <c>OnMaskingError</c>) cannot come from configuration and are left out.
/// </summary>
public sealed class AddSl4nConfigurationBindingTests
{
    private const string FullConfig = """
    {
      "sl4n": {
        "masking": {
          "enableDefaultRules": false,
          "regexTimeoutMs": 250,
          "rules": [
            { "pattern": "^cuit$", "strategy": "LastFour" },
            { "pattern": "secret", "strategy": "Redact" }
          ]
        },
        "context": {
          "source": "frontend",
          "maxInboundLength": 64,
          "responseTarget": "http",
          "autoGenerate": [ "correlationId", "requestId" ],
          "inbound":  { "frontend": { "correlationId": "X-Correlation-ID", "traceId": "X-Trace-ID" } },
          "outbound": { "http": { "correlationId": "X-Correlation-ID" }, "kafka": { "traceId": "trace-id" } }
        },
        "loggingMatrix": {
          "default":     [ "correlationId" ],
          "information": [ "correlationId", "userId" ],
          "error":       [ "*" ]
        },
        "retentionPolicies": {
          "sox":   { "years": 7, "class": "financial" },
          "audit": { "days": 30, "months": 6 }
        }
      }
    }
    """;

    private static Sl4nConfig Bind(string json)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json)))
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<Sl4nConfig>>().Value;
    }

    [Fact]
    public void Masking_section_binds_its_scalars_and_its_rules_with_their_enum()
    {
        MaskingConfig masking = Bind(FullConfig).Masking;

        masking.EnableDefaultRules.Should().BeFalse();
        masking.RegexTimeoutMs.Should().Be(250);
        masking.Rules.Should().HaveCount(2);
        masking.Rules[0].Pattern.Should().Be("^cuit$");
        masking.Rules[0].Strategy.Should().Be(MaskingStrategy.LastFour);
        masking.Rules[1].Pattern.Should().Be("secret");
        masking.Rules[1].Strategy.Should().Be(MaskingStrategy.Redact);
    }

    [Fact]
    public void Context_section_binds_nested_dictionaries_and_the_autogenerate_set()
    {
        ContextConfig context = Bind(FullConfig).Context;

        context.Source.Should().Be("frontend");
        context.MaxInboundLength.Should().Be(64);
        context.ResponseTarget.Should().Be("http");
        context.AutoGenerate.Should().BeEquivalentTo(new[] { "correlationId", "requestId" });
        context.Inbound.Should().ContainKey("frontend");
        context.Inbound["frontend"].Should().Equal(new Dictionary<string, string>
        {
            ["correlationId"] = "X-Correlation-ID",
            ["traceId"]       = "X-Trace-ID",
        });
        context.Outbound.Keys.Should().BeEquivalentTo(new[] { "http", "kafka" });
        context.Outbound["http"]["correlationId"].Should().Be("X-Correlation-ID");
        context.Outbound["kafka"]["traceId"].Should().Be("trace-id");
    }

    [Fact]
    public void Logging_matrix_binds_a_dictionary_of_string_arrays()
    {
        Dictionary<string, string[]> matrix = Bind(FullConfig).LoggingMatrix;

        matrix.Keys.Should().BeEquivalentTo(new[] { "default", "information", "error" });
        matrix["default"].Should().Equal("correlationId");
        matrix["information"].Should().Equal("correlationId", "userId");
        matrix["error"].Should().Equal("*");
    }

    [Fact]
    public void Retention_policies_bind_a_dictionary_of_objects()
    {
        Dictionary<string, RetentionPolicy> policies = Bind(FullConfig).RetentionPolicies;

        policies.Keys.Should().BeEquivalentTo(new[] { "sox", "audit" });
        policies["sox"].Years.Should().Be(7);
        policies["sox"].Class.Should().Be("financial");
        policies["audit"].Days.Should().Be(30);
        policies["audit"].Months.Should().Be(6);
    }

    [Fact]
    public void An_empty_section_keeps_every_default()
    {
        Sl4nConfig config = Bind("""{ "sl4n": { } }""");
        Sl4nConfig defaults = new();

        config.Masking.EnableDefaultRules.Should().Be(defaults.Masking.EnableDefaultRules);
        config.Masking.RegexTimeoutMs.Should().Be(defaults.Masking.RegexTimeoutMs);
        config.Masking.Rules.Should().BeEmpty();
        config.Context.MaxInboundLength.Should().Be(defaults.Context.MaxInboundLength);
        config.Context.Source.Should().BeEmpty();
        config.Context.AutoGenerate.Should().BeEmpty();
        config.Context.Inbound.Should().BeEmpty();
        config.LoggingMatrix.Should().BeEmpty();
        config.RetentionPolicies.Should().BeEmpty();
    }

    [Fact]
    public void A_value_that_does_not_convert_fails_when_the_options_are_read_not_silently()
    {
        Action read = () => Bind("""{ "sl4n": { "context": { "maxInboundLength": "lots" } } }""");

        read.Should().Throw<InvalidOperationException>()
            .WithMessage("*maxInboundLength*");
    }

    [Fact]
    public void An_unknown_strategy_name_drops_that_rule_silently_as_the_reflection_binder_did()
    {
        // Not a promise, a pin: both binders skip a list element they cannot convert, with no error,
        // so a typo in a custom rule's strategy leaves its field to the default rules. Whether sl4n
        // should validate this is open in PARITY-ROADMAP.md («A custom masking rule with an unknown
        // strategy is dropped silently»). Case and the numeric value both convert.
        Sl4nConfig config = Bind("""
        { "sl4n": { "masking": { "rules": [
            { "pattern": "x", "strategy": "Shred" },
            { "pattern": "y", "strategy": "redact" },
            { "pattern": "z", "strategy": "2" }
        ] } } }
        """);

        config.Masking.Rules.Select(r => (r.Pattern, r.Strategy)).Should().Equal(
            ("y", MaskingStrategy.Redact),
            ("z", MaskingStrategy.LastFour));
    }

    [Fact]
    public void A_repeated_autogenerate_entry_collapses_into_the_set()
    {
        Bind("""{ "sl4n": { "context": { "autoGenerate": [ "a", "a", "b" ] } } }""")
            .Context.AutoGenerate.Should().BeEquivalentTo(new[] { "a", "b" });
    }

    [Fact]
    public void The_readme_appsettings_binds_and_the_pipeline_masks_with_it()
    {
        // README.md, quick start: the appsettings.json shape a consumer copies.
        const string readme = """
        {
          "sl4n": {
            "masking": { "enableDefaultRules": true },
            "loggingMatrix": {
              "default":     ["correlationId"],
              "information": ["correlationId", "userId", "operation"],
              "error":       ["*"]
            },
            "context": {
              "source": "frontend",
              "autoGenerate": ["correlationId"],
              "inbound":  { "frontend": { "correlationId": "X-Correlation-ID", "traceId": "X-Trace-ID" } },
              "outbound": { "http":     { "correlationId": "X-Correlation-ID", "traceId": "X-Trace-ID" } }
            }
          }
        }
        """;
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(readme)))
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
        using ServiceProvider provider = services.BuildServiceProvider();

        Sl4nConfig config = provider.GetRequiredService<IOptions<Sl4nConfig>>().Value;
        config.Context.AutoGenerate.Should().Equal("correlationId");
        config.LoggingMatrix["information"].Should().Equal("correlationId", "userId", "operation");

        MaskingEngine engine = provider.GetRequiredService<MaskingEngine>();
        engine.MaskOne("password", "hunter2").Should().Be("[REDACTED]");
    }
}
