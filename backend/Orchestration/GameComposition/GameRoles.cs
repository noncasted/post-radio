using Cluster.Discovery;

namespace Orchestration;

// Roles of the hosts of this project. Coordinator is a part of the cluster itself (ServiceTag.Coordinator).
public static class GameRoles
{
    // Meta gateway: the radio HTTP endpoints of the frontend.
    public static readonly ServiceTag Meta = new("Meta");

    // Orleans silo: hosts the grains.
    public static readonly ServiceTag Silo = new("Silo");

    // Admin console.
    public static readonly ServiceTag Console = new("Console");

    // The public radio site (backend/Frontend): a plain web host, not a cluster participant (not in Required); the tag
    // names its host in a monolith.
    public static readonly ServiceTag Frontend = new("Frontend");

    // The required set of the cluster, in the order the console lists the roles.
    public static readonly IReadOnlyList<ServiceTag> Required = [ServiceTag.Coordinator, Meta, Silo, Console];
}
