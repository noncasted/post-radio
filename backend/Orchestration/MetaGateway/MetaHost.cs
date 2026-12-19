using Common.Extensions;
using MetaGateway.Chat;
using MetaGateway.Presence;
using Orchestration;

namespace MetaGateway;

// The host of the meta role (the radio read API, the player heartbeat): the separate service
// (Services/MetaGateway) runs it alone, a monolith next to the other roles.
public static class MetaHost
{
    public static WebApplication Build(WebApplicationOptions options)
    {
        var builder = WebApplication.CreateBuilder(options);

        builder
            .SetupGateway(GameRoles.Meta, builder.CreateGameComposition())
            .AddListenerPresence();

        if (IsPrivate(builder.Configuration))
            builder.AddPrivateRadio();

        var app = builder.Build();

        app.UseCors(CorsExtensions.PolicyName);
        MapPublicEndpoints(app);
        app.MapDefaultEndpoints();

        return app;
    }

    public static void MapPublicEndpoints(WebApplication app)
    {
        IEndpointRouteBuilder endpoints = app;
        if (IsPrivate(app.Configuration))
            endpoints = app.MapPrivateRadio();
        else if (!app.Configuration.GetValue<bool>("PublicRadio:Enabled"))
            return;

        endpoints.AddRadioEndpoints();
        endpoints.MapChatEndpoints();
    }

    private static bool IsPrivate(IConfiguration configuration) =>
        configuration.GetValue<bool>("PrivateRadio:Enabled") && !configuration.GetValue<bool>("PublicRadio:Enabled");
}
