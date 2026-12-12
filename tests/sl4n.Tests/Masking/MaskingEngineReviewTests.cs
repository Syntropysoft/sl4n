using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Sl4n.Tests;

/// <summary>R12 and R15 of the 2026-12-12 review.</summary>
public sealed class MaskingEngineReviewTests
{
    private sealed class CapturingTransport : ITransport
    {
        public List<Dictionary<string, object?>> Entries { get; } = new();
        public void Log(IReadOnlyDictionary<string, object?> entry) => Entries.Add(new(entry));
    }

    // R12: the worker asked MaskOne and then HasRuleFor about the same key, and a regex timeout is
    // (rightly) never cached — so one field timed out twice: OnMaskingError fired twice,
    // MaskingFailures counted 2, and the worker spent twice the timeout on it.
    [Fact]
    public async Task A_regex_timeout_is_evaluated_and_reported_once_per_field()
    {
        int errors = 0;
        MaskingEngine engine = MaskingEngine.Create(new MaskingConfig
        {
            EnableDefaultRules = false,
            RegexTimeoutMs     = 50,
            Rules = { new MaskingRuleConfig { Pattern = "^(a+)+$", Strategy = MaskingStrategy.Redact } },
        }, (_, _) => Interlocked.Increment(ref errors));

        Channel<RawLogEvent> channel = Channel.CreateUnbounded<RawLogEvent>();
        CapturingTransport transport = new();
        Sl4nTransportWorker worker = new(channel.Reader, [transport], engine);

        string explosive = new string('a', 40) + "b";
        KeyValuePair<string, object?>[] state = [KeyValuePair.Create<string, object?>(explosive, "v")];
        channel.Writer.TryWrite(new RawLogEvent(LogLevel.Information, "test", "m", state, null, null));
        channel.Writer.Complete();

        await worker.StartAsync(CancellationToken.None);
        await channel.Reader.Completion;
        await worker.StopAsync(CancellationToken.None);

        errors.Should().Be(1);
        transport.Entries.Single()[explosive].Should().Be("[REDACTED]", "a rule that could not be evaluated redacts");
    }

    // R15: the public constructor kept the caller's list, so a rule added to it later applied to a
    // key only if that key's decision was not cached yet. The rule set is immutable after
    // construction, as the decision cache assumes.
    [Fact]
    public void A_rule_added_to_the_callers_list_after_construction_never_applies()
    {
        List<MaskingRule> rules = new();
        MaskingEngine engine = new(rules);

        rules.Add(new MaskingRule(new Regex("^cvv$"), MaskingStrategy.Redact));

        engine.Apply(new[] { KeyValuePair.Create("cvv", (object?)"123") }).Single().Value.Should().Be("123");
    }
}
