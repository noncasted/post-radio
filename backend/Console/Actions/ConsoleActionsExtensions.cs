using Common.Extensions;
using Microsoft.Extensions.Hosting;

namespace Console.Actions;

public static class ConsoleActionsExtensions
{
    // The radio maintenance actions of the /actions page; called by the console host.
    public static IHostApplicationBuilder AddConsoleActions(this IHostApplicationBuilder builder)
    {
        builder.Add<InvalidTracksRedownloadConsoleAction>()
               .As<IConsoleAction>();
        builder.Add<TrackDurationRepairConsoleAction>()
               .As<IConsoleAction>();

        return builder;
    }
}
