namespace Meta.Audio;

public sealed class PlaylistFetchResult
{
    private readonly HashSet<long> _created = [];
    private readonly Dictionary<Guid, (string Name, HashSet<long> Songs)> _playlists = [];

    public int Count => _created.Count;
    public IEnumerable<(string Name, int Count)> Playlists =>
        _playlists.Values.Select(p => (p.Name, p.Songs.Count));

    internal void Created(PlaylistData playlist, long songId)
    {
        _created.Add(songId);
        RecordMembership(playlist, songId);
    }

    internal void RecordMembership(PlaylistData playlist, long songId)
    {
        if (!_created.Contains(songId))
            return;

        if (!_playlists.TryGetValue(playlist.Id, out var group))
        {
            group = (playlist.Name, []);
            _playlists.Add(playlist.Id, group);
        }

        group.Songs.Add(songId);
    }
}
