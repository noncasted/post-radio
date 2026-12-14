using Infrastructure.Telemetry;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;

namespace Frontend;

// The host of the public radio site: a plain web host (no Orleans, no database, not a cluster participant) that serves
// the static site and proxies /api to meta. The separate service (Orchestration/Services/Frontend) runs it alone, a monolith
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
        builder.Services.AddPublicRateLimit();

        builder.Services.AddHealthChecks()
               .AddCheck("self", () => HealthCheckResult.Healthy(), ["live", "ready"]);

        var enabled = builder.Configuration.GetValue<bool>("PublicRadio:Enabled");
        if (enabled)
        {
            var metaUrl = builder.Configuration[MetaUrlKey];
            if (string.IsNullOrWhiteSpace(metaUrl))
                throw new InvalidOperationException($"{MetaUrlKey} (the base url of meta) is not set");

            builder.Services.AddHttpClient("meta", client => client.BaseAddress = new Uri(metaUrl));
        }

        var app = builder.Build();
        app.UseRateLimiter();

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

        MapHealthEndpoints(app);
        if (!enabled)
        {
            MapPausePage(app);
            return app;
        }

        var files = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "frontend"));
        app.Lifetime.ApplicationStopped.Register(files.Dispose);
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (request.Path == "/" && (request.Host.Host.Equals("pictures.post-radio.ru", StringComparison.OrdinalIgnoreCase)
                || request.Host.Host.Equals("pictures.post-radio.com", StringComparison.OrdinalIgnoreCase)))
                request.Path = "/pictures/index.html";
            else if (request.Path == "/" || request.Path == "/index.html")
                request.Path = "/radio.html";

            await next();
        });
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });

        MapMetaProxy(app);

        return app;
    }

    private static void MapPausePage(WebApplication app)
    {
        var page = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "frontend", "index.html"));
        foreach (var path in new[] { "/", "/index.html" })
        {
            app.MapMethods(path, [HttpMethods.Get, HttpMethods.Head], (HttpContext context) => {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Bytes(page, "text/html; charset=utf-8");
            }).RequireHost("post-radio.ru", "www.post-radio.ru", "post-radio.com", "www.post-radio.com",
                "localhost", "127.0.0.1");
        }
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
