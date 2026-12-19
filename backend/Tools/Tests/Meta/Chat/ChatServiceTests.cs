using Cluster.Configs;
using Common.Extensions;
using FluentAssertions;
using Infrastructure;
using Meta.Chat;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using NSubstitute;
using Tests.Fixtures;
using Xunit;

namespace Tests.Meta.Chat;

public class ChatServiceTests
{
    [Theory]
    [InlineData("Ведущий", true)]
    [InlineData("Слушатель", false)]
    [InlineData("\u200b", false)]
    [InlineData("example.com", false)]
    [InlineData("Имя\nФамилия", false)]
    public void IsValidAdminName_ValidatesNickname(string name, bool expected) =>
        ChatService.IsValidAdminName(name).Should().Be(expected);

    [Fact]
    public async Task SendGuest_RejectsAdminImitationsAndMasksOldGuestNames()
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = new DatabaseFixture();
        var storage = await CreateStorage(database);
        using var feed = new ChatFeed(storage, Substitute.For<IMessaging>(), NullLogger<ChatFeed>.Instance);
        var config = Substitute.For<IFrontendConfig>();
        var options = new FrontendOptions();
        options.SetAdminName("Ведущий");
        config.Value.Returns(options);
        var chat = new ChatService(storage, feed, new ChatCooldown(), config);

        const string imitation = "\u0391дмин";
        string[] reserved = [imitation, "Админ", "Aдмин", "Аdmin", "SuperADMIN", "αдМиН", "Ａｄｍｉｎ",
            "𝐀дмин", "Ад\u0301ми\u200bн", "Ａ д M и H", "Adміn", "\u202eнимдА", "Веду\u0301щий"];
        foreach (var name in reserved)
        {
            var status = await chat.SendGuest("ip", "id", name, "Текст", token);
            status.Should().Be(ChatSendStatus.Invalid, "ник {0} зарезервирован", name);
        }

        (await chat.SendGuest("ip", "id", "Αлексей", "Текст", token)).Should().Be(ChatSendStatus.Sent);
        await storage.Append(imitation, "История", false, "old", null, token);
        options.SetAdminName(null);
        (await chat.SendAdmin("Эфир", token)).Should().Be(ChatSendStatus.Sent);

        var messages = (await storage.ReadSnapshot(null, token)).Page.Messages;
        messages.Select(m => m.Name).Should().Equal("Αлексей", ChatService.GuestName, "Админ");
        messages[1].ClientId.Should().Be("old");
        messages[1].IsAdmin.Should().BeFalse();
        messages[1].Text.Should().Be("История");
        (await storage.ReadListenerActivity("old", token))!.LatestName.Should().Be(ChatService.GuestName);
    }

    [Fact]
    public async Task SendAdmin_UsesCurrentNicknameWithoutGuestCooldown()
    {
        await using var database = new DatabaseFixture();
        var storage = await CreateStorage(database);
        using var feed = new ChatFeed(storage, Substitute.For<IMessaging>(), NullLogger<ChatFeed>.Instance);
        var config = Substitute.For<IFrontendConfig>();
        var options = JsonConvert.DeserializeObject<FrontendOptions>("{}")!;
        config.Value.Returns(options);
        var chat = new ChatService(storage, feed, new ChatCooldown(), config);

        (await chat.SendAdmin("Первое", default)).Should().Be(ChatSendStatus.Sent);
        options.SetAdminName("  Ведущий  ");
        config.Value.Returns(JsonConvert.DeserializeObject<FrontendOptions>(JsonConvert.SerializeObject(options))!);
        (await chat.SendAdmin("Второе", default)).Should().Be(ChatSendStatus.Sent);
        (await chat.SendAdmin("Третье", default)).Should().Be(ChatSendStatus.Sent);
        (await chat.SendGuest("ip", null, "ве ДУ\u200bщий", "Текст", default)).Should().Be(ChatSendStatus.Invalid);
        (await chat.SendGuest("ip", null, null, "Текст", default)).Should().Be(ChatSendStatus.Sent);
        (await chat.SendGuest("ip", null, null, "Ещё", default)).Should().Be(ChatSendStatus.RateLimited);

        var messages = (await storage.ReadSnapshot(null, default)).Page.Messages;
        messages.Where(m => m.IsAdmin).Select(m => m.Name).Should().Equal("Админ", "Ведущий", "Ведущий");
        options.SetAdminName(" ");
        options.AdminName.Should().Be("Админ");
    }

    private static async Task<ChatStorage> CreateStorage(DatabaseFixture database)
    {
        await database.InitializeAsync();
        await using var connection = await database.DataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await ChatTable.Create(connection);

        var source = Substitute.For<IDbSource>();
        source.Value.Returns(database.DataSource);
        return new ChatStorage(source);
    }
}
