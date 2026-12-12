using System.Net;
using System.Text.Json;
using FluentAssertions;
using Meta.Audio;
using Meta.Telegram;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests.Meta.Telegram;

public class TelegramAnnouncementsTests
{
    [Theory]
    [InlineData(1, "1 трек", "1 новый фон")]
    [InlineData(12, "12 треков", "12 новых фонов")]
    [InlineData(23, "23 трека", "23 новых фона")]
    public async Task Publish_Batch_SendsOneChannelPostPerOperation(int count, string songs, string images)
    {
        var handler = new TelegramHandler();
        using var announcements = Create(handler);

        await announcements.SongsAdded(Batch(count));
        await announcements.ImagesAdded(count);

        handler.Posts.Should().HaveCount(2);
        handler.Posts[0].GetProperty("text").GetString().Should().Contain(songs);
        handler.Posts[1].GetProperty("text").GetString().Should().Contain(images);
        foreach (var post in handler.Posts)
        {
            post.GetProperty("chat_id").GetString().Should().Be("@posttradio");
            post.GetProperty("text").GetString().Should().Contain("https://post-radio.ru/");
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
        await announcements.ImagesAdded(count);
        handler.Posts.Should().BeEmpty();
    }

    [Fact]
    public async Task Publish_NetworkFailure_DoesNotFailOperationOrRetry()
    {
        var handler = new TelegramHandler(fail: true);
        using var announcements = Create(handler);
        await announcements.ImagesAdded(2);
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
        posts.Should().OnlyContain(post => post.Length <= 4096 && post.Contains("<b>A &amp; B</b>"));
        for (var id = 0; id < 60; id++)
            string.Join("\n", posts).Should().Contain($"&lt;track-{id}&gt;", Exactly.Once());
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
        public List<JsonElement> Posts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri!.AbsoluteUri.Should().Be("https://api.telegram.org/bottest/sendMessage");
            Posts.Add(JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken)));
            if (fail)
                throw new HttpRequestException();

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
