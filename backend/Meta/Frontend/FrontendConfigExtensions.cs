using Common.Extensions;
using Infrastructure;
using Microsoft.Extensions.Hosting;

namespace Cluster.Configs;

public static class FrontendConfigExtensions
{
    // Every role: the meta host and the console read the config, the coordinator seeds it (FrontendConfigSetup).
    public static IHostApplicationBuilder AddFrontendConfig(this IHostApplicationBuilder builder)
    {
        builder.AddAddressableState<FrontendConfigState>()
               .As<IFrontendConfig>();

        return builder;
    }

    // The coordinator only, next to ClusterConfigsSetup: config.frontend.json in its content root.
    public static IHostApplicationBuilder AddFrontendConfigSetup(this IHostApplicationBuilder builder)
    {
        builder.Add<FrontendConfigSetup>()
               .As<ICoordinatorSetupCompleted>();

        return builder;
    }
}
