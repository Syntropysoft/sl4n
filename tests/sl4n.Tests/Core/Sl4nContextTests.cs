using System.Collections.Immutable;
using FluentAssertions;
using Xunit;

namespace Sl4n.Tests;

public sealed class Sl4nContextTests
{
    // ── Push / Dispose ────────────────────────────────────────────────────────

    [Fact]
    public void Push_StoresFields_InCurrent()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"), ("userId", "usr-42"));

        Sl4nContext.Current["correlationId"].Should().Be("req-001");
        Sl4nContext.Current["userId"].Should().Be("usr-42");
    }

    [Fact]
    public void Push_Dispose_RestoresPreviousState()
    {
        using (Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001")))
        {
            Sl4nContext.Current.ContainsKey("correlationId").Should().BeTrue();
        }

        Sl4nContext.Current.ContainsKey("correlationId").Should().BeFalse();
    }

    [Fact]
    public void Push_NestedScopes_RestoredInOrder()
    {
        using (Sl4nScope outer = Sl4nContext.Push(("correlationId", "outer")))
        {
            using (Sl4nScope inner = Sl4nContext.Push(("correlationId", "inner")))
            {
                Sl4nContext.Current["correlationId"].Should().Be("inner");
            }

            Sl4nContext.Current["correlationId"].Should().Be("outer");
        }

        Sl4nContext.Current.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task Push_ChildTask_InheritsParentContext()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"));

        string? valueInChild = await Task.Run(() =>
            Sl4nContext.Current.GetValueOrDefault("correlationId")?.ToString());

        valueInChild.Should().Be("req-001");
    }

    [Fact]
    public async Task Push_ChildTask_MutationDoesNotLeakToParent()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"));

        await Task.Run(() => Sl4nContext.Set("correlationId", "mutated-in-child"));

        Sl4nContext.Current["correlationId"].Should().Be("req-001");
    }

    [Fact]
    public void Push_WithDictionary_StoresAllFields()
    {
        IReadOnlyDictionary<string, string> fields = new Dictionary<string, string>
        {
            ["correlationId"] = "req-001",
            ["traceId"]       = "trace-xyz"
        };

        using Sl4nScope scope = Sl4nContext.Push(fields);

        Sl4nContext.Current["correlationId"].Should().Be("req-001");
        Sl4nContext.Current["traceId"].Should().Be("trace-xyz");
    }

    // ── Set ───────────────────────────────────────────────────────────────────

    [Fact]
    public void Set_AddsField_ToCurrentContext()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"));

        Sl4nContext.Set("userId", "usr-42");

        Sl4nContext.Current["userId"].Should().Be("usr-42");
        Sl4nContext.Current["correlationId"].Should().Be("req-001");
    }

    [Fact]
    public void Set_UpdatesExistingField()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "old"));

        Sl4nContext.Set("correlationId", "new");

        Sl4nContext.Current["correlationId"].Should().Be("new");
    }

    // ── ExtractInbound ────────────────────────────────────────────────────────

    private static readonly ContextConfig _config = new()
    {
        Source = "frontend",
        Inbound = new()
        {
            ["frontend"] = new() { ["correlationId"] = "X-Correlation-ID", ["traceId"] = "X-Trace-ID" },
            ["partner"]  = new() { ["correlationId"] = "x-request-id" }
        }
    };

    // stockflow, 2026-12-04 (against 1.1.0): 8,000 characters sent in X-Correlation-Id came out as
    // 8,007 on EVERY line of the request — one header let a caller inflate another service's logs.
    [Theory]
    [InlineData(36,   true)]    // a UUID
    [InlineData(128,  true)]    // the default cap, exactly
    [InlineData(129,  false)]
    [InlineData(8000, false)]
    public void ExtractInbound_DropsValuesOverMaxLength(int length, bool kept)
    {
        IReadOnlyDictionary<string, string> headers = new Dictionary<string, string>
        {
            ["x-correlation-id"] = new string('a', length),
            ["x-trace-id"]       = "trace-xyz",
        };

        IReadOnlyDictionary<string, string> fields = Sl4nContext.ExtractInbound(headers, "frontend", _config);

        fields.ContainsKey("correlationId").Should().Be(kept);
        fields["traceId"].Should().Be("trace-xyz", "only the overlong field is dropped");
    }

    [Fact]
    public void ExtractInbound_MaxInboundLength_IsConfigurable()
    {
        ContextConfig config = new()
        {
            Inbound = { ["frontend"] = new() { ["correlationId"] = "X-Correlation-ID" } },
            MaxInboundLength = 8,
        };

        Sl4nContext.ExtractInbound(new Dictionary<string, string> { ["x-correlation-id"] = "123456789" }, "frontend", config)
            .Should().BeEmpty();
    }

    [Fact]
    public void ExtractInbound_NonPositiveMaxInboundLength_DisablesTheCap()
    {
        ContextConfig config = new()
        {
            Inbound = { ["frontend"] = new() { ["correlationId"] = "X-Correlation-ID" } },
            MaxInboundLength = 0,
        };

        Sl4nContext.ExtractInbound(new Dictionary<string, string> { ["x-correlation-id"] = new string('a', 8000) }, "frontend", config)
            ["correlationId"].Should().HaveLength(8000);
    }

    [Fact]
    public void ExtractInbound_MapsWireNamesToInternalFields()
    {
        IReadOnlyDictionary<string, string> headers = new Dictionary<string, string>
        {
            ["x-correlation-id"] = "req-001",
            ["x-trace-id"]       = "trace-xyz"
        };

        Sl4nContext.ExtractInbound(headers, "frontend", _config)
            .Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["correlationId"] = "req-001",
                ["traceId"]       = "trace-xyz"
            });
    }

    [Fact]
    public void ExtractInbound_WireNamesMatchedCaseInsensitive_AgainstLowercasedHeaders()
    {
        // The middleware normalizes headers to lowercase before calling ExtractInbound.
        // Config declares "X-Correlation-ID" — the function lowercases it to "x-correlation-id"
        // and looks it up in the pre-normalized headers dictionary.
        IReadOnlyDictionary<string, string> headers = new Dictionary<string, string>
        {
            ["x-correlation-id"] = "req-001"   // already lowercased, as the middleware does
        };

        Sl4nContext.ExtractInbound(headers, "frontend", _config)
            .Should().ContainKey("correlationId").WhoseValue.Should().Be("req-001");
    }

    [Fact]
    public void ExtractInbound_MissingHeader_OmitsField()
    {
        IReadOnlyDictionary<string, string> headers = new Dictionary<string, string>
        {
            ["x-correlation-id"] = "req-001"
            // x-trace-id missing
        };

        IReadOnlyDictionary<string, string> result =
            Sl4nContext.ExtractInbound(headers, "frontend", _config);

        result.Should().ContainKey("correlationId");
        result.Should().NotContainKey("traceId");
    }

    [Fact]
    public void ExtractInbound_UnknownSource_ReturnsEmpty()
    {
        IReadOnlyDictionary<string, string> headers = new Dictionary<string, string>
        {
            ["x-correlation-id"] = "req-001"
        };

        Sl4nContext.ExtractInbound(headers, "unknown-source", _config)
            .Should().BeEmpty();
    }

    [Fact]
    public void ExtractInbound_EmptyHeaders_ReturnsEmpty()
    {
        Sl4nContext.ExtractInbound(ImmutableDictionary<string, string>.Empty, "frontend", _config)
            .Should().BeEmpty();
    }

    // ── GetPropagationHeaders ─────────────────────────────────────────────────

    private static readonly ContextConfig _outboundConfig = new()
    {
        Outbound = new()
        {
            ["http"]  = new() { ["correlationId"] = "X-Correlation-ID", ["traceId"] = "X-Trace-ID" },
            ["kafka"] = new() { ["correlationId"] = "correlationId" }
        }
    };

    [Fact]
    public void GetPropagationHeaders_EmptyContext_ReturnsEmpty()
    {
        Sl4nContext.GetPropagationHeaders("http", _outboundConfig)
            .Should().BeEmpty();
    }

    [Fact]
    public void GetPropagationHeaders_UnknownTarget_ReturnsEmpty()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"));

        Sl4nContext.GetPropagationHeaders("unknown-target", _outboundConfig)
            .Should().BeEmpty();
    }

    [Fact]
    public void GetPropagationHeaders_MapsInternalFieldsToWireNames()
    {
        using Sl4nScope scope = Sl4nContext.Push(
            ("correlationId", "req-001"),
            ("traceId",       "trace-xyz"));

        Sl4nContext.GetPropagationHeaders("http", _outboundConfig)
            .Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["X-Correlation-ID"] = "req-001",
                ["X-Trace-ID"]       = "trace-xyz"
            });
    }

    [Fact]
    public void GetPropagationHeaders_FieldsMissingFromContext_OmittedFromHeaders()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"));
        // traceId not in context

        IReadOnlyDictionary<string, string> result =
            Sl4nContext.GetPropagationHeaders("http", _outboundConfig);

        result.Should().ContainKey("X-Correlation-ID");
        result.Should().NotContainKey("X-Trace-ID");
    }

    [Fact]
    public void GetPropagationHeaders_DifferentTargets_UseDifferentWireNames()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"));

        IReadOnlyDictionary<string, string> httpHeaders =
            Sl4nContext.GetPropagationHeaders("http", _outboundConfig);
        IReadOnlyDictionary<string, string> kafkaHeaders =
            Sl4nContext.GetPropagationHeaders("kafka", _outboundConfig);

        httpHeaders.Should().ContainKey("X-Correlation-ID").WhoseValue.Should().Be("req-001");
        kafkaHeaders.Should().ContainKey("correlationId").WhoseValue.Should().Be("req-001");
    }

    // R2 (code review 2026-12-12): Push and Set take object?, so a null value is the API's own
    // shape — `Push(("tenantId", user?.TenantId))` on an anonymous request. It threw
    // NullReferenceException out of every outbound call. A field with no value is not propagated,
    // as in Node (`value !== undefined && value !== null`, ContextManager.getPropagationHeaders).
    [Fact]
    public void GetPropagationHeaders_NullValue_IsOmitted_NotThrown()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", "req-001"), ("traceId", null));

        Sl4nContext.GetPropagationHeaders("http", _outboundConfig)
            .Should().BeEquivalentTo(new Dictionary<string, string> { ["X-Correlation-ID"] = "req-001" });
    }

    private sealed class NullText { public override string? ToString() => null; }

    [Fact]
    public void GetPropagationHeaders_ValueWhoseTextIsNull_IsOmitted_NotThrown()
    {
        using Sl4nScope scope = Sl4nContext.Push(("correlationId", new NullText()));

        Sl4nContext.GetPropagationHeaders("http", _outboundConfig).Should().BeEmpty();
    }
}
