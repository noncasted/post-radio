using Internal;
using Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cluster.Configs;

// Seeds the frontend config from config.frontend.json of the coordinator content root when it is not stored yet.
public class FrontendConfigSetup : ICoordinatorSetupCompleted
{
    public FrontendConfigSetup(
        IFrontendConfig frontendConfig,
        IHostEnvironment environment,
        ILogger<FrontendConfigSetup> logger)
    {
        _frontendConfig = frontendConfig;
        _environment = environment;
        _logger = logger;
    }

    private readonly IFrontendConfig _frontendConfig;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<FrontendConfigSetup> _logger;

    public Task OnCoordinatorSetupCompleted(IReadOnlyLifetime lifetime)
    {
        return ConfigsInitializer.Init(_environment, "config.frontend", _frontendConfig, _logger);
    }
}
