using Console;
using Infrastructure.Telemetry;
using Microsoft.AspNetCore.Authentication.Cookies;
using Orchestration;

namespace ConsoleGateway;

// Cookie authentication of the console, on when the console token is set (ConsoleAccess.IsEnabled): the cookie
// issued by ConsoleLogin, and a redirect to the login page for every request without it, except the static files,
// the login itself and the health endpoints.
public static class ConsoleAuthentication
{
    private const string CookieName = "Console.Auth";

    public static void AddConsoleAuthentication(this WebApplicationBuilder builder, ConsoleAccess access)
    {
        if (access.IsEnabled == false)
            return;

        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
               .AddCookie(options => {
                   options.LoginPath = ConsoleConstants.Pages.Login;
                   options.Cookie.Name = CookieName;
                   options.Cookie.HttpOnly = true;
                   options.Cookie.SameSite = SameSiteMode.Strict;
                   options.ExpireTimeSpan = TimeSpan.FromDays(30);
               });
        builder.Services.AddAuthorization();
    }

    public static void UseConsoleAuthentication(this WebApplication app, ConsoleAccess access)
    {
        if (access.IsEnabled == false)
        {
            app.Logger.LogInformation("[Console] Auth disabled (Development, default token)");
            return;
        }

        app.Logger.LogInformation("[Console] Auth enabled");

        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (context, next) => {
            if (context.GetEndpoint()?.Metadata.GetMetadata<ConsoleAudioEndpoints>() == null)
            {
                await RedirectToLogin(context, next);
                return;
            }

            if (!access.IsAuthorized(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                return;
            }

            await next();
        });
    }

    private static async Task RedirectToLogin(HttpContext context, Func<Task> next)
    {
        var path = context.Request.Path.Value ?? "";

        if (IsOpen(path) == false && context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.Redirect(ConsoleConstants.Pages.Login);
            return;
        }

        await next();
    }

    private static bool IsOpen(string path)
    {
        var isLoginPath = path.StartsWith(ConsoleConstants.Pages.Login, StringComparison.OrdinalIgnoreCase);
        var isStaticPath = path.StartsWith("/_") || path.StartsWith("/css") || path.StartsWith("/styles");

        return isLoginPath || isStaticPath || TelemetryInstrumentation.IsHealthCheck(path);
    }
}
