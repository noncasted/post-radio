using Game.Session;

namespace Game.Lobbies;

// A match that is already running when it gets its code (ILobbySessions.CreateRunning): a player alone in a run of its
// own (a solo run watched by friends) publishes it under the code of its presence, and the others enter it late
// (RunningMatchEntry, when ILobbyEntryPolicy lets them). Implemented by the game; the default refuses.
public interface IRunningMatchFactory
{
    // A private match on this server with a place reserved for the owner, who hosts it. lobbySessionId: the lobby that
    // holds the code until it passes to the match (closed right after).
    ISession Create(Guid lobbySessionId, Guid ownerId);
}

public static class RunningMatchFactory
{
    // A game without running matches published by a code.
    public sealed class None : IRunningMatchFactory
    {
        public ISession Create(Guid lobbySessionId, Guid ownerId)
        {
            throw new InvalidOperationException("This game publishes no running match by a code");
        }
    }
}
