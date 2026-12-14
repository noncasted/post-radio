using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Orchestration;

namespace MetaGateway;

public static class PrivateRadio
{
    private const string Host = "hide.post-radio.ru";
    private const string Scheme = "PrivateRadio";

    public static void AddPrivateRadio(this WebApplicationBuilder builder)
    {
        var access = builder.AddConsoleAccess();
        if (!access.IsEnabled)
            throw new InvalidOperationException("Private radio requires console authentication");

        builder.Services.AddDataProtection().SetApplicationName("post-radio-private");
        builder.Services.AddAuthentication(Scheme).AddCookie(Scheme, options => {
            options.Cookie.Name = "__Host-PrivateRadio";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromDays(7);
            options.SlidingExpiration = true;
            options.Events.OnRedirectToLogin = context => {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddRateLimiter(options => {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Scheme, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    public static RouteGroupBuilder MapPrivateRadio(this WebApplication app)
    {
        app.UseRateLimiter();
        app.Use(async (context, next) => {
            context.Response.OnStarting(() => {
                var headers = context.Response.Headers;
                headers.CacheControl = "private, no-store";
                headers["X-Robots-Tag"] = "noindex, nofollow";
                headers["Referrer-Policy"] = "same-origin";
                headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; " +
                                                "frame-ancestors 'none'; form-action 'self'; base-uri 'self'";
                return Task.CompletedTask;
            });
            await next();
        });
        app.UseAuthentication();
        app.UseAuthorization();

        var site = app.MapGroup("").RequireHost(Host);
        var root = Path.Combine(AppContext.BaseDirectory, "frontend");
        site.MapGet("/", (HttpContext context) => context.User.Identity?.IsAuthenticated == true
            ? Results.File(Path.Combine(root, "radio.html"), "text/html; charset=utf-8")
            : PrivateLogin.Page());
        site.MapPost("/login", Login).RequireRateLimiting(Scheme).WithMetadata(new RequestSizeLimitAttribute(1024));

        var player = site.MapGroup("").RequireAuthorization();
        player.MapGet("/favicon.png", () => Results.File(Path.Combine(root, "favicon.png"), "image/png"));
        MapAssets(player, root, "js", "text/javascript");
        MapAssets(player, root, "css", "text/css");
        return player;
    }

    private static void MapAssets(RouteGroupBuilder player, string root, string folder, string contentType)
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), $"*.{folder}"))
            player.MapGet($"/{folder}/{Path.GetFileName(file)}", () => Results.File(file, contentType));
    }

    private static async Task<IResult> Login(HttpContext context, ConsoleAccess access)
    {
        var request = context.Request;
        if (request.Headers.Origin != $"https://{Host}" || !request.HasFormContentType)
            return Results.BadRequest();

        var form = await request.ReadFormAsync(context.RequestAborted);
        if (!access.IsValid(form["key"]))
            return PrivateLogin.Page(invalid: true);

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "player")], Scheme);
        await context.SignInAsync(Scheme, new ClaimsPrincipal(identity));
        return Results.Redirect("/");
    }
}
