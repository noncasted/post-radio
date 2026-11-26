using Benchmarks;
using Cluster.Configs;
using Cluster.Discovery;
using Meta.Audio;
using Meta.Images;
using Meta.Media;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Orchestration;

// Services of the radio by role. Cluster services of every role come from ProjectsSetupExtensions.
public class GameModule : IGameModule
{
    public void ConfigureServices(ServiceTag role, IHostApplicationBuilder builder)
    {
        // Every role, as before the move to the framework: the audio and images startups and caches run in every host.
        builder.AddMediaStorage()
               .AddAudioServices()
               .AddImagesServices()
               .AddFrontendConfig();

        if (role == ServiceTag.Coordinator)
        {
            // Seeds the frontend config from config.frontend.json in the coordinator content root.
            builder.AddFrontendConfigSetup();
            return;
        }

        if (role == GameRoles.Console)
        {
            // HTTP client for cross-gateway monitoring.
            builder.Services.AddHttpClient("meta", c => c.BaseAddress = new Uri("http://meta"));

            // Media uploads (images, audio) go through the Blazor circuit.
            builder.Services.Configure<HubOptions>(options => options.MaximumReceiveMessageSize = 10 * 1024 * 1024);
        }
    }
}

public static class GameCompositionExtensions
{
    // The composition of this project: required roles, generated state registry, the radio and the benchmarks.
    public static ClusterComposition CreateGameComposition(this IHostApplicationBuilder builder)
    {
        var benchmarks = BenchmarksAvailability.Read(builder.Configuration, builder.Environment);

        return new ClusterComposition
        {
            RequiredServices = GameRoles.Required,
            RegisterStates = GeneratedStatesRegistration.AddAllStates,
            Modules =
            [
                new GameModule(),
                new BenchmarksModule(benchmarks, GameRoles.Console),
            ]
        };
    }
}
