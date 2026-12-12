namespace Meta.Audio;

public sealed class PlaylistLoadResult
{
    private readonly HashSet<long> _loaded = [];
    private readonly Dictionary<Guid, (string Name, HashSet<long> Songs)> _playlists = [];

    public int Count => _loaded.Count;
    public IEnumerable<(string Name, int Count)> Playlists =>
        _playlists.Values.Select(p => (p.Name, p.Songs.Count));

    internal void Add(long songId, Guid playlistId, string name)
    {
        _loaded.Add(songId);
        if (!_playlists.TryGetValue(playlistId, out var group))
        {
            group = (name, []);
            _playlists.Add(playlistId, group);
        }

        group.Songs.Add(songId);
    }
}
