// Package smoke: the three PACKED packages, installed from a local feed into a clean consumer,
// published with Native AOT and EXECUTED (scripts/package-smoke.sh, CI job package-smoke).
// tests/sl4n.AotSmoke proves the source runs under AOT; this proves the .nupkg does — its
// dependencies, its framework reference, what it carries and what it forgot to carry.
//
// One real HTTP request goes through Kestrel and sl4n.AspNetCore's middleware, logs PII through
// the README idiom, and lands in sl4n.Testing's SpyTransport. Exit 0 = the contract holds.
// Usage: sl4n.PackageTest <expected-version>
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sl4n;
using Sl4n.AspNetCore;
using Sl4n.Testing;

if (args.Length != 1)
{
    Console.Error.WriteLine("usage: sl4n.PackageTest <expected-version>");
    return 2;
}
string expectedVersion = args[0];
List<string> failures = new();

// 1. The binary carries the packed assemblies, all three at the version that was packed. The
//    informational version is "<Version>+<commit>" when SourceLink adds the commit.
foreach (Assembly assembly in new[] { typeof(Sl4nConfig).Assembly, typeof(Sl4nMiddleware).Assembly, typeof(SpyTransport).Assembly })
{
    string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    string name = assembly.GetName().Name ?? "?";
    if (informational is null || (informational != expectedVersion && !informational.StartsWith(expectedVersion + "+", StringComparison.Ordinal)))
        failures.Add($"{name}: informational version '{informational}', expected {expectedVersion}");
}

// 2. The README idiom, end to end, over a real socket.
SpyTransport spy = new();
WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddSl4n(cfg =>
{
    cfg.Masking.EnableDefaultRules = true;
    cfg.Context.Source = "edge";
    cfg.Context.Inbound["edge"] = new() { ["correlationId"] = "X-Correlation-Id" };
    cfg.Context.Outbound["response"] = new() { ["correlationId"] = "X-Correlation-Id" };
    cfg.Context.ResponseTarget = "response";
});
builder.Services.AddSl4nAspNetCore();
builder.Services.UseSpyTransport(spy);

WebApplication app = builder.Build();
app.UseSl4n();
// A plain RequestDelegate, not MapGet: a minimal-API lambda needs the Web SDK's request delegate
// generator to be AOT-safe, and that is ASP.NET's surface under test, not sl4n's.
app.Run(context =>
{
    ILogger logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PaymentService");
    logger.LogInformation("Card charged {Amount} for {Email} pw {Password} PKG-MARKER", 299.9, "john@example.com", "hunter2");
    return Task.CompletedTask;
});

await app.StartAsync();
string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

using (HttpClient client = new())
{
    using HttpRequestMessage request = new(HttpMethod.Get, $"{address}/charge");
    request.Headers.Add("X-Correlation-Id", "pkg-smoke-001");
    using HttpResponseMessage response = await client.SendAsync(request);
    if (!response.IsSuccessStatusCode)
        failures.Add($"GET /charge returned {(int)response.StatusCode}");
    if (!response.Headers.TryGetValues("X-Correlation-Id", out IEnumerable<string>? echoed) || echoed.Single() != "pkg-smoke-001")
        failures.Add("the middleware did not write the correlation id back on the response");
}

// The worker drains the channel on its own thread.
IReadOnlyDictionary<string, object?>? entry = null;
for (int i = 0; i < 50 && entry is null; i++)
{
    entry = spy.Entries.FirstOrDefault(e => (e.GetValueOrDefault("message") as string)?.Contains("PKG-MARKER") == true);
    if (entry is null) await Task.Delay(100);
}
await app.StopAsync();
await app.DisposeAsync();

if (entry is null)
{
    failures.Add($"the log line never reached the SpyTransport ({spy.Count} entries captured)");
}
else
{
    string all = string.Join(" ", entry.Select(kv => $"{kv.Key}={kv.Value}"));
    if (all.Contains("john@example.com")) failures.Add("cleartext email leaked (message or field)");
    if (all.Contains("hunter2"))          failures.Add("cleartext password leaked (message or field)");
    if (entry.GetValueOrDefault("Email") as string != "j***@example.com")
        failures.Add($"Email not masked as expected: {entry.GetValueOrDefault("Email")}");
    if (entry.GetValueOrDefault("Password") as string != "[REDACTED]")
        failures.Add($"Password not redacted: {entry.GetValueOrDefault("Password")}");
    if (entry.GetValueOrDefault("correlationId") as string != "pkg-smoke-001")
        failures.Add($"correlationId not propagated from the inbound header: {entry.GetValueOrDefault("correlationId")}");
}

if (failures.Count > 0)
{
    Console.Error.WriteLine("PACKAGE SMOKE FAILED:");
    foreach (string failure in failures) Console.Error.WriteLine($"  - {failure}");
    return 1;
}

Console.WriteLine($"package smoke OK — sl4n, sl4n.AspNetCore and sl4n.Testing {expectedVersion}, from the packed .nupkg, under Native AOT:");
Console.WriteLine("  " + string.Join(" ", entry!.Select(kv => $"{kv.Key}={kv.Value}")));
return 0;
