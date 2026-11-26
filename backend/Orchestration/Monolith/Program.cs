using Cluster.Discovery;
using Cluster.Monolith;
using ConsoleGateway;
using Coordinator;
using Frontend;
using MetaGateway;
using Orchestration;
using Silo;

// All hosts of the game in one process: the host factories of Services/<Role>, the ports and content roots from
// Monolith:Hosts:<Tag> of the configuration. Each application name is an assembly of this process (ASP.NET Core loads
// it as a hosting startup assembly): the library of the role, and for the console and the site this exe, whose manifest
// (Monolith.staticwebassets.endpoints.json) holds the static web assets that MapStaticAssets finds by the application
// name. The site is a plain host (no cluster participant), the others are the roles of the cluster.
await MonolithRunner.Create(args, [
    Host(GameRoles.Silo, typeof(SiloHost), SiloHost.Build),
    Host(ServiceTag.Coordinator, typeof(CoordinatorHost), CoordinatorHost.Build),
    Host(GameRoles.Meta, typeof(MetaHost), MetaHost.Build),
    Host(GameRoles.Console, typeof(Program), ConsoleHost.Build),
    Host(GameRoles.Frontend, typeof(Program), FrontendHost.Build)
]).Run(CancellationToken.None);

static MonolithHost Host(ServiceTag tag, Type assemblyOf, Func<WebApplicationOptions, WebApplication> build)
{
    return new MonolithHost { Tag = tag, ApplicationName = assemblyOf.Assembly.GetName().Name!, Build = build };
}
