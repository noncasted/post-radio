using Frontend.Components;
using Frontend.Services;
using Infrastructure.Telemetry;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Frontend;

// The host of the public radio site: a plain web host (no Orleans, no database, not a cluster participant) that renders
// the player and proxies /api to meta. The separate service (Orchestration/Services/Frontend) runs it alone, a monolith
// next to the cluster roles.
public static class FrontendHost
{
    // The base url of meta: Aspire service discovery (WithReference(meta)) in dev, the variable services__meta__http__0
    // in a deploy.
    public const string MetaUrlKey = "services:meta:http:0";

    public static WebApplication Build(WebApplicationOptions options)
    {
        var builder = WebApplication.CreateBuilder(options);

        builder.AddTelemetryDefaults();

        builder.Services.AddHealthChecks()
               .AddCheck("self", () => HealthCheckResult.Healthy(), ["live", "ready"]);

        var metaUrl = builder.Configuration[MetaUrlKey];

        if (string.IsNullOrWhiteSpace(metaUrl))
            throw new InvalidOperationException($"{MetaUrlKey} (the base url of meta) is not set");

        builder.Services.AddHttpClient("meta", client => client.BaseAddress = new Uri(metaUrl));

        // Under InteractiveServer the api client runs on the server, so it talks to meta
        // directly instead of looping back through this host's own proxy.
        builder.Services.AddScoped<IRadioApi>(sp => new RadioApi(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("meta"),
            sp.GetRequiredService<ILogger<RadioApi>>()));

        builder.Services.AddRazorComponents()
               .AddInteractiveServerComponents();

        var site = builder.Configuration.GetSection("Site").Get<SiteOptions>() ?? new SiteOptions();
        builder.Services.AddSingleton(site);

        var app = builder.Build();

        app.Use(async (ctx, next) =>
        {
            if (!TelemetryInstrumentation.IsHealthCheck(ctx.Request.Path))
                app.Logger.LogInformation("[Req] {Method} {Path}{Query}", ctx.Request.Method, ctx.Request.Path, ctx.Request.QueryString);

            await next();
        });

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }

        app.UseAntiforgery();

        // MapStaticAssets over UseStaticFiles: it fingerprints wwwroot and _framework at build time
        // and serves them immutable, so a repeat visit stops spending a round trip revalidating
        // every script. Plain UseStaticFiles sent no Cache-Control at all.
        app.MapStaticAssets();

        MapHealthEndpoints(app);
        MapMetaProxy(app);
        MapSeoFiles(app);

        app.MapRazorComponents<App>()
           .AddInteractiveServerRenderMode();

        return app;
    }

    // The health paths of the framework hosts: /ready of every port is the healthcheck of the deploy.
    private static void MapHealthEndpoints(WebApplication app)
    {
        app.MapHealthChecks(TelemetryInstrumentation.HealthEndpointPath);

        app.MapHealthChecks(TelemetryInstrumentation.AlivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("live")
        });

        app.MapHealthChecks(TelemetryInstrumentation.ReadyEndpointPath, new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("ready")
        });
    }

    // Still required: audio and image urls handed to the browser are relative to this host.
    private static void MapMetaProxy(WebApplication app)
    {
        app.Map("/api/{**path}", async (HttpContext ctx, IHttpClientFactory factory, string path) =>
        {
            var client = factory.CreateClient("meta");
            var target = $"api/{path}{ctx.Request.QueryString}";
            using var req = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), target);

            if (ctx.Request.ContentLength > 0 || ctx.Request.Headers.ContainsKey("Transfer-Encoding"))
            {
                req.Content = new StreamContent(ctx.Request.Body);
                if (ctx.Request.ContentType is { } ct)
                    req.Content.Headers.TryAddWithoutValidation("Content-Type", ct);
            }

            foreach (var header in ctx.Request.Headers)
            {
                if (ShouldSkipProxyRequestHeader(header.Key))
                    continue;

                req.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }

            if (ctx.Connection.RemoteIpAddress is { } remoteIp)
                req.Headers.TryAddWithoutValidation("X-Forwarded-For", remoteIp.ToString());

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
            ctx.Response.StatusCode = (int)resp.StatusCode;
            foreach (var h in resp.Headers)
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            foreach (var h in resp.Content.Headers)
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            ctx.Response.Headers.Remove("transfer-encoding");
            ctx.Response.Headers.Remove("connection");
            await resp.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        });
    }

    // Generated rather than served from wwwroot: both files have to name the canonical domain,
    // and a static copy would silently drift from Site:BaseUrl.
    private static void MapSeoFiles(WebApplication app)
    {
        app.MapGet("/robots.txt", (SiteOptions options) => Results.Text(
            $"""
             User-agent: *
             Allow: /

             Sitemap: {options.Url("sitemap.xml")}

             """,
            "text/plain"));

        app.MapGet("/sitemap.xml", (SiteOptions options) => Results.Text(
            $"""
             <?xml version="1.0" encoding="UTF-8"?>
             <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
               <url>
                 <loc>{options.Url("/")}</loc>
                 <changefreq>daily</changefreq>
                 <priority>1.0</priority>
               </url>
             </urlset>

             """,
            "application/xml"));
    }

    private static bool ShouldSkipProxyRequestHeader(string name)
    {
        return string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase)
               || string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase)
               || string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase)
               || string.Equals(name, "Connection", StringComparison.OrdinalIgnoreCase)
               || string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
               || string.Equals(name, "X-Forwarded-For", StringComparison.OrdinalIgnoreCase);
    }
}
