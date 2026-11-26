using System.Security.Cryptography;
using System.Text;
using Cluster.Deploy;
using Cluster.Monitoring;
using Common.Extensions;
using Infrastructure;
using Internal;

namespace MetaGateway.Presence;

public interface IListenerPresence
{
    // Registers one listening client. Called only while audio is actually playing in the browser: opening the page is
    // not presence. An empty or oversized id is not counted.
    void Touch(string? clientId);
}

// Feeds the framework online tracker: the listeners of this host are its slice of ConnectedUsersLiveData, one entry
// per device (the fingerprint the frontend sends with every heartbeat, so the tabs of one browser are one listener).
// A listener silent for longer than ListenerTtl is dropped by the sweep. Every change of the set and its push run under
// one lock, so SetSlice calls start in the order of the changes and the last pushed slice is the current set.
public class ListenerPresence : IListenerPresence, ICoordinatorSetupCompleted
{
    public ListenerPresence(
        IServiceSlicedState<ConnectedUsersLiveData, List<ConnectedUserEntry>> liveData,
        IDeployContext deployContext,
        TimeProvider time,
        ILogger<ListenerPresence> logger)
    {
        _liveData = liveData;
        _deployContext = deployContext;
        _time = time;
        _logger = logger;
    }

    // Three heartbeat intervals: background tabs get their timers throttled to roughly one tick per minute, and a
    // listener must not blink out because of that.
    public static readonly TimeSpan ListenerTtl = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(15);
    public const int MaxClientIdLength = 128;

    private readonly IServiceSlicedState<ConnectedUsersLiveData, List<ConnectedUserEntry>> _liveData;
    private readonly IDeployContext _deployContext;
    private readonly TimeProvider _time;
    private readonly ILogger<ListenerPresence> _logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, DateTime> _lastSeen = new();

    // The slice is written only after the host joined its deploy: a heartbeat that comes earlier is kept and pushed
    // with the first slice.
    private bool _isStarted;

    public Task OnCoordinatorSetupCompleted(IReadOnlyLifetime lifetime)
    {
        // The slice belongs to the deploy: the sweep stops with the epoch, as the framework OnlineTracker does.
        var deployLifetime = _deployContext.DeployLifetime;

        lock (_lock)
        {
            _isStarted = true;
            PushLiveData();
        }

        SweepLoop(deployLifetime).NoAwait();
        return Task.CompletedTask;
    }

    public void Touch(string? clientId)
    {
        var listenerId = ToListenerId(clientId);

        if (listenerId == null)
            return;

        var now = _time.GetUtcNow().UtcDateTime;

        lock (_lock)
        {
            var isNew = _lastSeen.ContainsKey(listenerId.Value) == false;
            _lastSeen[listenerId.Value] = now;

            if (isNew == true)
                PushLiveData();
        }
    }

    // Drops the listeners silent for longer than ListenerTtl; pushes the slice only when the set changed.
    public void Sweep()
    {
        var cutoff = _time.GetUtcNow().UtcDateTime - ListenerTtl;

        lock (_lock)
        {
            var expired = _lastSeen.Where(entry => entry.Value < cutoff)
                                   .Select(entry => entry.Key)
                                   .ToList();

            if (expired.Count == 0)
                return;

            foreach (var listenerId in expired)
                _lastSeen.Remove(listenerId);

            PushLiveData();
        }
    }

    // The device fingerprint becomes a Guid: the first 16 bytes of its SHA-256. The tracker only ever needs to tell
    // two devices apart, never to identify one.
    public static Guid? ToListenerId(string? clientId)
    {
        var value = clientId?.Trim();

        if (string.IsNullOrWhiteSpace(value) == true || value.Length > MaxClientIdLength)
            return null;

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(hash.AsSpan(0, 16));
    }

    private async Task SweepLoop(IReadOnlyLifetime lifetime)
    {
        while (lifetime.IsTerminated == false)
        {
            try
            {
                await Task.Delay(SweepInterval, _time, lifetime.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                Sweep();
            }
            catch (Exception e)
            {
                _logger.LogError(e, "[ListenerPresence] Sweep failed");
            }
        }
    }

    // Called under _lock.
    private void PushLiveData()
    {
        if (_isStarted == false)
            return;

        _liveData.SetSlice(_lastSeen.Keys.Select(id => new ConnectedUserEntry
        {
            UserId = id
        }).ToList()).NoAwait();
    }
}
