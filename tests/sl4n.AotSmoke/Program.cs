// NativeAOT smoke: the full consumer pipeline — DI (including KEYED DI), ILogger, channel
// worker, masking, message re-rendering, JSON console transport — compiled ahead-of-time and
// EXECUTED. Logs real PII through the README quick-start idiom and asserts both sides of the
// masking exemption: the console sees redactions, the keyed audit sink sees the truth.
// Exit 0 = the contract holds; anything else fails the aot-smoke CI job.
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sl4n;

StringWriter captured = new();
TextWriter real = Console.Out;
Console.SetOut(captured);

AuditLedger ledger = new();

ServiceCollection services = new();
services.AddSl4n(cfg => cfg.Masking.EnableDefaultRules = true);
// Keyed DI is the mechanism; sl4n only supplies the key. This line is the reason the smoke
// exists in this shape — keyed resolution has to work with no JIT and no reflection.
services.AddKeyedSingleton<ITransport>(Sl4nTransportKeys.Unmasked, ledger);
ServiceProvider provider = services.BuildServiceProvider();

IHostedService worker = provider.GetServices<IHostedService>().Single();
await worker.StartAsync(CancellationToken.None);

ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("AotSmoke");
logger.LogInformation(
    "Card charged {Amount} for {Email} pw {Password} SMOKE-MARKER",
    299.9, "john@example.com", "hunter2");

await Task.Delay(1000);                              // the worker drains the channel async
await worker.StopAsync(CancellationToken.None);
await provider.DisposeAsync();
Console.SetOut(real);

string output = captured.ToString();

int Fail(string why)
{
    Console.Error.WriteLine($"AOT SMOKE FAILED: {why}\n--- captured output ---\n{output}");
    return 1;
}

if (!output.Contains("SMOKE-MARKER"))     return Fail("log line was never emitted");
if (output.Contains("john@example.com"))  return Fail("cleartext email leaked (message or field)");
if (output.Contains("hunter2"))           return Fail("cleartext password leaked (message or field)");
if (!output.Contains("j***@example.com")) return Fail("masked email not found");
if (!output.Contains("[REDACTED]"))       return Fail("password not redacted to [REDACTED] (since 1.3.0)");

// The other half: the exempt sink must have received what the console was not allowed to see.
// A masked audit trail proves nothing, so "no PII anywhere" is NOT the contract here.
if (ledger.Entries.Count != 1)
    return Fail($"keyed audit sink got {ledger.Entries.Count} entries, expected 1 — keyed DI did not resolve");
IReadOnlyDictionary<string, object?> audit = ledger.Entries[0];
if (audit.GetValueOrDefault("Email") as string != "john@example.com")
    return Fail($"audit sink did not get the raw email, got: {audit.GetValueOrDefault("Email")}");
if (audit.GetValueOrDefault("Password") as string != "hunter2")
    return Fail($"audit sink did not get the raw password, got: {audit.GetValueOrDefault("Password")}");
if (audit.GetValueOrDefault("message") as string is not string m || !m.Contains("john@example.com"))
    return Fail($"audit sink got a re-rendered message instead of MEL's own: {audit.GetValueOrDefault("message")}");

// AddSl4n(IConfiguration) under AOT: the binding is source-generated, so it has to fill every kind of
// member of Sl4nConfig with no reflection — nested dictionaries, the set, the list of rules with its
// enum and its nested spec, the arrays of the matrix, the policies — and the bound rules have to mask.
IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["sl4n:masking:enableDefaultRules"]                 = "true",
    ["sl4n:masking:regexTimeoutMs"]                     = "250",
    ["sl4n:masking:rules:0:pattern"]                    = "^cuit$",
    ["sl4n:masking:rules:0:strategy"]                   = "LastFour",
    ["sl4n:masking:rules:1:pattern"]                    = "^account$",
    ["sl4n:masking:rules:1:spec:scope"]                 = "digits",
    ["sl4n:masking:rules:1:spec:unmaskStart"]           = "2",
    ["sl4n:masking:rules:1:spec:unmaskEnd"]             = "1",
    ["sl4n:masking:rules:1:spec:maskChar"]              = "#",
    ["sl4n:context:source"]                             = "frontend",
    ["sl4n:context:maxInboundLength"]                   = "64",
    ["sl4n:context:autoGenerate:0"]                     = "correlationId",
    ["sl4n:context:inbound:frontend:correlationId"]     = "X-Correlation-ID",
    ["sl4n:context:outbound:http:correlationId"]        = "X-Correlation-ID",
    ["sl4n:loggingMatrix:default:0"]                    = "correlationId",
    ["sl4n:loggingMatrix:error:0"]                      = "*",
    ["sl4n:retentionPolicies:sox:years"]                = "7",
    ["sl4n:retentionPolicies:sox:class"]                = "financial",
}).Build();
StringWriter boundCaptured = new();
Console.SetOut(boundCaptured);
ServiceCollection boundServices = new();
boundServices.AddSl4n(configuration.GetSection(Sl4nConfig.SectionName));
ServiceProvider boundProvider = boundServices.BuildServiceProvider();
Sl4nConfig bound = boundProvider.GetRequiredService<IOptions<Sl4nConfig>>().Value;
IHostedService boundWorker = boundProvider.GetServices<IHostedService>().Single();
await boundWorker.StartAsync(CancellationToken.None);
boundProvider.GetRequiredService<ILoggerFactory>().CreateLogger("AotSmoke")
    .LogInformation("Invoice for {Cuit} {Account} BOUND-MARKER", "20-12345678-9", "AR-1234567-8");
await Task.Delay(1000);
await boundWorker.StopAsync(CancellationToken.None);
await boundProvider.DisposeAsync();
Console.SetOut(real);
string boundOutput = boundCaptured.ToString();

