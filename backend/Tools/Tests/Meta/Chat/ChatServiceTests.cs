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
    public async Task SendAdmin_UsesCurrentNicknameWithoutGuestCooldown()
    {
        await using var database = new DatabaseFixture();
        await database.InitializeAsync();
        await using (var connection = await database.DataSource.OpenConnectionAsync())
            await ChatTable.Create(connection);

        var source = Substitute.For<IDbSource>();
        source.Value.Returns(database.DataSource);
        var storage = new ChatStorage(source);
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
}
