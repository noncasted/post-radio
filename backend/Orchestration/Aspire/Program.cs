using Aspire;
using DeploySetup;
using Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orchestration;
using Projects;

// AppHost is dev-only: production runs through docker-compose.yaml + Coolify, which
// does not boot this assembly.

LogCleanup.Run();

var builder = DistributedApplication.CreateBuilder(args);

builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

var configuration = builder.Configuration;
configuration.AddJsonFile("appsettings.local.json", true);

if (configuration.GetSection("Local").GetSection("KillPrevious").Get<bool>())
    ProcessCleanup.Run();

var consoleToken = configuration["ConsoleToken"] ?? "";

var upstream = DbUpstreamFactory.Create(builder, configuration);
var pgbouncer = PgBouncerFactory.Create(builder, upstream);

var dbConnection = $"Host=127.0.0.1;" +
                   $"Port={pgbouncer.Port};" +
                   $"Database={upstream.Database};" +
                   $"Username={upstream.User};" +
                   $"Password={upstream.Password}";

var mediaRoot = configuration["MediaStorage:RootPath"]
                ?? Path.Combine(TelemetryPaths.FindProjectRoot() ?? AppContext.BaseDirectory, ".media");
Directory.CreateDirectory(Path.Combine(mediaRoot, "audio"));
Directory.CreateDirectory(Path.Combine(mediaRoot, "images"));

var silo = builder.AddProject<Silo_Service>("silo");
silo.WaitFor(pgbouncer.Resource);

var coordinator = builder.AddProject<Coordinator_Service>("coordinator");
var meta = builder.AddProject<MetaGateway_Service>("meta");

var console = builder
              .AddProject<ConsoleGateway_Service>("console")
              .WithEnvironment("CONSOLE_TOKEN", consoleToken);

if (!string.IsNullOrWhiteSpace(configuration["Parameters:chat-opencode-go-api-key"]))
{
    var chatKey = builder.AddParameter("chat-opencode-go-api-key", secret: true);
    meta.WithEnvironment("Chat__OpenCodeGoApiKey", chatKey);
    console.WithEnvironment("Chat__OpenCodeGoApiKey", chatKey);
}

var frontend = builder.AddProject<Frontend_Service>("frontend")
                      .WithReference(meta);

foreach (var project in ProjectResources())
    project.WithEnvironment("MediaStorage__RootPath", mediaRoot);

// SoundCloud streaming rights depend on the session the request runs under, so the
// optional authorization/proxy settings are forwarded from the AppHost environment
// instead of being committed to appsettings. Blank means "anonymous, direct".
foreach (var (key, value) in ReadSoundCloudSettings())
{
    foreach (var project in ProjectResources())
        project.WithEnvironment(key, value);
}

SetupDB();
SetupOrleansIdentity();
SetupBenchmarks();

coordinator.WaitFor(silo);
meta.WaitFor(silo).WaitFor(coordinator);
console.WaitFor(silo).WaitFor(coordinator);
frontend.WaitFor(meta);

// The in-process migrator runs before the silo starts, and every other role waits for the silo: on a fresh database the
// roles would otherwise read the tables before they exist (42P01). Once per AppHost run (a restart of the silo from the
// dashboard does not migrate again); it retries while the database is still starting.
var migration = new Lazy<Task>(() => PostResourcesSetup.Run(configuration));
builder.Eventing.Subscribe<BeforeResourceStartedEvent>(silo.Resource, (_, _) => migration.Value);

builder.Build().Run();

return;

// The cluster roles; the frontend is a plain web host that only proxies to meta.
IResourceBuilder<ProjectResource>[] ProjectResources()
{
    return [silo, coordinator, meta, console];
}

// ClusterId / ServiceId are required by OrleansSetupExtensions. "dev" / "dev" are the values the local
// cluster used before they became explicit (UseLocalhostClustering defaults): keep them for the local cluster.
void SetupOrleansIdentity()
{
    var identity = OrleansSetupExtensions.ReadClusterIdentity(configuration);

    foreach (var resource in ProjectResources())
    {
        resource.WithEnvironment("Orleans__ClusterId", identity.ClusterId)
                .WithEnvironment("Orleans__ServiceId", identity.ServiceId);
    }
}

// Benchmarks are opt-in (BenchmarksAvailability): the dev cluster runs them against the local database.
// docker-compose.yaml (production) never sets the flag. The in-process migrator (PostResourcesSetup) reads it
// from this configuration to create the benchmark state tables.
void SetupBenchmarks()
{
    configuration[DeployStates.BenchmarksEnabledKey] = "true";

    foreach (var resource in ProjectResources())
        resource.WithEnvironment("Benchmarks__Enabled", "true");
}

Dictionary<string, string> ReadSoundCloudSettings()
{
    var settings = new Dictionary<string, string>();

    foreach (var name in new[] { "SoundCloudAuthorization", "SoundCloudClientId", "Socks5Proxy" })
    {
        var value = configuration[$"Audio:{name}"]
                    ?? Environment.GetEnvironmentVariable($"Audio__{name}");

        if (!string.IsNullOrWhiteSpace(value))
            settings[$"Audio__{name}"] = value;
    }

    return settings;
}

void SetupDB()
{
    var projectResources = ProjectResources();

    configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["postgres"] = dbConnection,
        ["ConnectionStrings__postgres"] = dbConnection
    });

    foreach (var resource in projectResources)
    {
        resource.WithEnvironment(context => {
            context.EnvironmentVariables["postgres"] = dbConnection;
            context.EnvironmentVariables["ConnectionStrings__postgres"] = dbConnection;
        });
    }
}
