# Test Infrastructure

`Fixtures/` and `Grains/` repeat the pixel-swarm test project (`/projects/pixel-swarm/backend/Tools/Tests`):

- `OrleansTestClusterFixture` + `OrleansIntegrationCollection` - one in-process silo with the framework state, messaging
  and task services, configs from `Orchestration/Services/Coordinator/config.*.json` (`ConfigLoader`), the states of the generated
  `Tests.StatesLookup` (`<StatesLookupNamespace>Tests</StatesLookupNamespace>`: production states + test grain states).
  The game collections the grains need (`IStateCollection<long, SongState>`, `IStateCollection<Guid, PlaylistState>`)
  are substitutes.
- `DatabaseFixture` - shared PostgreSQL 17 container, one database per fixture, reset before every test
  (`IntegrationTestBase.InitializeAsync`).
- `SideEffectTestFixture` / `SideEffectTestPipeline` - the side effects pipeline driven by hand (no game side effects yet).
- `LifetimeTest` - base of unit tests that need a lifetime: terminated in `Dispose` of the test instance.
- `ManualTimeProvider` - a clock moved by hand (`Advance`).

The framework-owned tests that used to live here (`Execution/`, `Messaging/`, `State/`) were deleted: the same classes
are in `tools/framework/backend/Tests`.
