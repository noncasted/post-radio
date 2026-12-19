using Cluster.Deploy;
using Cluster.Monitoring;
using FluentAssertions;
using MetaGateway.Presence;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Tests.Fixtures;
using Xunit;

namespace Tests.Meta.Online;

// The listeners of the meta host as its slice of ConnectedUsersLiveData: one entry per device, dropped after
// ListenerPresence.ListenerTtl of silence, nothing written before the host joined its deploy.
public class ListenerPresenceTests : LifetimeTest
{
    public ListenerPresenceTests()
    {
        _liveData = Substitute.For<IServiceSlicedState<ConnectedUsersLiveData, List<ConnectedUserEntry>>>();
        _liveData.SetSlice(Arg.Any<List<ConnectedUserEntry>>())
                 .Returns(Task.CompletedTask)
                 .AndDoes(call => _pushes.Add(call.Arg<List<ConnectedUserEntry>>().Select(e => e.UserId).ToList()));

        var deployContext = Substitute.For<IDeployContext>();
        deployContext.DeployLifetime.Returns(TestLifetime);

        _presence = new ListenerPresence(_liveData, deployContext, _time, NullLogger<ListenerPresence>.Instance);
    }

    private readonly IServiceSlicedState<ConnectedUsersLiveData, List<ConnectedUserEntry>> _liveData;
    private readonly ManualTimeProvider _time = new();
    private readonly ListenerPresence _presence;
    private readonly List<List<Guid>> _pushes = new();

    private List<Guid> LastSlice => _pushes.Last();

    [Fact]
    public async Task Touch_BeforeSetupCompleted_PushedWithFirstSlice()
    {
        _presence.Touch("device-a");

        _pushes.Should().BeEmpty("the slice is not attached to a deploy before the coordinator setup completed");

        await Start();

        _pushes.Should().ContainSingle();
        LastSlice.Should().Equal(ListenerPresence.ToListenerId("device-a")!.Value);
    }

    [Fact]
    public async Task Touch_NewListener_PushesSliceWithIt()
    {
        await Start();

        _presence.Touch("device-a");
        _presence.Touch("device-b");

        LastSlice.Should().BeEquivalentTo([Id("device-a"), Id("device-b")]);
    }

    [Fact]
    public async Task Touch_KnownListener_DoesNotPush()
    {
        await Start();
        _presence.Touch("device-a");
        var pushes = _pushes.Count;

        _presence.Touch("device-a");
        _presence.Touch("  device-a  ");

        _pushes.Should().HaveCount(pushes, "the same device, trimmed, is the same listener");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Touch_EmptyClientId_Ignored(string? clientId)
    {
        await Start();
        var pushes = _pushes.Count;

        _presence.Touch(clientId);

        _pushes.Should().HaveCount(pushes);
    }

    [Fact]
    public async Task Touch_OversizedClientId_Ignored()
    {
        await Start();
        var pushes = _pushes.Count;

        _presence.Touch(new string('x', ListenerPresence.MaxClientIdLength + 1));

        _pushes.Should().HaveCount(pushes);
        ListenerPresence.ToListenerId(new string('x', ListenerPresence.MaxClientIdLength)).Should().NotBeNull();
    }

    [Fact]
    public async Task Sweep_SilentLongerThanTtl_DropsListener()
    {
        await Start();
        _presence.Touch("device-a");
        _time.Advance(ListenerPresence.ListenerTtl / 2);
        _presence.Touch("device-b");

        _time.Advance(ListenerPresence.ListenerTtl / 2 + TimeSpan.FromSeconds(1));
        _presence.Sweep();

        LastSlice.Should().Equal(Id("device-b"));
    }

    [Fact]
    public async Task Sweep_HeartbeatWithinTtl_KeepsListenerWithoutPush()
    {
        await Start();
        _presence.Touch("device-a");

        _time.Advance(ListenerPresence.ListenerTtl - TimeSpan.FromSeconds(1));
        _presence.Touch("device-a");
        _time.Advance(ListenerPresence.ListenerTtl - TimeSpan.FromSeconds(1));
        var pushes = _pushes.Count;
        _presence.Sweep();

        _pushes.Should().HaveCount(pushes, "the heartbeat renewed the listener, so the set did not change");
        LastSlice.Should().Equal(Id("device-a"));
    }

    [Fact]
    public async Task Sweep_AllExpired_PushesEmptySlice()
    {
        await Start();
        _presence.Touch("device-a");

        _time.Advance(ListenerPresence.ListenerTtl + TimeSpan.FromSeconds(1));
        _presence.Sweep();

        LastSlice.Should().BeEmpty();
    }

    private Task Start() => _presence.OnCoordinatorSetupCompleted(TestLifetime);

    private static Guid Id(string clientId) => ListenerPresence.ToListenerId(clientId)!.Value;
}
