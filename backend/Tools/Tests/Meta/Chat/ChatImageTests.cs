using System.Net;
using System.Net.Http.Json;
using Cluster.Configs;
using Cluster.Deploy;
using Cluster.Monitoring.Online;
using Common.Extensions;
using FluentAssertions;
using Infrastructure;
using Meta.Chat;
using Meta.Chat.Moderation;
using MetaGateway.Chat;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Tests.Fixtures;
using Xunit;

namespace Tests.Meta.Chat;

public class ChatImageTests
{
    private static readonly byte[] AnimatedGif = Convert.FromBase64String(
        "R0lGODlhAQABAIAAAAAAAP///yH/C05FVFNDQVBFMi4wAwEAAAAh+QQACgAAACwAAAAAAQABAAACAkQBACH5BAAKAAAALAAAAAABAAEAAAICTAEAOw==");
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    [Fact]
    public void FromBytes_RejectsUnsupportedTruncatedAndOversizedFiles()
    {
        ChatImage.FromBytes([]).Should().BeNull();
        ChatImage.FromBytes("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()).Should().BeNull();
        ChatImage.FromBytes(AnimatedGif[..^1]).Should().BeNull();
        ChatImage.FromBytes(Png[..^12]).Should().BeNull();
        var oversized = new byte[ChatImage.MaxBytes + 1];
        AnimatedGif.CopyTo(oversized, 0);
        oversized[^1] = 0x3b;
        ChatImage.FromBytes(oversized).Should().BeNull();
    }

    [Fact]
    public async Task SendAdmin_OnlyConsoleCanAttachImages_DeletionRemovesFile()
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = new DatabaseFixture();
        await database.InitializeAsync();
        await using (var connection = await database.DataSource.OpenConnectionAsync(token))
        {
            await ChatTable.Create(connection);
            await ChatTable.Create(connection);
        }

        var source = Substitute.For<IDbSource>();
        source.Value.Returns(database.DataSource);
        var storage = new ChatStorage(source);
        using var feed = new ChatFeed(storage, Substitute.For<IMessaging>(), NullLogger<ChatFeed>.Instance);
        var config = Substitute.For<IFrontendConfig>();
        config.Value.Returns(new FrontendOptions());
        var chat = new ChatService(storage, feed, new ChatCooldown(), config);

        var builder = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0"]);
        builder.Services.AddSingleton(storage);
        builder.Services.AddSingleton(chat);
        builder.Services.AddSingleton(feed);
        builder.Services.AddSingleton(Substitute.For<IDeploymentState<OnlineStatsLiveData>>());
        await using var app = builder.Build();
        app.MapChatEndpoints();
        await app.StartAsync(token);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/api/radio/chat/") };

        var forged = new { text = "Текст", isAdmin = true, image = Png };
        (await client.PostAsJsonAsync("messages", forged, token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("messages", new { text = "Текст" }, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await chat.SendAdmin(" ", token)).Should().Be(ChatSendStatus.Invalid);
        (await chat.SendAdmin(null, token, ChatImage.FromBytes(AnimatedGif))).Should().Be(ChatSendStatus.Sent);
        (await chat.SendAdmin("example.com", token, ChatImage.FromBytes(Png))).Should().Be(ChatSendStatus.LinkBlocked);
        (await chat.SendAdmin(" Фото ", token, ChatImage.FromBytes(Png))).Should().Be(ChatSendStatus.Sent);

        var snapshot = await storage.ReadSnapshot(null, token);
        var messages = snapshot.Page.Messages;
        messages.Select(m => m.HasImage).Should().Equal(false, true, true);
        messages.Select(m => m.Text).Should().Equal("Текст", "", "Фото");
        var gifId = messages[1].Id;
        (await storage.ReadBefore(messages[2].Id, token)).Messages.Last().HasImage.Should().BeTrue();
        (await storage.ReadAfter(gifId, token)).Messages.Single().HasImage.Should().BeTrue();
        var claims = await new ChatModerationQueue(source).Claim(snapshot.Page.LastId, token);
        claims.Select(c => c.Message.Text).Should().BeEquivalentTo(["Текст", "Фото"]);

        var gifPath = $"messages/{gifId}/image";
        using var response = await client.GetAsync(gifPath, token);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/gif");
        (await response.Content.ReadAsByteArrayAsync(token)).Should().Equal(AnimatedGif);
        (await client.GetByteArrayAsync($"messages/{messages[2].Id}/image", token)).Should().Equal(Png);
        (await client.GetAsync($"messages/{messages[0].Id}/image", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsync(gifPath, new ByteArrayContent(Png), token)).StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);

        await chat.DeleteMessage(gifId, token);
        (await client.GetAsync(gifPath, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await storage.ReadSnapshot(snapshot.RemovalVersion, token)).RemovedIds.Should().Equal(gifId);
    }
}
