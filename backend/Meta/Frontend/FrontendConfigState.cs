using Infrastructure;

namespace Cluster.Configs;

public class FrontendConfigState(AddressableStateUtils utils)
    : AddressableState<FrontendOptions>(utils), IFrontendConfig;
