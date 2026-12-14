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

        var app = builder.Build();

        app.UseCors(CorsExtensions.PolicyName);
        MapPublicEndpoints(app);
        app.MapDefaultEndpoints();

        return app;
    }

    public static void MapPublicEndpoints(WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("PublicRadio:Enabled"))
            return;

        app.AddRadioEndpoints();
        app.MapChatEndpoints();
    }
}
