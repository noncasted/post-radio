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
        result.RecordMembership(second, 7);
        result.RecordMembership(second, 7);
        result.RecordMembership(second, 99);
        for (var id = 8; id < 12; id++)
            result.Created(second, id);

        await announcements.SongsAdded(result);

        handler.Posts.Single().GetProperty("text").GetString().Should()
            .Contain("12 треков").And.Contain("Русский пост-панк — 8 треков")
            .And.Contain("Холодная волна — 5 треков").And.Contain("один раз");
    }

    private static PlaylistFetchResult Batch(int count)
    {
        var result = new PlaylistFetchResult();
        var playlist = new PlaylistData { Id = Guid.NewGuid(), Name = "Русский пост-панк", Url = "" };
        for (var id = 0; id < count; id++)
            result.Created(playlist, id);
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
