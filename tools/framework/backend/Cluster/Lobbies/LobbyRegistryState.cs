using Cluster.Deploy;
using Common;
using Infrastructure.State;
using Newtonsoft.Json;
using Shared;

namespace Cluster.Lobbies;

[GenerateSerializer]
[GrainState(Table = "cluster", State = "lobby_registry", Lookup = "LobbyRegistry", Key = GrainKeyType.Guid)]
public class LobbyRegistryState : IDirectStateValue, IDeployScopedState
{
    // Code -> the lobby session that holds it (and the match of the lobby, once it has started).
    [Id(0)] [JsonProperty(nameof(Entries))] private Dictionary<string, LobbyRegistryEntry> _entries = new();

    // Version of the last pushed OpenLobbies.
    [Id(1)] [JsonProperty] public long ListingVersion { get; private set; }

    // The servers whose listed lobbies were left out of the list as gone from the discovery when the version was
    // last advanced for a change of the servers (LobbyRegistry.CheckListedServers).
    [Id(2)] [JsonProperty(nameof(HiddenServers))] private HashSet<Guid> _hiddenServers = new();

    // Code -> the user that holds it outside a lobby (LobbyPresence). A code may be in both maps: the lobby the owner has
    // created with it; it stays the owner's after that lobby releases it.
    [Id(3)] [JsonProperty(nameof(Presences))] private Dictionary<string, LobbyPresence> _presences = new();

    [JsonIgnore] public IReadOnlyDictionary<string, LobbyRegistryEntry> Entries => _entries;
    [JsonIgnore] public IReadOnlyDictionary<string, LobbyPresence> Presences => _presences;
    [JsonIgnore] public IReadOnlySet<Guid> HiddenServers => _hiddenServers;

    public int Version => 0;

    public void Add(string code, LobbyRegistryEntry entry)
    {
        _entries.Add(code, entry);
    }

    public void Remove(string code)
    {
        _entries.Remove(code);
    }

    // A new code is given to nobody who holds it: neither a lobby nor a presence.
    public bool IsTaken(string code)
    {
        return _entries.ContainsKey(code) || _presences.ContainsKey(code);
    }

    // The code of the presence of the user, null when it holds none.
    public string? FindPresenceOf(Guid ownerId)
    {
        foreach (var (code, presence) in _presences)
        {
            if (presence.OwnerId == ownerId)
                return code;
        }

        return null;
    }

    public void AddPresence(string code, LobbyPresence presence)
    {
        _presences.Add(code, presence);
    }

    public void RemovePresence(string code)
    {
        _presences.Remove(code);
    }

    public void HideServers(IEnumerable<Guid> servers)
    {
        _hiddenServers = servers.ToHashSet();
    }

    public void AdvanceListingVersion()
    {
        ListingVersion++;
    }
}
