using Infrastructure;

namespace Meta.Audio;

public interface IPlaylistFactory
{
    Task<Guid> Create(string url, string name);
    Task CreateYouTube();
}

public class PlaylistFactory : IPlaylistFactory
{
    public PlaylistFactory(IOrleans orleans)
    {
        _orleans = orleans;
    }

    private readonly IOrleans _orleans;

    public Task CreateYouTube() =>
        _orleans.GetGrain<IPlaylist>(YouTubePlaylist.Id).SetName(YouTubePlaylist.Name);

    public async Task<Guid> Create(string url, string name)
    {
        var id = Guid.NewGuid();
        var grain = _orleans.GetGrain<IPlaylist>(id);

        await grain.Setup(url);
        await grain.SetName(name);

        return id;
    }
}
