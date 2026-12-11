using Cluster.Configs;
using Cluster.Coordination;
using Cluster.Deploy;
using Cluster.Discovery;
using Cluster.Monitoring;
using Cluster.Monitoring.Online;
using Cluster.State;
using Common;
using Common.Extensions;
using Infrastructure;
using Infrastructure.Execution;
using Infrastructure.Startup;
using Infrastructure.State;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Orchestration;

// Cluster services of every host kind. Project services come from the modules of ClusterComposition.
public static class ProjectsSetupExtensions
{
    extension(IHostApplicationBuilder builder)
    {
        public IHostApplicationBuilder SetupCoordinator(ClusterComposition composition)
        {
            // Basic services
            builder
                .AddServiceDefaults()
                .AddOrleansClient();

            // Coordinator-specific readiness: deploy identity assigned by DeployIdentity BackgroundService
            builder.Services.AddHealthChecks()
                   .AddCheck<CoordinatorReadyHealthCheck>("coordinator-deploy", tags: ["ready"]);

            builder.Services.Configure<CoordinatorHealthOptions>(_ => { });

            builder.Add<ClusterConfigsSetup>()
                   .As<ICoordinatorSetupCompleted>();

            // Online users of the deploy: one tracker, on the coordinator only.
            builder.AddOnlineTracker();

            // Cluster services
            builder
                .AddBase(ServiceTag.Coordinator, composition);

            return builder;
        }

        // A gateway: an Orleans client host with the client endpoints (meta gateway, game server).
        public IHostApplicationBuilder SetupGateway(ServiceTag role, ClusterComposition composition)
        {
            // Basic services
            builder
                .AddServiceDefaults()
                .AddOrleansClient();

            builder.Services.AddOpenApi();

            // Cluster services
            builder
                .AddBase(role, composition)
                .ConfigureCors();

            return builder;
        }

        public IHostApplicationBuilder SetupSilo(ServiceTag role, ClusterComposition composition)
        {
            // Basic services
            builder
                .AddServiceDefaults()
                .ConfigureSilo();

            builder.Add<SideEffectsWorker>()
                   .As<IHostedService>();

            // Cluster services
            builder
                .AddBase(role, composition);

            return builder;
        }

        public IHostApplicationBuilder SetupConsole(ServiceTag role, ClusterComposition composition)
        {
            // Basic services
            builder
                .AddServiceDefaults()
                .AddOrleansClient();

            // Cluster services
            builder
                .AddBlazorComponents()
                .AddBase(role, composition);

            return builder;
        }

        private IHostApplicationBuilder AddBase(ServiceTag serviceTag, ClusterComposition composition)
        {
            if (builder is WebApplicationBuilder webBuilder)
                webBuilder.Host.UseDefaultServiceProvider(options => options.ValidateOnBuild = true);

            builder.Services.AddHostedService<ClusterParticipantStartup>();
            builder.Services.AddHostedService<DeployHealthChecker>();

            builder.Add<ClusterParticipantContext>()
                   .As<IClusterParticipantContext>();

            builder.Add<DeployContext>()
                   .As<IDeployContext>();

            builder.Add<ClusterStartupConfig>()
                   .As<IClusterStartupConfig>();

            builder.ConfigureRequiredServices(composition.RequiredServices.ToArray());

            builder
                .AddEnvironment(serviceTag)
                .AddServiceLoop()
                .AddMessaging()
                .AddOrleansUtils()
                .AddServiceDiscovery()
                .AddTaskScheduling()
                .AddDeployCleanup()
                .AddClusterFeatures()
                .AddConfigs()
                .AddSideEffects()
                .AddStates(composition)
                .AddMartenStore()
                .AddMonitoring();

            builder.Add<DbSource>()
                   .As<IDbSource>();

            builder.Add<StateStorageReader>()
                   .As<IStateStorageReader>();

            builder.AddMetricsSnapshots();

            foreach (var module in composition.Modules)
                module.ConfigureServices(serviceTag, builder);

            return builder;
        }

        private IHostApplicationBuilder AddStates(ClusterComposition composition)
        {
            var states = new List<GrainStateInfo>();
            composition.RegisterStates(states);
            var registry = new GrainStatesRegistry(states);
            builder.Add(registry).As<IGrainStatesRegistry>();
            return builder;
        }

        private IHostApplicationBuilder AddSideEffects()
        {
            builder.Add<SideEffectsStorage>()
                   .As<ISideEffectsStorage>();

            builder.Services.Add<SideEffectsMonitorService>()
                             .As<ILocalSetupCompleted>();

            return builder;
        }

        private IHostApplicationBuilder AddBlazorComponents()
        {
            builder.Services
                   .AddRazorComponents()
                   .AddInteractiveServerComponents();

            return builder;
        }
    }
}
