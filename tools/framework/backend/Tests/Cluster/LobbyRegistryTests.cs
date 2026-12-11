using Cluster.Discovery;
using Cluster.Lobbies;
using FluentAssertions;
using Framework.Tests.Fixtures;
using Shared;
using Xunit;

namespace Framework.Tests.Cluster;

// The registry grain itself: persistent state in the "cluster" table, one grain per deploy.
[Collection(nameof(OrleansIntegrationCollection))]
public class LobbyRegistryTests(OrleansTestClusterFixture fixture) : IntegrationTestBase<OrleansTestClusterFixture>(fixture)
{
    private const int MaxPlayers = 4;

    [Fact]
    public async Task Register_ReturnsValidCode_FindReturnsItsSession()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var serverId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        var code = await registry.Register(serverId, sessionId);
        var entry = await registry.Find(code);

        LobbyCode.IsValid(code).Should().BeTrue();
        entry.Should().NotBeNull();
        entry!.ServerId.Should().Be(serverId);
        entry.SessionId.Should().Be(sessionId);
    }

    [Fact]
    public async Task Register_ManyLobbies_AllCodesAreDifferent()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var codes = new HashSet<string>();

        for (var i = 0; i < 50; i++)
            codes.Add(await registry.Register(Guid.NewGuid(), Guid.NewGuid()));

        codes.Should().HaveCount(50);
    }

    // The presence of a user: a code of its own outside any lobby, the same one for the same user, taken over by the
    // newest holder.
    [Fact]
    public async Task HoldPresence_SameOwner_KeepsTheCode_NewHolderTakesItOver()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var ownerId = Guid.NewGuid();
        var firstHolder = Guid.NewGuid();
        var secondHolder = Guid.NewGuid();

        var code = await registry.HoldPresence(ownerId, firstHolder);
        var again = await registry.HoldPresence(ownerId, secondHolder);
        var other = await registry.HoldPresence(Guid.NewGuid(), Guid.NewGuid());

        LobbyCode.IsValid(code).Should().BeTrue();
        again.Should().Be(code);
        other.Should().NotBe(code);
        (await registry.Find(code)).Should().BeNull();

        var presence = await registry.FindPresence(code);
        presence!.OwnerId.Should().Be(ownerId);
        presence.HolderId.Should().Be(secondHolder);

        // The holder the code was taken over from releases nothing; the current one releases it.
        await registry.ReleasePresence(code, firstHolder);
        (await registry.FindPresence(code)).Should().NotBeNull();

        await registry.ReleasePresence(code, secondHolder);
        (await registry.FindPresence(code)).Should().BeNull();
    }

    // A lobby the owner creates takes the code of its presence; released, the code is the owner's presence again and
    // the next lobby of the owner takes it once more. A lobby of another user never gets it.
    [Fact]
    public async Task RegisterFor_OwnerWithPresence_TakesThePresenceCode_AndGivesItBack()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var ownerId = Guid.NewGuid();
        var code = await registry.HoldPresence(ownerId, Guid.NewGuid());
        var firstLobby = Guid.NewGuid();
        var secondLobby = Guid.NewGuid();

        (await registry.RegisterFor(Guid.NewGuid(), firstLobby, ownerId)).Should().Be(code);
        (await registry.Find(code))!.SessionId.Should().Be(firstLobby);
        (await registry.RegisterFor(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())).Should().NotBe(code);

        await registry.Release(code, firstLobby);

        (await registry.Find(code)).Should().BeNull();
        (await registry.FindPresence(code))!.OwnerId.Should().Be(ownerId);
        (await registry.RegisterFor(Guid.NewGuid(), secondLobby, ownerId)).Should().Be(code);
    }

    // The room of the presence code is still played by the others: a new room of the owner gets a new code.
    [Fact]
    public async Task RegisterFor_PresenceCodeHeldByALobby_GivesANewCode()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var ownerId = Guid.NewGuid();
        var code = await registry.HoldPresence(ownerId, Guid.NewGuid());
        var firstLobby = Guid.NewGuid();
        await registry.RegisterFor(Guid.NewGuid(), firstLobby, ownerId);

        var next = await registry.RegisterFor(Guid.NewGuid(), Guid.NewGuid(), ownerId);

        next.Should().NotBe(code);
        (await registry.Find(code))!.SessionId.Should().Be(firstLobby);
    }

    // The presence ends while its lobby lives: the lobby keeps the code until its own release, then it is free.
    [Fact]
    public async Task ReleasePresence_WithALobby_LobbyKeepsTheCode()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var ownerId = Guid.NewGuid();
        var holderId = Guid.NewGuid();
        var lobby = Guid.NewGuid();
        var code = await registry.HoldPresence(ownerId, holderId);
        await registry.RegisterFor(Guid.NewGuid(), lobby, ownerId);

        await registry.ReleasePresence(code, holderId);

        (await registry.Find(code))!.SessionId.Should().Be(lobby);
        (await registry.FindPresence(code)).Should().BeNull();

        await registry.Release(code, lobby);
        (await registry.Find(code)).Should().BeNull();
    }

    [Fact]
    public async Task Find_UnknownCode_ReturnsNull()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var code = await registry.Register(Guid.NewGuid(), Guid.NewGuid());
        var unknown = code == "ZZZZZZ" ? "YYYYYY" : "ZZZZZZ";

        (await registry.Find(unknown)).Should().BeNull();
    }

    [Fact]
    public async Task Release_RemovesCode_OtherCodesStay()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var firstSession = Guid.NewGuid();
        var secondSession = Guid.NewGuid();

        var first = await registry.Register(Guid.NewGuid(), firstSession);
        var second = await registry.Register(Guid.NewGuid(), secondSession);

        await registry.Release(first, firstSession);

        (await registry.Find(first)).Should().BeNull();
        (await registry.Find(second))!.SessionId.Should().Be(secondSession);
    }

    [Fact]
    public async Task Release_ByAnotherSession_ThrowsAndKeepsCode()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var sessionId = Guid.NewGuid();
        var code = await registry.Register(Guid.NewGuid(), sessionId);

        var release = () => registry.Release(code, Guid.NewGuid());

        await release.Should().ThrowAsync<Exception>();
        (await registry.Find(code))!.SessionId.Should().Be(sessionId);
    }

    [Fact]
    public async Task MarkStarted_EntryGetsTheMatch_CodeStaysTakenUntilRelease()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var serverId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var matchId = Guid.NewGuid();

        var code = await registry.Register(serverId, sessionId);
        (await registry.Find(code))!.MatchSessionId.Should().Be(Guid.Empty);

        await registry.MarkStarted(code, sessionId, matchId);

        var entry = await registry.Find(code);

        entry.Should().NotBeNull();
        entry!.ServerId.Should().Be(serverId);
        entry.SessionId.Should().Be(sessionId);
        entry.MatchSessionId.Should().Be(matchId);

        await registry.Release(code, sessionId);

        (await registry.Find(code)).Should().BeNull();
    }

    [Fact]
    public async Task MarkStarted_ByAnotherSessionOrTwiceOrUnknownCode_Throws_EntryStays()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var sessionId = Guid.NewGuid();
        var matchId = Guid.NewGuid();
        var code = await registry.Register(Guid.NewGuid(), sessionId);
        var unknown = code == "ZZZZZZ" ? "YYYYYY" : "ZZZZZZ";

        var byAnother = () => registry.MarkStarted(code, Guid.NewGuid(), Guid.NewGuid());
        var unknownCode = () => registry.MarkStarted(unknown, sessionId, Guid.NewGuid());
        var emptyMatch = () => registry.MarkStarted(code, sessionId, Guid.Empty);

        await byAnother.Should().ThrowAsync<Exception>();
        await unknownCode.Should().ThrowAsync<Exception>();
        await emptyMatch.Should().ThrowAsync<Exception>();
        (await registry.Find(code))!.MatchSessionId.Should().Be(Guid.Empty);

        await registry.MarkStarted(code, sessionId, matchId);

        var twice = () => registry.MarkStarted(code, sessionId, Guid.NewGuid());

        await twice.Should().ThrowAsync<Exception>();
        (await registry.Find(code))!.MatchSessionId.Should().Be(matchId);
    }

    [Fact]
    public async Task MarkReturned_RepointsTheEntry()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var serverId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var matchId = Guid.NewGuid();
        var returnId = Guid.NewGuid();

        var code = await registry.Register(serverId, sessionId);
        await registry.MarkStarted(code, sessionId, matchId);

        // only the holder of the code moves it: the entry stays
        var byAnother = () => registry.MarkReturned(code, Guid.NewGuid(), Guid.NewGuid());

        await byAnother.Should().ThrowAsync<Exception>();
        (await registry.Find(code))!.SessionId.Should().Be(sessionId);
        (await registry.Find(code))!.MatchSessionId.Should().Be(matchId);

        await registry.MarkReturned(code, sessionId, returnId);

        var entry = await registry.Find(code);

        entry!.ServerId.Should().Be(serverId);
        entry.SessionId.Should().Be(returnId);
        entry.MatchSessionId.Should().Be(Guid.Empty);

        // the old lobby holds nothing now; the returned one releases the code
        var lateRelease = () => registry.Release(code, sessionId);

        await lateRelease.Should().ThrowAsync<Exception>();
        await registry.Release(code, returnId);

        (await registry.Find(code)).Should().BeNull();
    }

    [Fact]
    public async Task Registries_OfDifferentDeploys_DoNotShareCodes()
    {
        var first = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var second = GetGrain<ILobbyRegistry>(Guid.NewGuid());

        var code = await first.Register(Guid.NewGuid(), Guid.NewGuid());

        (await second.Find(code)).Should().BeNull();
    }

    [Fact]
    public async Task UpdateListing_OpenLobbyWithFreePlace_IsListed_ClosedOrFull_IsNot()
    {
        var deployId = Guid.NewGuid();
        var registry = GetGrain<ILobbyRegistry>(deployId);
        var serverId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var leader = Guid.NewGuid();
        await Announce(deployId, serverId);
        var code = await registry.Register(serverId, sessionId);

        (await registry.GetOpenLobbies()).Entries.Should().BeEmpty();

        await registry.UpdateListing(code, sessionId, Listing(leader, isOpen: true, players: 2));

        var open = await registry.GetOpenLobbies();
        open.Entries.Should().ContainSingle();
        open.Entries[0].Code.Should().Be(code);
        open.Entries[0].ServerId.Should().Be(serverId);
        open.Entries[0].Listing.LeaderUserId.Should().Be(leader);
        open.Entries[0].Listing.PlayersCount.Should().Be(2);
        open.Entries[0].Listing.MaxPlayers.Should().Be(MaxPlayers);

        await registry.UpdateListing(code, sessionId, Listing(leader, isOpen: true, players: MaxPlayers));
        (await registry.GetOpenLobbies()).Entries.Should().BeEmpty();

        await registry.UpdateListing(code, sessionId, Listing(leader, isOpen: false, players: 1));
        (await registry.GetOpenLobbies()).Entries.Should().BeEmpty();

        (await registry.GetOpenLobbies()).Version.Should().BeGreaterThan(open.Version);
    }

    [Fact]
    public async Task Release_ListedLobby_LeavesTheList_VersionGrows()
    {
        var deployId = Guid.NewGuid();
        var registry = GetGrain<ILobbyRegistry>(deployId);
        var serverId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        await Announce(deployId, serverId);
        var code = await registry.Register(serverId, sessionId);

        await registry.UpdateListing(code, sessionId, Listing(Guid.NewGuid(), isOpen: true, players: 1));
        var listed = await registry.GetOpenLobbies();
        listed.Entries.Should().ContainSingle();

        await registry.Release(code, sessionId);
        var released = await registry.GetOpenLobbies();

        released.Entries.Should().BeEmpty();
        released.Version.Should().BeGreaterThan(listed.Version);
    }

    [Fact]
    public async Task UpdateListing_ByAnotherSession_Throws()
    {
        var registry = GetGrain<ILobbyRegistry>(Guid.NewGuid());
        var code = await registry.Register(Guid.NewGuid(), Guid.NewGuid());

        var update = () => registry.UpdateListing(code, Guid.NewGuid(), Listing(Guid.NewGuid(), isOpen: true, players: 1));

        await update.Should().ThrowAsync<InvalidOperationException>();
    }

    // A lobby is listed only while its game server is alive in the discovery of the deploy.
    private Task Announce(Guid deployId, Guid serverId)
    {
        return GetGrain<IServiceDiscoveryStorage>(deployId).Update(new ServiceOverview
        {
            Id = serverId,
            Tag = TestRoles.Game,
            UpdateTime = DateTime.UtcNow
        });
    }

    private static LobbyListing Listing(Guid leader, bool isOpen, int players)
    {
        return new LobbyListing
        {
            IsOpen = isOpen,
            LeaderUserId = leader,
            PlayersCount = players,
            MaxPlayers = MaxPlayers
        };
    }

    [Fact]
    public void GenerateUnique_SkipsTakenCodes()
    {
        var generated = new Queue<string>(["AAAAAA", "BBBBBB", "CCCCCC"]);
        var taken = new HashSet<string> { "AAAAAA", "BBBBBB" };

        LobbyCodeGenerator.GenerateUnique(taken.Contains, generated.Dequeue).Should().Be("CCCCCC");
    }

    [Fact]
    public void GenerateUnique_EveryCodeIsTaken_Throws()
    {
        var generate = () => LobbyCodeGenerator.GenerateUnique(_ => true);

        generate.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Generate_ReturnsValidCodes()
    {
        for (var i = 0; i < 1000; i++)
            LobbyCode.IsValid(LobbyCodeGenerator.Generate()).Should().BeTrue();
    }

    // The listing rule the game servers report against: open, somebody in it, a free place, a leader.
    [Fact]
    public void Listing_IsListed_NeedsOpenPlayersFreePlaceAndLeader()
    {
        Listing(Guid.NewGuid(), isOpen: true, players: 1).IsListed.Should().BeTrue();
        Listing(Guid.NewGuid(), isOpen: false, players: 1).IsListed.Should().BeFalse();
        Listing(Guid.NewGuid(), isOpen: true, players: 0).IsListed.Should().BeFalse();
        Listing(Guid.NewGuid(), isOpen: true, players: MaxPlayers).IsListed.Should().BeFalse();
        Listing(Guid.Empty, isOpen: true, players: 1).IsListed.Should().BeFalse();

        // A listing without the places of its lobby is never shown.
        new LobbyListing { IsOpen = true, PlayersCount = 1, LeaderUserId = Guid.NewGuid() }
            .IsListed.Should().BeFalse();
    }
}
