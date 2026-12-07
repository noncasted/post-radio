# Testing — How to Run Tests & Read Their Logs

**TL;DR:** Backend tests use xUnit v3 on Microsoft Testing Platform: build `backend/Tools/Tests` and run the `Tests`
executable (not `dotnet test`). Logs are written in UTF-16LE — convert them via `tools/scripts/get-test-log.sh` before
reading with the Read tool. How to write a test: the skill `.claude/skills/write-test/SKILL.md`.

---

## Test Project Layout

Backend tests live in `backend/Tools/Tests/`:

```text
backend/Tools/Tests/
├── Tests.csproj           # test project (Microsoft Testing Platform runner), references tools/framework/backend/*
├── xunit.runner.json      # single-threaded runner config
├── docs/                  # coverage tracker (README.md, audio.md, online.md, infrastructure.md)
├── Fixtures/              # Orleans in-process test cluster + PostgreSQL (Testcontainers) fixtures
├── Grains/                # test grain implementations (not tests)
└── Meta/                  # tests of the game code: Audio/, Online/, ...
```

The tests of the framework code (messaging, state, transactions, side effects, execution, cluster, reactive primitives)
live in the framework: `tools/framework/backend/Tests`, `tools/framework/common/Tests~` (see `tools/framework/AGENTS.md`
§ Tests). This project keeps only the tests of its own code and of its composition.

Integration tests start PostgreSQL in Docker via Testcontainers — Docker must be running.

Benchmarks are in `backend/Tools/Benchmarks/` (separate project, `ClusterTestRoot`, skill `benchmark`).

---

## Tests.csproj — required properties

For the test runner to write log files Claude can read, the project must declare:

```xml
<PropertyGroup>
    <OutputType>Exe</OutputType>
    <IsTestProject>true</IsTestProject>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
    <TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>
</PropertyGroup>

<ItemGroup>
    <Content Include="xunit.runner.json" CopyToOutputDirectory="PreserveNewest"/>
</ItemGroup>
```

Without `UseMicrosoftTestingPlatformRunner`, logs are NOT created and Claude cannot read failures.

### xunit.runner.json

Single-threaded execution keeps Orleans test cluster deterministic:

```json
{
  "$schema": "https://xunit.net/schema/current/xunit.runner.schema.json",
  "diagnosticMessages": false,
  "maxParallelThreads": 1,
  "parallelizeAssembly": false,
  "parallelizeTestCollections": false
}
```

---

## Running Tests

`dotnet test` does NOT work on the .NET 10 SDK ("Testing with VSTest target is no longer supported by
Microsoft.Testing.Platform"). Build the project and run the test executable itself:

```bash
# Build (or `dotnet build backend/post-radio.slnx`):
dotnet build backend/Tools/Tests/Tests.csproj

# All tests (background recommended — integration tests are slow):
backend/Tools/Tests/bin/Debug/net10.0/Tests

# One class (`*` is allowed only at the start and at the end):
backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-class "*ListenerPresenceTests"

# One method:
backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-method "*ListenerPresenceTests.Sweep_SilentLongerThanTtl_DropsListener"

# By namespace (fast unit tests of the audio domain):
backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-namespace "Tests.Meta.Audio"

# Exclude class:
backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-not-class "*SlowTests"
```

xUnit v3 DROPPED the old `--filter "FullyQualifiedName~..."` syntax — it is silently ignored. A `*` in the middle of a
filter (`"*Song*Tests"`) is rejected.

The build writes into the same `bin` folders the Aspire cluster runs from: stop the cluster before building
(`.claude/skills/control/control cluster stop`), or the running services keep the old assemblies.

---

## Reading Test Logs (xUnit v3 UTF-16LE workflow)

xUnit v3 emits UTF-16LE logs into `**/TestResults/*.log`. The Read tool cannot parse UTF-16LE. Use this workflow:

```bash
# 1. After tests finish, convert every UTF-16LE log into UTF-8:
tools/scripts/get-test-log.sh

# 2. Find converted logs:
# Glob: **/TestResults/*.utf8.log

# 3. Open with Read tool:
# Read ./backend/Tools/Tests/bin/Debug/net10.0/TestResults/*.utf8.log
```

| File | Encoding | Readable by Claude |
|------|----------|--------------------|
| `TestResults/*.log` | UTF-16LE | no (original) |
| `TestResults/*.utf8.log` | UTF-8 | yes (converted) |

Useful bash searches on converted logs:

```bash
grep "^failed" TestResults/*.utf8.log
grep -A 10 "^failed" TestResults/*.utf8.log     # 10 lines of error detail
file -bi TestResults/*.utf8.log                 # verify encoding
```

---

## Capturing Output Inside a Test

Use `ITestOutputHelper` to emit debugging data that ends up in the log file:

```csharp
public class SongMetadataMergeTests(ITestOutputHelper output)
{
    [Fact]
    public void Merge_KeepsImportFlag()
    {
        output.WriteLine($"state: {state}");
        // ...
    }
}
```

---

## Debugging Hanging / Timing-Out Tests

1. If a test hangs — the problem is in code (deadlock, infinite loop, bad SQL), NOT in the test framework. Do not increase timeouts — find the root cause.
2. Never delete a failing test to "make it pass". Find the root cause.
3. Never use `Task.Delay` as a synchronization primitive — use proper waits / pumps.
4. Check Orleans application logs in `/tmp/orleans-test-*.log` (already UTF-8) if tests time out.

---

## Reference

- `backend/Tools/Tests/Tests.csproj` — canonical test project layout
- `.claude/skills/write-test/SKILL.md` — how to write a test of this project
- `tools/scripts/get-test-log.sh` — UTF-16LE → UTF-8 conversion
- `.claude/docs/ERRORS.md` — error lookup table (includes test-log errors)
