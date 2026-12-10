# Values of this project for the shared skills

The skills live in `tools/framework/.claude/skills`; what differs per game is here. post-radio is backend only: .NET 10 +
Orleans, the static site `frontend/` and the console; no Unity client, no `client/`, no `shared/`. A step of a shared
skill about Unity, the editor, the WebGL client or the protocol does not apply here.

## commit

Scopes of this project (also for `branch-commit`, `split-commit`, `pr`): `[Frontend]`, `[Audio]`, `[Images]`, `[Online]`,
`[Meta]`, `[Console]`, `[Orchestration]`, `[Deploy]`, `[Infra]`, `[Metrics]`, `[Media]`, `[Tests]`, `[Benchmarks]`,
`[Framework]` (the pointer of `tools/framework`), `[Claude]` (`.claude/`), `[Docs]`. Several when a commit spans areas:
`[Deploy] [Orchestration]`.

## start-cluster

`cluster` of `.claude/control.json`: `dotnet run --project backend/Orchestration/Aspire/Aspire.csproj --launch-profile http`
(`aspire run` takes no `--launch-profile`). The AppHost answers on `http://localhost:7500` (the `http` profile of
`launchSettings.json`, plain HTTP, no dev certificate); the dashboard OTLP is `19470`, the resource service `20669`. The other
ports of the dev cluster (fixed, distinct from the other games so their dev clusters can run side by side): MetaGateway `7501`,
ConsoleGateway `7503`, Coordinator `6401`, Silo `6402`, Frontend `5200`, PostgreSQL `9832`, PgBouncer `9833`, Orleans
localhost clustering silo `11511` / gateway `30410` (`backend/Orchestration/Extensions/OrleansSetupExtensions.cs`). The start
kills only leftover processes of this repository (`Local:KillPrevious`). Needs Docker (PostgreSQL and PgBouncer containers).

Production never runs the AppHost: `.claude/docs/DEPLOY.md`.

## control

Only `cluster` is set: the project has no Unity editor, so the `editor` and `copy` commands do not apply.

## code-audit

`.claude/code-audit.json`: the features are the folders of `backend/Meta` (`Audio`, `Images`, `Online`) and the site host in `backend/Orchestration/Frontend`;
the base code is the framework (`tools/framework/backend`, `tools/framework/common`), audited in the framework, not here.

## architecture

The reference of this game for a new backend feature: a grain with its state and collection - `backend/Meta/Audio/Songs/Song.cs`
(`[State] State<SongState>`, `IStateCollection<long, SongState>`), `backend/Meta/Audio/Playlists/Playlist.cs`; a service on the
state collection - `backend/Meta/Online`; a console page - `backend/Console`; the public page - `frontend/index.html`. Patterns that are
not in this game (gameplay, client scopes, sessions): pixel-swarm.

## workflow

Docs of this game for the brief (`.claude/docs`): `DEPLOY.md` and `DEPLOY_TROUBLESHOOTING.md` (dev Aspire vs prod Coolify),
`TESTING.md`, `TELEMETRY.md`, `VOCABULARY.md` (Deploy Epoch, Audio), `ERRORS.md`, `CLAUDE_MISTAKES.md`; for the audio domain
(`IsLoadingOverridden`, import, redownload) also `.claude/skills/override-invalid-tracks/SKILL.md`. A step names the
environment it changes: dev (`backend/Orchestration/Aspire`), prod (`backend/Tools/deploy`), or both.

## workflow-complete

Where a change of a task is written down: new grain, state, collection, Blazor convention of this game - the game docs only
when it is a rule of post-radio (a rule of every game goes to the framework docs, a change in `tools/framework`); deploy
(compose, AppHost, migrator, env vars) - `DEPLOY.md` + `DEPLOY_TROUBLESHOOTING.md`; telemetry layout - `TELEMETRY.md`; terms -
`VOCABULARY.md`; errors - `ERRORS.md`; mistakes of the agent - `CLAUDE_MISTAKES.md`; a new doc - the keyword table of
`.claude/CLAUDE.md` and `TRIGGERS.md`.

## improve-prompt

- Paths of this game: `backend/Meta/` (Audio, Images, Online), `frontend/`, `backend/Orchestration/` (Aspire, roles,
  Extensions), `backend/Tools/` (Tests, Benchmarks, deploy); the base code is `tools/framework/backend/*` and
  `tools/framework/common` (namespace `Internal`).
- Analogue to point at: `backend/Meta/Audio/Songs/Song.cs` (grain + `[State] State<T>` + collection).
- Checks to add: `dotnet build backend/post-radio.slnx`; the tests of `.claude/docs/TESTING.md`; `docker compose -f
  backend/Tools/deploy/docker-compose.yaml config` for a compose change; `aspire run` / `start-cluster` for the AppHost.
- Name the environment: dev (Aspire) or prod (Coolify).
- No Unity, UniTask, container or client terms: the backend uses `Task` / `ValueTask`.

## benchmark

Benchmarks are `backend/Tools/Benchmarks` (`ClusterTestRoot`, `handle.Lifetime`), run through the console of the dev cluster
(`tools/scripts/benchmark-run.sh`, `benchmark-list.sh`, `benchmark-history.sh`).

## update-framework

Not linked: `audit-swarm`, `client-telemetry`, `deploy-client`, `device-lab`, `update-override-packages` (no Unity client in this
project; the code audit is `code-audit`).
