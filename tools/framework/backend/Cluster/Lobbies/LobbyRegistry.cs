using Cluster.Discovery;
using Infrastructure;
using Infrastructure.State;
using Microsoft.Extensions.Logging;

namespace Cluster.Lobbies;

// Registry "lobby code -> game server + session" of one deploy (the key is the DeployId, like
// IServiceDiscoveryStorage): game servers register their lobby sessions here, the meta resolves a code typed
// by a user. One grain per deploy makes "the code is unique among the live lobbies" a single-threaded check;
// the state is persistent, so an idle registry is not lost with the grain activation, and the records of
// old deploys are removed by IDeployCleanup.
public interface ILobbyRegistry : IGrainWithGuidKey
{
    // Returns a new code that no other registered lobby holds.
    Task<string> Register(Guid serverId, Guid sessionId);

    // Register for a lobby created by creatorId: the code of the presence of the creator (HoldPresence) when no other
    // lobby holds it, so the room keeps the code its invites carry; a new code otherwise.
    Task<string> RegisterFor(Guid serverId, Guid sessionId, Guid creatorId);

    Task<LobbyRegistryEntry?> Find(string code);

    // The code of the presence of the user (LobbyPresence): the one it holds already, taken over by holderId, or a new one.
    Task<string> HoldPresence(Guid ownerId, Guid holderId);

    // The holder is gone: the code is no longer the owner's. A lobby that holds it keeps it until its own release. The
    // release of a holder the presence was taken over from changes nothing.
    Task ReleasePresence(string code, Guid holderId);

    // The presence of the code, null when no user holds it outside a lobby.
    Task<LobbyPresence?> FindPresence(string code);

    // The lobby has started its match: the code stays taken (it is never given to a new lobby) until it is
    // released, the entry gets the match session.
    Task MarkStarted(string code, Guid sessionId, Guid matchSessionId);

    // The match of a lobby has returned its code to a new lobby of the same server (LobbyOptions.ReturnsAfterMatch): the
    // entry gets that session and loses the match - a join by the code leads to the new lobby, which releases it.
    Task MarkReturned(string code, Guid sessionId, Guid returnSessionId);

    // The session is passed to keep a late release from removing a code that already belongs to another lobby.
    // A started lobby releases its code with the same (lobby) session id when the match is closed.
    Task Release(string code, Guid sessionId);

    // What the lobby of the code (or its match) shows in the list of open lobbies. Reported by the game server
    // of the lobby, in order with the calls above for the same code (ILobbyCodeLeases). The session is the lobby
    // session that holds the code, for its match too.
    Task UpdateListing(string code, Guid sessionId, LobbyListing listing);

    // The current open lobbies; the changes are pushed on OpenLobbiesChannelId(deploy id).
    Task<OpenLobbies> GetOpenLobbies();
}

public class LobbyRegistry : Grain, ILobbyRegistry
{
    public LobbyRegistry(
        [State] State<LobbyRegistryState> state,
        IMessaging messaging,
        ILogger<LobbyRegistry> logger)
    {
        _state = state;
        _messaging = messaging;
        _logger = logger;
    }

    private readonly State<LobbyRegistryState> _state;
    private readonly IMessaging _messaging;
    private readonly ILogger<LobbyRegistry> _logger;

    // How often the servers of the listed lobbies are checked in the discovery of the deploy.
    public static readonly TimeSpan ListedServersCheckInterval = TimeSpan.FromSeconds(5);

    // A server that stops without releasing its lobbies (a crash) changes no entry, so nothing would advance the
    // version and the watchers would keep its lobbies. Kept alive: a deactivated registry would miss the crash.
    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        this.RegisterGrainTimer(
            CheckListedServers,
            new GrainTimerCreationOptions(ListedServersCheckInterval, ListedServersCheckInterval) { KeepAlive = true });

