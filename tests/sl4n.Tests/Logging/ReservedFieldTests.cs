using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sl4n.Testing;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// R11 (code review 2026-12-12). Decided by Gabriel: the framework's own fields win, a user field
/// under one of their names is dropped, and the user is told — at compile time by the SL4N001
/// analyzer, and here, at run time, for what the analyzer cannot see: counted every time, reported
/// through OnLogFailure once per name. A template scope no longer leaks MEL's {OriginalFormat}.
/// </summary>
public sealed class ReservedFieldTests : IAsyncLifetime
{
    private readonly SpyTransport _spy = new();
    private readonly List<(Exception Error, string Source)> _failures = new();
    private IHost _host = null!;

    public async Task InitializeAsync()
    {
        _host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSl4n(cfg => cfg.OnLogFailure = (ex, source) => { lock (_failures) _failures.Add((ex, source)); });
                services.UseSpyTransport(_spy);
            })
            .Build();
        await _host.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }

    private ILogger Logger => _host.Services.GetRequiredService<ILogger<ReservedFieldTests>>();
    private Sl4nStats Stats => _host.Services.GetRequiredService<Sl4nStats>();

    private async Task<IReadOnlyDictionary<string, object?>> OnlyEntryAsync()
    {
        await _host.StopAsync();
        return _spy.Entries.Single(e => e.GetValueOrDefault("category") as string == typeof(ReservedFieldTests).FullName);
    }

    [Fact]
    public async Task A_placeholder_named_like_a_framework_field_loses_to_it_and_is_reported()
    {
        Logger.LogInformation("charged {level}", "gold");

        IReadOnlyDictionary<string, object?> entry = await OnlyEntryAsync();
        entry["level"].Should().Be("information");
        Stats.Snapshot().ReservedFieldDrops.Should().Be(1);
        _failures.Should().ContainSingle().Which.Error.Should().BeOfType<Sl4nReservedFieldException>()
            .Which.FieldName.Should().Be("level");
        _failures.Single().Error.Message.Should().Contain("reserved");
    }

    [Theory]
    [InlineData("timestamp")]
    [InlineData("category")]
    [InlineData("message")]
    [InlineData("exception")]
    [InlineData("retention")]
    [InlineData("retentionClass")]
    [InlineData("retentionDays")]
    [InlineData("retentionUntil")]
    public async Task Every_name_the_framework_writes_is_reserved(string name)
    {
        Logger.LogInformation("value {" + name + "}", "user-value");

        IReadOnlyDictionary<string, object?> entry = await OnlyEntryAsync();
        entry.GetValueOrDefault(name).Should().NotBe("user-value");
        Stats.Snapshot().ReservedFieldDrops.Should().Be(1);
    }

    [Fact]
    public async Task The_same_collision_is_counted_every_time_but_reported_once()
    {
        Logger.LogInformation("charged {level}", "gold");
        Logger.LogInformation("charged {level}", "silver");

        await _host.StopAsync();
        Stats.Snapshot().ReservedFieldDrops.Should().Be(2);
        _failures.Should().ContainSingle();
    }

    [Fact]
    public async Task A_scope_key_named_like_a_framework_field_loses_to_it_and_is_reported()
    {
        using (Logger.BeginScope(new Dictionary<string, object?> { ["message"] = "from the scope", ["OrderId"] = 7 }))
            Logger.LogInformation("the real message");

        IReadOnlyDictionary<string, object?> entry = await OnlyEntryAsync();
        entry["message"].Should().Be("the real message");
        entry["OrderId"].Should().Be(7);
        Stats.Snapshot().ReservedFieldDrops.Should().Be(1);
        _failures.Should().ContainSingle().Which.Error.As<Sl4nReservedFieldException>().FieldName.Should().Be("message");
    }

    [Fact]
    public async Task A_template_scope_does_not_leak_OriginalFormat()
    {
        using (Logger.BeginScope("Order {OrderId}", 42))
            Logger.LogInformation("shipped");

        IReadOnlyDictionary<string, object?> entry = await OnlyEntryAsync();
        entry.Should().NotContainKey("{OriginalFormat}");
        entry["OrderId"].Should().Be(42);
        _failures.Should().BeEmpty();
    }

    [Fact]
    public async Task A_reserved_placeholder_next_to_a_masked_one_still_renders_a_masked_message()
    {
        Logger.LogInformation("charged {level} to {Email}", "gold", "john@example.com");

        IReadOnlyDictionary<string, object?> entry = await OnlyEntryAsync();
        entry["level"].Should().Be("information");
        (entry["message"] as string).Should().NotContain("john@example.com").And.StartWith("charged ");
        Stats.Snapshot().ReservedFieldDrops.Should().Be(1);
    }

    [Fact]
    public async Task Names_are_compared_exactly_so_Level_is_the_users()
    {
        Logger.LogInformation("tier {Level}", "gold");

        IReadOnlyDictionary<string, object?> entry = await OnlyEntryAsync();
        entry["Level"].Should().Be("gold");
        entry["level"].Should().Be("information");
        Stats.Snapshot().ReservedFieldDrops.Should().Be(0);
        _failures.Should().BeEmpty();
    }

    [Fact]
    public void The_runtime_and_the_analyzer_reserve_the_same_names()
    {
        Sl4nReservedFields.Names.Should().BeEquivalentTo(Sl4n.Analyzers.ReservedFieldAnalyzer.ReservedNames);
    }
}
