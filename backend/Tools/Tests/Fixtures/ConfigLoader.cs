using Common.Extensions;

namespace Tests.Fixtures;

/// <summary>
/// Loads the cluster config JSON files from Orchestration/Services/Coordinator, the content root of the coordinator
/// under Aspire. Uses the same JsonUtils.Deserialize (Newtonsoft with TypeNameHandling.All)
/// as ClusterConfigsSetup does in production.
/// </summary>
public static class ConfigLoader
{
    private static readonly Lazy<string> ConfigDirectory = new(FindConfigDirectory);

    /// <summary>
    /// Load a config from its JSON file, e.g. "config.sideEffects" → config.sideEffects.json.
    /// A missing file throws, as in ConfigsInitializer.
    /// </summary>
    public static T Load<T>(string configName) where T : class, new()
    {
        var path = Path.Combine(ConfigDirectory.Value, $"{configName}.json");

        if (File.Exists(path) == false)
            throw new FileNotFoundException($"Config {configName} is missing in {ConfigDirectory.Value}", path);

        var json = File.ReadAllText(path);
        return JsonUtils.Deserialize<T>(json)!;
    }

    private static string FindConfigDirectory()
    {
        // Walk up from the test assembly directory until the backend folder is found
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current != null)
        {
            var candidate = Path.Combine(current.FullName, "backend", "Orchestration", "Services", "Coordinator");

            if (Directory.Exists(candidate))
                return candidate;

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not find Orchestration/Services/Coordinator config directory. " +
                                             $"Searched from: {AppContext.BaseDirectory}");
    }
}
