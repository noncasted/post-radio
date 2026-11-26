using System.Security.Claims;
using Console;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Orchestration;

namespace ConsoleGateway;

// The login of the console (only with ConsoleAuthentication on): GET /login?token=... checks the console token and
// issues the cookie; without a valid token it answers the login page.
public static class ConsoleLogin
{
    public static void MapConsoleLogin(this WebApplication app, ConsoleAccess access)
    {
        if (access.IsEnabled == false)
            return;

        app.MapGet(ConsoleConstants.Pages.Login, (HttpContext context, string? token) => Login(context, token, access));
    }

    private static async Task Login(HttpContext context, string? token, ConsoleAccess access)
    {
        if (access.IsValid(token))
        {
            var claims = new List<Claim> { new(ClaimTypes.Name, "admin") };
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
            context.Response.Redirect("/");
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        var errorHtml = !string.IsNullOrEmpty(token) ? """<div class="error">Invalid token</div>""" : "";

        await context.Response.WriteAsync(Page(errorHtml));
    }

    private static string Page(string errorHtml)
    {
        return $$"""
            <!DOCTYPE html>
            <html lang="en" class="dark">
            <head>
                <meta charset="utf-8"/>
                <meta name="viewport" content="width=device-width, initial-scale=1.0"/>
                <title>Console — Login</title>
                <style>
                    * { margin: 0; padding: 0; box-sizing: border-box; }
                    body { font-family: system-ui, -apple-system, sans-serif; background: #0a0a0a; color: #fafafa; display: flex; align-items: center; justify-content: center; min-height: 100vh; }
                    .card { background: #141414; border: 1px solid #262626; border-radius: 12px; padding: 2rem; width: 100%; max-width: 400px; }
                    h1 { font-size: 1.5rem; margin-bottom: 0.5rem; }
                    .subtitle { color: #a1a1aa; font-size: 0.875rem; margin-bottom: 1.5rem; }
                    label { display: block; font-size: 0.875rem; font-weight: 500; margin-bottom: 0.5rem; }
                    input { width: 100%; padding: 0.625rem 0.75rem; background: #0a0a0a; border: 1px solid #262626; border-radius: 8px; color: #fafafa; font-size: 0.875rem; outline: none; }
                    input:focus { border-color: #3b82f6; }
                    button { width: 100%; padding: 0.625rem; background: #3b82f6; color: white; border: none; border-radius: 8px; font-size: 0.875rem; font-weight: 500; cursor: pointer; margin-top: 1rem; }
                    button:hover { background: #2563eb; }
                    .error { color: #ef4444; font-size: 0.875rem; margin-bottom: 1rem; }
                </style>
            </head>
            <body>
                <div class="card">
                    <h1>Console</h1>
                    <p class="subtitle">Enter access token to continue</p>
                    {{errorHtml}}
                    <form method="get" action="/login">
                        <label for="token">Token</label>
                        <input type="password" id="token" name="token" placeholder="Enter token..." autofocus required />
                        <button type="submit">Sign in</button>
                    </form>
                </div>
            </body>
            </html>
            """;
    }
}
