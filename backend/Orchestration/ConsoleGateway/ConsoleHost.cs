using Benchmarks;
using BlazorBlueprint.Components;
using Console;
using Console.Actions;
using Console.Home;
using Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Orchestration;

namespace ConsoleGateway;

// The host of the console role (the admin UI): the framework console infrastructure with the radio pages and the
// media endpoints. The separate service (Services/ConsoleGateway) runs it alone, a monolith next to the other roles.
public static class ConsoleHost
{
    private const string CoordinatorConfigFolderKey = "CoordinatorConfigFolder";

    public static WebApplication Build(WebApplicationOptions options)
    {
        var builder = WebApplication.CreateBuilder(options);

        builder.SetupConsole(GameRoles.Console, builder.CreateGameComposition());
        builder.Services.Configure<ServiceRoleIcons>(icons => {
            icons.Icons[GameRoles.Meta] = "users";
            icons.Icons[GameRoles.Silo] = "database";
            icons.Icons[GameRoles.Console] = "monitor";
        });
        builder.AddConsoleInfrastructureCard(new ConsoleInfrastructureCard
        {
            Icon = "flask-conical",
            Title = "Benchmarks",
            Description = "Run benchmarks and track performance over time",
            Target = GameConsoleConstants.Pages.Benchmarks
        });
        builder.AddCommonConsoleComponents();
        builder.AddConsoleActions();
        builder.Services.AddBlazorBlueprintComponents();
        // A fixed name isolates the keyring by purpose instead of by the content root (differs between the separate
        // service and a monolith): the console keys decrypt the cookies of either mode.
        builder.Services.AddDataProtection().SetApplicationName("post-radio-console");
        // Write JSON of the coordinator configs only next to the sources: a published container has no such folder.
        builder.AddConsoleInfrastructure(new ConsoleInfrastructureOptions
        {
            CoordinatorConfigFolder = builder.Environment.IsDevelopment() ? CoordinatorConfigFolder(builder) : null
        });

        // Empty / development token: authentication off, Development only; any other environment fails here.
        var access = builder.AddConsoleAccess();
        builder.AddConsoleAuthentication(access);

        var app = builder.Build();

        if (app.Environment.IsDevelopment() == false)
        {
            app.UseExceptionHandler("/Error");
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseConsoleAuthentication(access);
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapConsoleLogin(access);

        // Benchmarks are opt-in (Benchmarks:Enabled, Development only): without them the API is not mapped.
        if (app.Services.GetRequiredService<BenchmarksAvailability>().IsEnabled == true)
            app.AddBenchmarkEndpoints();

        app.MapDefaultEndpoints();
        app.MapConsoleMediaEndpoints();
        app.MapChatImage();
        if (access.IsEnabled)
            new ConsoleAudioEndpoints().Map(app);

        var console = app.MapRazorComponents<App>()
           .AddInteractiveServerRenderMode()
           .AddAdditionalAssemblies(typeof(Home).Assembly, typeof(global::Console.Infrastructure.InfrastructureDashboard).Assembly);

        if (access.IsEnabled)
            console.RequireAuthorization();

        return app;
    }

    // CoordinatorConfigFolder of appsettings.Development.json, relative to the content root: the project folder under
    // the local Aspire or dotnet run, so neither the exe location nor a .git above it matters.
    private static string CoordinatorConfigFolder(WebApplicationBuilder builder)
    {
        var folder = builder.Configuration[CoordinatorConfigFolderKey] ?? throw new InvalidOperationException(
            $"Console in Development: no {CoordinatorConfigFolderKey} in the configuration (content root " +
            $"{builder.Environment.ContentRootPath}), see appsettings.Development.json");

        return Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, folder));
    }
}
