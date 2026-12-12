using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// Two context fields mapped to the same outbound name — <c>correlationId</c> and <c>requestId</c>
/// both to <c>X-Request-Id</c> — threw <c>ArgumentException</c> on every outgoing call; since R2's
/// fix the last field enumerated won, as in Node. Decided (2026-12-12, Gabriel): a map that sends
/// two fields to one name does not do what it says, so the host does not start. R6 of the
/// 2026-12-12 review.
/// </summary>
public sealed class OutboundHeaderCollisionTests
{
    private static Action Start(ServiceCollection services)
    {
        ServiceProvider provider = services.BuildServiceProvider();
        // What the host does when it starts: resolve the hosted services, which read the options.
        return () => provider.GetServices<IHostedService>().ToList();
    }

    [Theory]
    [InlineData("X-Request-Id", "X-Request-Id")]
    [InlineData("X-Request-Id", "x-request-id")]   // HTTP header names are case-insensitive
    public void Two_fields_mapped_to_one_outbound_name_stop_the_host_from_starting(string first, string second)
    {
        ServiceCollection services = new();
        services.AddSl4n(c => c.Context.Outbound["http"] = new()
        {
            ["correlationId"] = first,
            ["requestId"]     = second,
        });

        Start(services).Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain("http").And.Contain("correlationId").And.Contain("requestId");
    }

    [Fact]
    public void From_configuration_too()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(
                """{ "sl4n": { "context": { "outbound": { "kafka": { "correlationId": "cid", "traceId": "cid" } } } } }""")))
            .Build();
        ServiceCollection services = new();
        services.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));

        Start(services).Should().Throw<OptionsValidationException>().Which.Message.Should().Contain("kafka");
    }

    [Fact]
    public void Distinct_names_and_the_same_name_in_different_targets_are_fine()
    {
        ServiceCollection services = new();
        services.AddSl4n(c =>
        {
            c.Context.Outbound["http"]  = new() { ["correlationId"] = "X-Correlation-Id", ["traceId"] = "X-Trace-Id" };
            c.Context.Outbound["kafka"] = new() { ["correlationId"] = "X-Correlation-Id" };
        });

        Start(services).Should().NotThrow();
    }
}
