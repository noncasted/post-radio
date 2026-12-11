# Online Tests

`Meta/Online/ListenerPresenceTests` - `MetaGateway.Presence.ListenerPresence`, the meta host slice of the framework
online tracker (`ConnectedUsersLiveData`):

- a heartbeat before the coordinator setup is pushed with the first slice, not before;
- one listener per device id (trimmed); empty and oversized ids are ignored;
- a known listener does not push again;
- the sweep drops listeners silent for longer than `ListenerTtl`, keeps renewed ones without a push, pushes an empty
  slice when all expired.
