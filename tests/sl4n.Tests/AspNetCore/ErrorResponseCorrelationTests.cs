using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sl4n.AspNetCore;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// R9 (code review 2026-12-12): the middleware wrote the response headers before next(), so the
/// exception handler's Response.Clear() stripped them — the one response a caller most needs to
/// correlate, a 500, came back without its id.
/// </summary>
public sealed class ErrorResponseCorrelationTests : IAsyncDisposable
{
    private sealed class CapturingTransport : ITransport
    {
        private readonly object _gate = new();
        private readonly List<Dictionary<string, object?>> _entries = new();
        public void Log(IReadOnlyDictionary<string, object?> entry) { lock (_gate) _entries.Add(new(entry)); }
        public List<Dictionary<string, object?>> Entries { get { lock (_gate) return _entries.ToList(); } }
    }

    private readonly CapturingTransport _transport = new();
    private IHost? _host;

    private async Task<HttpClient> ClientAsync(bool sl4nFirst, RequestDelegate endpoint)
    {
        _host = await new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                {
                    services.AddSl4n(cfg =>
                    {
                        cfg.Context.Source = "frontend";
                        cfg.Context.Inbound["frontend"]  = new() { ["correlationId"] = "X-Correlation-Id" };
                        cfg.Context.Outbound["response"] = new() { ["correlationId"] = "X-Correlation-Id" };
                        cfg.Context.ResponseTarget = "response";
                    });
                    services.AddSingleton<ITransport>(_transport);
                    services.AddSl4nAspNetCore();
                });
                web.Configure(app =>
                {
                    Action<IApplicationBuilder> handler = a => a.UseExceptionHandler(err => err.Run(async ctx =>
                    {
                        ctx.Response.StatusCode = 500;
                        await ctx.Response.WriteAsync("oops");
                    }));
                    if (sl4nFirst) { app.UseSl4n(); handler(app); }
                    else           { handler(app); app.UseSl4n(); }
                    app.Run(endpoint);
                });
            })
            .StartAsync();
        return _host.GetTestClient();
    }

    private static Task Throws(HttpContext _) => throw new InvalidOperationException("boom");

    private static HttpRequestMessage Get() =>
        new HttpRequestMessage(HttpMethod.Get, "/").WithHeader("X-Correlation-Id", "req-500");

    [Theory]
    [InlineData(true)]    // as documented: UseSl4n first
    [InlineData(false)]   // the exception handler outside it
    public async Task A_500_from_the_exception_handler_still_carries_the_correlation_header(bool sl4nFirst)
    {
        HttpClient client = await ClientAsync(sl4nFirst, Throws);

        HttpResponseMessage response = await client.SendAsync(Get());

        ((int)response.StatusCode).Should().Be(500);
        response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which.Should().Be("req-500");
    }

    [Fact]
    public async Task With_UseSl4n_first_the_exception_handlers_error_log_carries_the_correlation_id()
    {
        HttpClient client = await ClientAsync(sl4nFirst: true, Throws);

        await client.SendAsync(Get());
        await _host!.StopAsync();

        _transport.Entries.Should().Contain(e => (string?)e["level"] == "error" && (string?)e.GetValueOrDefault("correlationId") == "req-500");
    }

    [Fact]
    public async Task A_header_the_app_set_itself_is_not_overwritten()
    {
        HttpClient client = await ClientAsync(sl4nFirst: true, async ctx =>
        {
            ctx.Response.Headers["X-Correlation-Id"] = "app-chosen";
            await ctx.Response.WriteAsync("ok");
        });

        HttpResponseMessage response = await client.SendAsync(Get());

        response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which.Should().Be("app-chosen");
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null) { await _host.StopAsync(); _host.Dispose(); }
    }
}
