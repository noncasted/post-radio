using BlazorBlueprint.Components;
using Infrastructure;
using Meta.Audio;
using Microsoft.AspNetCore.Components;

namespace Console.Radio;

public partial class SongsList
{
    [Inject] private ToastService Toasts { get; init; } = null!;

    private readonly Dictionary<long, bool> _pendingYouTube = new();
    private readonly HashSet<long> _savingYouTube = new();
    private (long Id, bool Included, long[] RemovalOrder)? _youTubeAnchor;

    private bool IsInYouTube(long id, SongState state) =>
        _pendingYouTube.TryGetValue(id, out var included) ? included : state.Playlists.Contains(YouTubePlaylist.Id);

    private void ReconcileYouTube()
    {
        if (_pendingYouTube.Count == 0)
            return;

        var confirmed = _pendingYouTube.Keys.ToHashSet();
        foreach (var (id, state) in Source)
        {
            if (_pendingYouTube.TryGetValue(id, out var included) && state.Playlists.Contains(YouTubePlaylist.Id) != included)
                confirmed.Remove(id);
        }

        foreach (var id in confirmed)
            _pendingYouTube.Remove(id);
    }

    private (bool Included, long[] Ids) YouTubeChanges(int index, bool shift)
    {
        var (id, state) = _filtered[index];
        if (shift && _youTubeAnchor is { } anchor)
        {
            var start = _filtered.FindIndex(song => song.Key == anchor.Id);
            if (start >= 0)
                return (anchor.Included, ChangedIds(_filtered.GetRange(Math.Min(start, index), Math.Abs(start - index) + 1), anchor.Included));

            var end = Array.IndexOf(anchor.RemovalOrder, id);
            if (end >= 0)
            {
                start = Array.IndexOf(anchor.RemovalOrder, anchor.Id);
                var range = anchor.RemovalOrder[Math.Min(start, end)..(Math.Max(start, end) + 1)].ToHashSet();
                return (false, ChangedIds(_filtered.Where(song => range.Contains(song.Key)), false));
            }
        }

        var included = !IsInYouTube(id, state);
        _youTubeAnchor = (id, included, included ? [] : _filtered.Select(song => song.Key).ToArray());
        return (included, [id]);
    }

    private long[] ChangedIds(IEnumerable<KeyValuePair<long, SongState>> songs, bool included) =>
        songs.Where(song => !_savingYouTube.Contains(song.Key) && IsInYouTube(song.Key, song.Value) != included)
             .Select(song => song.Key).ToArray();

    private async Task ToggleYouTube(long id, bool shift)
    {
        var index = _filtered.FindIndex(song => song.Key == id);
        if (index < 0 || _savingYouTube.Contains(id))
            return;

        var (included, changes) = YouTubeChanges(index, shift);
        foreach (var songId in changes)
        {
            _pendingYouTube[songId] = included;
            _savingYouTube.Add(songId);
        }

        var failures = new List<Exception>();
        foreach (var batch in changes.Chunk(8))
            await Task.WhenAll(batch.Select(songId => SaveYouTube(songId, included, failures)));

        if (failures.Count > 0)
            Toasts.Error(failures[0].Message, $"Could not update {failures.Count} song(s) in the YouTube playlist");
    }

    private async Task SaveYouTube(long id, bool included, List<Exception> failures)
    {
        try
        {
            var song = Orleans.GetGrain<ISong>(id);
            if (included)
                await song.AddToPlaylist(YouTubePlaylist.Id);
            else
                await song.RemoveFromPlaylist(YouTubePlaylist.Id);
        }
        catch (Exception ex)
        {
            _pendingYouTube.Remove(id);
            if (_youTubeAnchor?.Id == id)
                _youTubeAnchor = null;
            failures.Add(ex);
        }
        finally
        {
            _savingYouTube.Remove(id);
        }
    }
}
