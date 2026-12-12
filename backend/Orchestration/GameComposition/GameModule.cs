using Benchmarks;
using Cluster.Configs;
using Cluster.Discovery;
using Cluster.Monitoring.Online;
using Meta.Audio;
using Meta.Chat;
using Meta.Chat.Moderation;
using Meta.Images;
using Meta.Listeners;
using Meta.Media;
using Meta.Statistics;
using Meta.Telegram;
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

        if (role == GameRoles.Meta || role == GameRoles.Console)
        {
            builder.Services.AddSingleton<ChatStorage>();
            builder.Services.AddTransient<ChatService>();
            builder.Services.AddSingleton<ChatFeed>();
            builder.Services.AddSingleton<ChatCooldown>();
            builder.Services.AddHostedService(services => services.GetRequiredService<ChatFeed>());
        }

        if (role == GameRoles.Meta)
        {
            builder.Services.AddSingleton<PictureGallery>();
            builder.Services.AddSingleton<ModerationCapacity>();
            builder.Services.AddSingleton<ChatModerationQueue>();
            builder.Services.AddHttpClient<ChatModeration>(client => client.Timeout = TimeSpan.FromSeconds(10));
            builder.Services.AddHostedService<ChatModerationWorker>();
        }

        if (role == ServiceTag.Coordinator)
        {
            // Seeds the frontend config from config.frontend.json in the coordinator content root.
            builder.AddFrontendConfigSetup();
            return;
        }

        if (role == GameRoles.Meta || role == GameRoles.Console)
            builder.Services.AddSingleton<PlaybackHistory>();

        if (role == GameRoles.Console)
        {
            builder.Services.AddSingleton<IOnlineDaysStore, OnlineDaysStore>();
            builder.Services.AddSingleton<OnlineHistory>();
            builder.Services.AddSingleton<PlaybackStatistics>();
            builder.Services.AddSingleton<ListenerTags>();

            // Токен входит в URL. Повтор POST после таймаута может создать второй пост.
            builder.Services.AddSingleton(services => new TelegramAnnouncements(
                new HttpClient(new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
                }) { Timeout = TimeSpan.FromSeconds(60) },
                builder.Configuration,
                services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TelegramAnnouncements>>()));

            builder.Services.AddSingleton<ImportAnnouncements>();
            builder.Services.AddHostedService(services => services.GetRequiredService<ImportAnnouncements>());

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