        return Task.CompletedTask;
    }

    public Task<string> Register(Guid serverId, Guid sessionId)
    {
        return RegisterFor(serverId, sessionId, Guid.Empty);
    }

    public async Task<string> RegisterFor(Guid serverId, Guid sessionId, Guid creatorId)
    {
        var code = string.Empty;

        await _state.Write(state => {
            var presence = creatorId == Guid.Empty ? null : state.FindPresenceOf(creatorId);

            // A presence code already held by a lobby (a room of the code left by its owner, still played by the
            // others): the new room gets its own code, the old one keeps the presence code.
            code = presence != null && state.Entries.ContainsKey(presence) == false
                ? presence
                : LobbyCodeGenerator.GenerateUnique(state.IsTaken);

            state.Add(code, new LobbyRegistryEntry
            {
                ServerId = serverId,
                SessionId = sessionId
            });
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} registered for session {SessionId} on server {ServerId}",
            code,
            sessionId,
            serverId);

        return code;
    }

    public async Task<LobbyRegistryEntry?> Find(string code)
    {
        var state = await _state.ReadValue();
        return state.Entries.GetValueOrDefault(code);
    }

    public async Task<string> HoldPresence(Guid ownerId, Guid holderId)
    {
        if (ownerId == Guid.Empty || holderId == Guid.Empty)
            throw new ArgumentException($"A presence needs an owner and a holder: {ownerId}, {holderId}");

        var code = string.Empty;

        await _state.Write(state => {
            var held = state.FindPresenceOf(ownerId);

            if (held != null)
            {
                code = held;
                state.Presences[held].TakeOver(holderId);
                return;
            }

            code = LobbyCodeGenerator.GenerateUnique(state.IsTaken);
            state.AddPresence(code, new LobbyPresence { OwnerId = ownerId });
            state.Presences[code].TakeOver(holderId);
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} is the presence of user {UserId}, holder {HolderId}",
            code,
            ownerId,
            holderId);

        return code;
    }

    public async Task ReleasePresence(string code, Guid holderId)
    {
        var state = await _state.ReadValue();

        if (state.Presences.TryGetValue(code, out var presence) == false || presence.HolderId != holderId)
        {
            _logger.LogInformation("[LobbyRegistry] Presence {Code} is not held by {HolderId} any more: kept", code, holderId);
            return;
        }

        await _state.Write(value => value.RemovePresence(code));

        _logger.LogInformation("[LobbyRegistry] Presence {Code} of user {UserId} released", code, presence.OwnerId);
    }

    public async Task<LobbyPresence?> FindPresence(string code)
    {
        var state = await _state.ReadValue();
        return state.Presences.GetValueOrDefault(code);
    }

    public async Task MarkStarted(string code, Guid sessionId, Guid matchSessionId)
    {
        if (matchSessionId == Guid.Empty)
            throw new ArgumentException("The match session of a started lobby is empty", nameof(matchSessionId));

        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        if (entry.MatchSessionId != Guid.Empty)
        {
            throw new InvalidOperationException(
                $"Lobby code {code} is already marked as started with match {entry.MatchSessionId}");
        }

        await _state.Write(value => value.Entries[code].MarkStarted(matchSessionId));

        _logger.LogInformation("[LobbyRegistry] Code {Code} of session {SessionId} is held for match {MatchSessionId}",
            code,
            sessionId,
            matchSessionId);
    }

    public async Task MarkReturned(string code, Guid sessionId, Guid returnSessionId)
    {
        if (returnSessionId == Guid.Empty)
            throw new ArgumentException("The returned lobby session of a code is empty", nameof(returnSessionId));

        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        // The listing was of the match: the new lobby reports itself.
        var wasListed = entry.Listing.IsListed;

        await _state.Write(value => {
            value.Remove(code);

            value.Add(code, new LobbyRegistryEntry
            {
                ServerId = entry.ServerId,
                SessionId = returnSessionId
            });

            if (wasListed == true)
                value.AdvanceListingVersion();
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} of session {SessionId} is returned to session {ReturnSessionId}",
            code,
            sessionId,
            returnSessionId);

        if (wasListed == true)
            await PublishOpenLobbies();
    }

    public async Task Release(string code, Guid sessionId)
    {
        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        var wasListed = entry.Listing.IsListed;

        await _state.Write(value => {
            value.Remove(code);

            if (wasListed == true)
                value.AdvanceListingVersion();
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} released by session {SessionId}", code, sessionId);

        if (wasListed == true)
            await PublishOpenLobbies();
    }

    public async Task UpdateListing(string code, Guid sessionId, LobbyListing listing)
    {
        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        // Only a change of the list itself is pushed: the players of a closed lobby come and go unseen.
        var isListChanged = entry.Listing.IsListed == true || listing.IsListed == true;

        await _state.Write(value => {
            value.Entries[code].UpdateListing(listing);

            if (isListChanged == true)
                value.AdvanceListingVersion();
        });

        if (isListChanged == true)
            await PublishOpenLobbies();
    }

    public Task<OpenLobbies> GetOpenLobbies()
    {
        return CreateOpenLobbies();
    }

    private async Task CheckListedServers(CancellationToken cancellation)
    {
        try
        {
            var state = await _state.ReadValue();
            var listedServers = state.Entries.Values
                                     .Where(entry => entry.Listing.IsListed)
                                     .Select(entry => entry.ServerId)
                                     .ToHashSet();

            if (listedServers.Count == 0 && state.HiddenServers.Count == 0)
                return;

            var members = await GrainFactory.GetGrain<IServiceDiscoveryStorage>(this.GetPrimaryKey()).Get();
            var aliveSince = DateTime.UtcNow - ServiceDiscoveryStorage.StaleThreshold;
            var goneServers = listedServers.Where(server => IsAlive(members, server, aliveSince) == false).ToHashSet();

            if (goneServers.SetEquals(state.HiddenServers))
                return;

            await _state.Write(value => {
                value.HideServers(goneServers);
                value.AdvanceListingVersion();
            });

            _logger.LogInformation("[LobbyRegistry] Servers gone from the list of open lobbies: {Servers}",
                string.Join(", ", goneServers));

            await PublishOpenLobbies();
        }
        catch (Exception e)
        {
            // The next tick repeats the check.
            _logger.LogWarning(e, "[LobbyRegistry] Check of the servers of the listed lobbies failed");
        }
    }

    private async Task PublishOpenLobbies()
    {
        var lobbies = await CreateOpenLobbies();

        await _messaging.PublishChannel(new OpenLobbiesChannelId(this.GetPrimaryKey()), lobbies);
    }

    private async Task<OpenLobbies> CreateOpenLobbies()
    {
        var state = await _state.ReadValue();

        // The entries of a game server that stopped without releasing them (a crash) stay until the end of the
        // deploy: a lobby is listed only while its server is alive in the discovery of the deploy.
        var members = await GrainFactory.GetGrain<IServiceDiscoveryStorage>(this.GetPrimaryKey()).Get();
        var aliveSince = DateTime.UtcNow - ServiceDiscoveryStorage.StaleThreshold;

        var lobbies = new OpenLobbies
        {
            Version = state.ListingVersion
        };

        foreach (var (code, entry) in state.Entries)
        {
            if (entry.Listing.IsListed == false)
                continue;

            if (IsAlive(members, entry.ServerId, aliveSince) == false)
                continue;

            lobbies.Entries.Add(new OpenLobby
            {
                Code = code,
                ServerId = entry.ServerId,
                Listing = entry.Listing
            });
        }

        return lobbies;
    }

    private static bool IsAlive(Dictionary<Guid, IServiceOverview> members, Guid serverId, DateTime aliveSince)
    {
        return members.TryGetValue(serverId, out var server) && server.UpdateTime >= aliveSince;
    }
}
