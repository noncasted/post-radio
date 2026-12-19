using System.Net;
using System.Text.Json;
using FluentAssertions;
using Meta.Audio;
using Meta.Telegram;
using NSubstitute;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests.Meta.Telegram;

public class TelegramAnnouncementsTests
{
    [Theory]
    [InlineData(1, 1, "1 трек", "1 новый фон")]
    [InlineData(12, 5, "12 треков", "5 новых фонов")]
    [InlineData(23, 3, "23 трека", "3 новых фона")]
    public async Task Publish_Batch_SendsOneChannelPostPerOperation(int count, int imageCount, string songs, string images)
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler);

        await announcements.SongsAdded(Batch(count));
        await announcements.ImagesAdded(Keys(imageCount), Photo);

        handler.Posts.Should().ContainSingle();
        handler.Posts[0].GetProperty("text").GetString().Should().StartWith($"Добавили в коллекцию {songs}.\n\n");
        handler.Albums.Single().Caption.Should().Be($"Добавили на Post Radio {images}.");
        foreach (var post in handler.Posts)
        {
            post.GetProperty("chat_id").GetString().Should().Be("@posttradio");
            post.GetProperty("disable_notification").GetBoolean().Should().BeTrue();
            post.GetProperty("text").GetString().Should().NotContain("Слушать радио").And.NotContain("post-radio.ru");
        }
    }

    [Theory]
    [InlineData("test", 0)]
    [InlineData("", 3)]
    public async Task Publish_EmptyBatchOrMissingToken_SkipsRequest(string token, int count)
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler, token);
        await announcements.SongsAdded(Batch(count));
        await announcements.ImagesAdded(Keys(count), Photo);
        handler.Posts.Should().BeEmpty();
        handler.Albums.Should().BeEmpty();
    }

    [Fact]
    public async Task Publish_NetworkFailure_DoesNotFailOperationOrRetry()
    {
        var handler = new TelegramHandler(fail: true);
        using var announcements = Create(handler);
        await announcements.SongsAdded(Batch(2));
        handler.Posts.Should().ContainSingle();
    }

    [Fact]
    public async Task SongsAdded_SharedTracks_CountsUniqueSongsAndListsEachPlaylist()
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler);
        var result = Batch(8);
        var second = new PlaylistData { Id = Guid.NewGuid(), Name = "Холодная волна", Url = "" };
        result.Add(7, second.Id, second.Name, "Автор", "Песня 7");
        result.Add(7, second.Id, second.Name, "Автор", "Песня 7");
        for (var id = 8; id < 12; id++)
            result.Add(id, second.Id, second.Name, "Группа", $"Трек {id}");

        await announcements.SongsAdded(result);

        handler.Posts.Single().GetProperty("text").GetString().Should()
            .Contain("12 треков").And.Contain("<b>Русский пост-панк</b>\nАвтор — Песня 0")
            .And.Contain("<b>Холодная волна</b>\nАвтор — Песня 7")
            .And.Contain("Автор — Песня 7", Exactly.Twice()).And.Contain("Группа — Трек 11");
    }

    [Fact]
    public async Task SongsAdded_LongList_RepeatsHeadingAndEscapesMetadata()
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler);
        var result = new PlaylistLoadResult();
        var playlistId = Guid.NewGuid();
        for (var id = 0; id < 60; id++)
            result.Add(id, playlistId, "A & B", "", $"<track-{id}> " + new string('x', 65));

        await announcements.SongsAdded(result);

        var posts = handler.Posts.Select(post => post.GetProperty("text").GetString()!).ToArray();
        posts.Length.Should().BeGreaterThan(1);
        posts.Skip(1).Should().OnlyContain(post => post.StartsWith("Продолжение подборки\n\n"));
        posts.Should().OnlyContain(post => post.Length <= 4096 && post.Contains("<b>A &amp; B</b>"));
        for (var id = 0; id < 60; id++)
            string.Join("\n", posts).Should().Contain($"&lt;track-{id}&gt;", Exactly.Once());
    }

    private static IEnumerable<string> Keys(int count) => Enumerable.Range(1, count).Select(i => i.ToString());

    private static Task<byte[]> Photo(string key) => Task.FromResult<byte[]>([byte.Parse(key)]);

    [Fact]
    public async Task ImagesAdded_SeventeenPhotos_SendsTwoAlbumsAndOneSinglePhoto()
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler);

        var failed = await announcements.ImagesAdded(Keys(17).Prepend("broken"), Photo);

        failed.Should().Be(1);
        handler.Albums.Select(a => a.Method).Should().Equal("sendMediaGroup", "sendMediaGroup", "sendPhoto");
        handler.Albums.Select(a => a.Files.Length).Should().Equal(8, 8, 1);
        handler.Albums.SelectMany(a => a.Files).Should().Equal(Enumerable.Range(1, 17).Select(i => (byte)i));
        handler.Albums.Select(a => a.Caption).Should().Equal("", "", "Добавили на Post Radio 18 новых фонов.");
    }

    [Fact]
    public async Task ImagesAdded_FullAlbumsAndFailedPreview_CaptionsOnlyLastAlbumWithUploadTotal()
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler);

        var failed = await announcements.ImagesAdded(Keys(16).Append("broken"), Photo);

        failed.Should().Be(1);
        handler.Albums.Select(a => a.Caption).Should().Equal("", "Добавили на Post Radio 17 новых фонов.");
    }

    [Fact]
    public async Task Import_YouTubeAndSoundCloud_PublishesOneGroupedMessage()
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler);
        var id = Guid.NewGuid();
        var playlists = Substitute.For<IPlaylistsCollection>();
        playlists.TryGetValue(id, out Arg.Any<PlaylistState>()).Returns(call => {
            call[1] = new PlaylistState { Name = "Alternative" };
            return true;
        });
        using var imports = new ImportAnnouncements(playlists, announcements);
        imports.Enqueue(new SongImportResult(1, "A", "One", 70000, true, SongAudioSource.YouTube, "url", true, [id]));
        imports.Enqueue(new SongImportResult(2, "B", "Two", 80000, true, SongAudioSource.SoundCloud, "", true, [id]));
        imports.Enqueue(new SongImportResult(3, "C", "Old", 90000, true, SongAudioSource.YouTube, "url", true, []));

        await imports.Flush();
        await imports.Flush();

        handler.Posts.Single().GetProperty("text").GetString().Should()
            .Contain("<b>Alternative</b>\nA — One\nB — Two").And.NotContain("Old");
    }

    private static PlaylistLoadResult Batch(int count)
    {
        var result = new PlaylistLoadResult();
        var playlist = new PlaylistData { Id = Guid.NewGuid(), Name = "Русский пост-панк", Url = "" };
        for (var id = 0; id < count; id++)
            result.Add(id, playlist.Id, playlist.Name, "Автор", $"Песня {id}");
        return result;
    }

    private static TelegramAnnouncements Create(TelegramHandler handler, string token = "test") =>
        new(new HttpClient(handler), new ConfigurationManager { ["Telegram:BotToken"] = token },
            NullLogger<TelegramAnnouncements>.Instance);

    private sealed class TelegramHandler(bool fail = false) : HttpMessageHandler
    {
        public List<(string Method, string Caption, byte[] Files)> Albums { get; } = [];
        public List<JsonElement> Posts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Method.Should().Be(HttpMethod.Post);
            if (request.Content is MultipartFormDataContent form)
            {
                var parts = form.ToDictionary(p => p.Headers.ContentDisposition!.Name!.Trim('"'));
                (await parts["chat_id"].ReadAsStringAsync(cancellationToken)).Should().Be("@posttradio");
                (await parts["disable_notification"].ReadAsStringAsync(cancellationToken)).Should().Be("true");
                var names = new List<string>();
                string caption;
                if (parts.TryGetValue("media", out var media))
                {
                    var items = JsonSerializer.Deserialize<JsonElement[]>(await media.ReadAsStringAsync(cancellationToken))!;
                    caption = items[0].GetProperty("caption").GetString()!;
                    items.Skip(1).Should().OnlyContain(item => item.GetProperty("caption").GetString() == "");
                    foreach (var item in items)
                    {
                        item.GetProperty("type").GetString().Should().Be("photo");
                        names.Add(item.GetProperty("media").GetString()!["attach://".Length..]);
                    }
                }
                else
                {
                    caption = await parts["caption"].ReadAsStringAsync(cancellationToken);
                    names.Add("photo");
                }

                var files = new List<byte>();
                foreach (var name in names)
                    files.AddRange(await parts[name].ReadAsByteArrayAsync(cancellationToken));
                Albums.Add((request.RequestUri!.Segments.Last(), caption, files.ToArray()));
            }
            else
            {
                request.RequestUri!.AbsoluteUri.Should().Be("https://api.telegram.org/bottest/sendMessage");
                Posts.Add(JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken)));
            }
            if (fail)
                throw new HttpRequestException();

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
