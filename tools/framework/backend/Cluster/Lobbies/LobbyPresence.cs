using Newtonsoft.Json;

namespace Cluster.Lobbies;

// A code held by a user outside any lobby: the presence of the user on a platform that shows a joinable room for every
// player (CrazyGames). The holder is the connection that asked for it last (a meta socket): a newer one takes the code
// over, the release of an older one changes nothing. A lobby the owner creates takes this code (ILobbyRegistry.RegisterFor)
// and gives it back when it is released, so an invite already sent keeps leading to the owner.
[GenerateSerializer]
public class LobbyPresence
{
    [Id(0)] public Guid OwnerId { get; init; }
    [Id(1)] [JsonProperty] public Guid HolderId { get; private set; }

    public void TakeOver(Guid holderId)
    {
        HolderId = holderId;
    }
}
