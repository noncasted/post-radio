using Cluster.Discovery;
using Common.Extensions;
using Internal;
using Meta.Operations;

namespace Benchmarks;

public class BenchmarkNodeHandle
{
    public BenchmarkNodeHandle(
        ClusterTestUtils utils,
        IOperationProgress progress,
        IReadOnlyLifetime lifetime,
        CancellationToken cancellationToken = default)
    {
        Progress = progress;
        Lifetime = lifetime;
        CancellationToken = cancellationToken;
        _utils = utils;
    }

    private readonly ClusterTestUtils _utils;
    private readonly List<(ServiceTag, string)> _startedNodes = new();
    private readonly BenchmarkMetricsHandle _metrics = new();

    public IOperationProgress Progress { get; }
    public IReadOnlyLifetime Lifetime { get; }
    public CancellationToken CancellationToken { get; }
    public BenchmarkMetricsHandle Metrics => _metrics;


    public Task StartNode(ServiceTag service, string nodeName, object? payload = null)
    {
        _startedNodes.Add((service, nodeName));
        return _utils.StartNode(service, nodeName, payload);
    }

    // Starts the node on every role of the cluster (the required set of the startup config).
    public Task StartNodeOnEveryRole(string nodeName, object? payload = null)
    {
        return Task.WhenAll(_utils.StartupConfig.RequiredServices.Select(role => StartNode(role, nodeName, payload)));
    }

    public async Task TerminateAllNodes()
    {
        foreach (var (service, nodeName) in _startedNodes)
            await _utils.TerminateNode(service, nodeName);
    }
}