string? bindingFailure =
    bound.Masking.RegexTimeoutMs != 250                                   ? $"regexTimeoutMs = {bound.Masking.RegexTimeoutMs}" :
    bound.Masking.Rules is not [{ Pattern: "^cuit$", Strategy: MaskingStrategy.LastFour, Spec: null },
        { Pattern: "^account$", Spec: { Scope: MaskScope.Digits, UnmaskStart: 2, UnmaskEnd: 1, MaskChar: "#" } }]
        ? "masking rules (with a nested spec) not bound" :
    bound.Context.Source != "frontend"                                    ? $"context.source = '{bound.Context.Source}'" :
    bound.Context.MaxInboundLength != 64                                  ? $"context.maxInboundLength = {bound.Context.MaxInboundLength}" :
    !bound.Context.AutoGenerate.SetEquals(new[] { "correlationId" })      ? "context.autoGenerate (a set) not bound" :
    bound.Context.Inbound.GetValueOrDefault("frontend")?.GetValueOrDefault("correlationId") != "X-Correlation-ID" ? "context.inbound (dictionary of dictionaries) not bound" :
    bound.Context.Outbound.GetValueOrDefault("http")?.GetValueOrDefault("correlationId") != "X-Correlation-ID"   ? "context.outbound not bound" :
    bound.LoggingMatrix.GetValueOrDefault("error") is not ["*"]           ? "loggingMatrix (dictionary of arrays) not bound" :
    bound.RetentionPolicies.GetValueOrDefault("sox") is not { Years: 7, Class: "financial" } ? "retentionPolicies (dictionary of objects) not bound" :
    null;
if (bindingFailure is not null) return Fail($"AddSl4n(IConfiguration) under AOT: {bindingFailure}");
if (!boundOutput.Contains("BOUND-MARKER"))  return Fail($"configuration-bound pipeline never emitted\n{boundOutput}");
if (boundOutput.Contains("20-12345678-9"))  return Fail($"the rule bound from configuration did not mask the CUIT\n{boundOutput}");
if (!boundOutput.Contains("**-*****678-9")) return Fail($"CUIT not masked LastFour by the bound rule\n{boundOutput}");
if (!boundOutput.Contains("AR-12#####-8"))  return Fail($"account not masked by the spec bound from configuration\n{boundOutput}");

// And the shape check runs under AOT too: a matrix level given as a single value fails at startup
// instead of leaving that level with no context fields.
ServiceCollection badServices = new();
badServices.AddSl4n(new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?> { ["sl4n:loggingMatrix:error"] = "*" })
    .Build().GetSection(Sl4nConfig.SectionName));
await using (ServiceProvider badProvider = badServices.BuildServiceProvider())
{
    try
    {
        _ = badProvider.GetRequiredService<IOptions<Sl4nConfig>>().Value;
        return Fail("a scalar loggingMatrix level was accepted under AOT");
    }
    catch (OptionsValidationException ex) when (ex.Message.Contains("sl4n:loggingMatrix:error")) { }
}

// A masking strategy that is not exactly one name ran another strategy: "FullMask, Email" bound as
// Email, and the password came out partly in clear. Now it stops the start — here too, under AOT.
ServiceCollection undefinedStrategyServices = new();
undefinedStrategyServices.AddSl4n(new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["sl4n:masking:rules:0:pattern"]  = "^password$",
        ["sl4n:masking:rules:0:strategy"] = "FullMask, Email",
    })
    .Build().GetSection(Sl4nConfig.SectionName));
await using (ServiceProvider undefinedStrategyProvider = undefinedStrategyServices.BuildServiceProvider())
{
    try
    {
        _ = undefinedStrategyProvider.GetServices<IHostedService>().ToList();
        return Fail("a masking rule with strategy \"FullMask, Email\" was accepted under AOT");
    }
    catch (OptionsValidationException ex) when (ex.Message.Contains("sl4n:masking:rules:0:strategy")) { }
}

// A spec from configuration is read as written too: "scope": "1" would bind as Digits.
ServiceCollection badScopeServices = new();
badScopeServices.AddSl4n(new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["sl4n:masking:rules:0:pattern"]     = "^cuit$",
        ["sl4n:masking:rules:0:spec:scope"]  = "1",
    })
    .Build().GetSection(Sl4nConfig.SectionName));
await using (ServiceProvider badScopeProvider = badScopeServices.BuildServiceProvider())
{
    try
    {
        _ = badScopeProvider.GetServices<IHostedService>().ToList();
        return Fail("a spec with scope \"1\" was accepted under AOT");
    }
    catch (OptionsValidationException ex) when (ex.Message.Contains("sl4n:masking:rules:0:spec:scope")) { }
}

Console.WriteLine("AOT smoke OK — masked console output verified:");
Console.WriteLine(output.Trim());
Console.WriteLine("AOT smoke OK — keyed audit sink received the unmasked truth:");
Console.WriteLine($"  Email={audit["Email"]}  Password={audit["Password"]}");
Console.WriteLine("AOT smoke OK — AddSl4n(IConfiguration) bound every member kind of Sl4nConfig, and its rule masked:");
Console.WriteLine(boundOutput.Trim());
return 0;

/// <summary>In-memory stand-in for an audit ledger. Deliberately NOT writing to the console:
/// the captured console output is asserted to contain no cleartext PII.</summary>
sealed class AuditLedger : ITransport
{
    public List<IReadOnlyDictionary<string, object?>> Entries { get; } = new();
    // Copy: the worker reuses its dictionaries across entries.
    public void Log(IReadOnlyDictionary<string, object?> entry) =>
        Entries.Add(new Dictionary<string, object?>(entry));
}
