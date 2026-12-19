using Cluster.Discovery;
using Infrastructure.State;
using Microsoft.Extensions.Hosting;

namespace Orchestration;

// A part of the project (the game, the benchmarks) that plugs its services into the cluster hosts.
// Every host calls ConfigureServices of every module once, with its own role, after the cluster services;
// a module registers only what the role needs.
// Union types need no module call: they are registered by [MemoryPackUnion] attributes next to the types.
public interface IGameModule
{
    void ConfigureServices(ServiceTag role, IHostApplicationBuilder builder);
}

// What the composition root of the project hands to every host.
public class ClusterComposition
{
    // Roles that must be present in the service discovery before a participant finishes its startup,
    // in the order the console lists them (ConfigureRequiredServices).
    public required IReadOnlyList<ServiceTag> RequiredServices { get; init; }

    // Fills the grain state registry: the registration Tools/Generators generates in the host assembly of the
    // project (StatesLookupNamespace), it sees every state of the assemblies that assembly references.
    public required Action<List<GrainStateInfo>> RegisterStates { get; init; }

    public required IReadOnlyList<IGameModule> Modules { get; init; }
}
