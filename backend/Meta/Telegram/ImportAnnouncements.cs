using System.Threading.Channels;
using Meta.Audio;
using Microsoft.Extensions.Hosting;

namespace Meta.Telegram;

public sealed class ImportAnnouncements(IPlaylistsCollection playlists, TelegramAnnouncements announcements)
    : BackgroundService
{
    private readonly Channel<SongImportResult> _queue = Channel.CreateUnbounded<SongImportResult>(
        new UnboundedChannelOptions { SingleReader = true });

    public void Enqueue(SongImportResult song)
    {
        if (song.AnnouncementPlaylists.Length > 0)
            _queue.Writer.TryWrite(song);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await _queue.Reader.WaitToReadAsync(stoppingToken))
        {
            // Консоль и sync-audio отправляют по одному файлу за запрос.
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            await Flush();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Writer.TryComplete();
        await base.StopAsync(cancellationToken);
        if (!cancellationToken.IsCancellationRequested)
            await Flush();
    }

    internal async Task Flush()
    {
        var batch = new PlaylistLoadResult();
        while (_queue.Reader.TryRead(out var song))
        {
            foreach (var id in song.AnnouncementPlaylists)
            {
                if (playlists.TryGetValue(id, out var playlist))
                    batch.Add(song.Id, id, playlist.Name, song.Author, song.Name);
            }
        }

        await announcements.SongsAdded(batch);
    }
}
