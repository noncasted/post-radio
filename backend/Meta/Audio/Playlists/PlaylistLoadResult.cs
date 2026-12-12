namespace Meta.Audio;

public sealed class PlaylistLoadResult
{
    private readonly Dictionary<long, (string Author, string Title)> _songs = [];
    private readonly Dictionary<Guid, (string Name, HashSet<long> Songs)> _playlists = [];

    public int Count => _songs.Count;
    public IEnumerable<(string Name, IEnumerable<(string Author, string Title)> Tracks)> Playlists =>
        _playlists.Values.Select(p => (p.Name, p.Songs.Select(id => _songs[id])));

    internal void Add(long songId, Guid playlistId, string name, string author, string title)
    {
        _songs.TryAdd(songId, (author, title));
        if (!_playlists.TryGetValue(playlistId, out var group))
        {
            group = (name, []);
            _playlists.Add(playlistId, group);
        }

        group.Songs.Add(songId);
    }
}
