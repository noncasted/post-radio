using Common.Extensions;
using Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MetaGateway.Presence;

public static class ListenerPresenceExtensions
{
    // The meta host only: the listeners are counted where the player heartbeat arrives.
    public static IHostApplicationBuilder AddListenerPresence(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton(TimeProvider.System);

        builder.Add<ListenerPresence>()
               .As<IListenerPresence>()
               .As<ICoordinatorSetupCompleted>();

        return builder;
    }
}
