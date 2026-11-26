# Deploy troubleshooting

Concrete failure modes hit during the Coolify Compose migration and how to recognise / fix each one. Read after `DEPLOY.md` — that file explains the architecture, this one lists the landmines.

## Coolify shared network not joined

> Historical: the current composes use the external Destination network `post-radio-production` (plus `observability`), see `DEPLOY.md`. The reasoning below (the network must be named per service) still holds with that name instead of `coolify`.

**Symptom.** Migrator (or any service) crashes at startup with Npgsql `Name or service not known` / `Failed to resolve host name` for the managed Postgres host (e.g. `qxeff0tbfccmhj4i8qn404o6`). Local `docker compose up` works fine, only Coolify deploys break.

**Cause.** Coolify-managed Postgres lives on the shared bridge network named `coolify`. Our compose, by default, gets its own per-project bridge (`zufqewcez1k024uw3hnzspzp_default`). DNS for the managed resource is only resolvable inside `coolify`, so containers on the project bridge cannot reach it.

**Fix.** Two pieces both required in `docker-compose.yaml`:

```yaml
networks:
  coolify:
    external: true            # tell compose this network already exists

services:
  silo:
    networks: [default, coolify]   # MUST be set per-service
```

Setting it only at the top level (`networks: default: external: name: coolify`) does **not** stick — Coolify's compose pre-processor overrides the top-level definition. Per-service `networks: [default, coolify]` is the only form that survives.

Verify: `sudo docker network inspect coolify --format '{{range .Containers}}{{.Name}} {{end}}'` should list every service plus the managed Postgres container.

## Orleans clustering schema missing

**Symptom.** Silo loops forever logging `relation "orleansquery" does not exist` or `function membership_read_all(...) does not exist`. Healthcheck `/ready` never goes green, deploy times out.

**Cause.** Orleans `UseAdoNetClustering` expects the schema (`OrleansQuery` table + a set of stored queries) to already exist. Locally Aspire's dev provider auto-bootstraps it; in prod nothing does. Worse, Orleans 10.1.0's bundled `PostgreSQL-Clustering.sql` is missing the `CleanupDefunctSiloEntriesKey` row, so even after running upstream SQL the cluster fails on cleanup paths.

**Fix.** `OrleansClusteringSetup` in `DeploySetup` runs three embedded SQL files in order on every migrator boot:
1. `Sql/PostgreSQL-Main.sql` — creates `OrleansQuery` if absent.
2. `Sql/PostgreSQL-Clustering.sql` — membership tables + 8 stored queries from upstream.
3. `Sql/PostgreSQL-Supplemental.sql` — our patch with `CleanupDefunctSiloEntriesKey`, applied via `ON CONFLICT DO NOTHING` so it is safe to re-run.

The setup is gated on `OrleansQuery` existence, so first deploy bootstraps everything and subsequent deploys are essentially no-ops. If you upgrade Orleans, re-check upstream `PostgreSQL-Clustering.sql` — the supplemental row may have been merged and the patch can be removed.

## Console returns 502 / Gateway Timeout while meta and the site work

**Symptom.** `https://console.post-radio.ru/login` hangs and returns 504, but `meta` / the site on identical Traefik labels are fine. Container itself is `Up (healthy)`, internal `curl http://localhost:8080/login` works, `coolify-proxy` access logs do not show the request.

**Cause.** Traefik's dynamic router store can hold a stale entry for the host pointing at a dead container after a redeploy or a rapid label change. The router exists — Traefik resolves the host — but the upstream IP is gone, hence the timeout (request enters Traefik, never leaves).

**Diagnosis.**
```bash
# enumerate routers Traefik thinks exist for this host
sudo docker exec coolify-proxy wget -qO- http://127.0.0.1:8080/api/http/routers \
  | python3 -m json.tool | grep -iC2 console.minesleader

# scan host for label collisions on the same hostname
sudo docker ps --format "{{.Names}}" | while read c; do
  sudo docker inspect "$c" --format '{{range $k,$v := .Config.Labels}}{{$k}}={{$v}} {{end}}' \
    | grep -q "console.post-radio.ru" && echo "=== $c ==="
done
```

If you see two `===` lines, two containers are competing for the host — kill the orphan. If only one and the router still misroutes:

**Fix.** Restart the proxy (briefly drops every site for 5-10s):
```bash
sudo docker restart coolify-proxy
```

We hit this once after the rapid healthcheck-tuning redeploy cycle. A clean Redeploy from the Coolify UI fixed it without needing the proxy restart, presumably because Coolify reissues all dynamic config on Redeploy.

If the symptom returns, the nuclear option is to rename the offending hostname temporarily (e.g. `admin.post-radio.ru`) — that bypasses any cached router and confirms whether the issue is host-name-bound or container-bound.

## `host.docker.internal` does not resolve in pgbouncer (local only)

**Symptom.** Local smoke test: `pgbouncer` exits with `getaddrinfo failed for host.docker.internal`. Production is unaffected.

**Cause.** Linux Docker does not auto-inject `host.docker.internal` into containers (macOS / Windows do).

**Fix.** Already in compose:
```yaml
pgbouncer:
  extra_hosts:
    - "host.docker.internal:host-gateway"
```
If you copy the pgbouncer block to a new compose file, do not drop this line.

## Migrator runs but `state_*` tables are empty

**Symptom.** Migrator container exits 0, but Silo logs `relation "state_player" does not exist`.

**Cause.** `DbExtensions.GetConnection` reads the **plain** key `postgres` from configuration, **not** `ConnectionStrings:postgres`. If only the latter is set, the migrator opens a connection to a wrong / empty database (or to localhost), creates tables there, and exits successfully.

**Fix.** Set both env vars on the `migrator` service:
```yaml
environment:
  postgres: "Host=pgbouncer;Port=6432;Database=...;Username=...;Password=..."
  ConnectionStrings__postgres: "${postgres}"
```

Double-check with `psql` against the actual managed Postgres after a deploy: `\dt state_*` should list all GeneratedStatesRegistration entries.

## Deploy build hits NuGet restore on every code edit

**Symptom.** Build time stays at ~3+ minutes per deploy even after warm cache. Restore step never shows `CACHED`.

**Cause.** Either (a) the `restore` stage `COPY` is too wide and pulls in source files (any source edit invalidates restore), or (b) `Directory.Build.props` / `Directory.Packages.props` were not copied into the restore stage, so the implicit project graph keeps changing.

**Fix.** Two requirements:
1. The Dockerfile must use `# syntax=docker/dockerfile:1.7-labs` and `COPY --parents <patterns>` to copy **only** `*.csproj`, `Directory.*.props`, `*.slnx`. Anything else in the restore stage breaks layer caching.
2. `.dockerignore` must not exclude `Directory.*.props` (it doesn't — but if you ever rewrite it, double-check).

Verify: edit a `.cs` file, rerun `docker build` locally, confirm the `restore` step shows `CACHED`. If not, the `COPY --parents` glob is wrong.

## Console healthcheck fails with 302 redirects

**Symptom.** `console` container marked unhealthy. `docker exec console curl -v http://localhost:8080/ready` returns `302 → /login`.

**Cause.** Console gateway has an auth middleware that redirects every unauthenticated request to `/login`. Health endpoints were not on its allowlist.

**Fix.** The console host (`backend/Orchestration/Services/ConsoleGateway/Program.cs`, `ConsoleHost` of the framework) registers an explicit allowlist for `/health`, `/alive`, `/ready` before the auth middleware. If you add a new health route, add it to the allowlist too.

## Coolify build fails with `lstat /backend: no such file or directory`

**Symptom.** Build container logs `Error: resolve : lstat /backend: no such file or directory` immediately after pulling the repo. `docker compose config` locally works fine. Coolify also prints earlier warnings like `Dockerfile not found for service migrator at ../../.././backend/Orchestration/Dockerfile, skipping ARG injection`.

**Cause.** Coolify invokes `docker compose` with an explicit `--project-directory`, which overrides the default (the compose file's directory). `build.context: ../../..` in our compose was written relative to the compose file location; relative to Coolify's project directory it resolves to the filesystem root, so `./backend/...` becomes `/backend/...` which does not exist.

**Fix.** Coolify UI → App → General:
- **Base Directory:** `/backend/Tools/deploy`
- **Docker Compose Location:** `/docker-compose.monolith.yaml` (services mode: `/docker-compose.yaml`)

That puts project-directory at `/backend/Tools/deploy/`, so `context: ../../..` resolves to the repo root. Any time you move the compose file, update both fields together.

## Dockerfile parse error `unknown flag: parents`

**Symptom.** Build fails on the first `COPY --parents ...` line with `dockerfile parse error on line N: unknown flag: parents`.

**Cause.** `--parents` is an experimental BuildKit flag only available on the **labs** variant of the Dockerfile frontend. Plain `# syntax=docker/dockerfile:1.7` rejects it.

**Fix.** First line of Dockerfile must be:
```dockerfile
# syntax=docker/dockerfile:1.7-labs
```
If you ever bump to a newer syntax version (e.g. `1.8`), check that it is a `-labs` tag or switch to the upstream-master-labs channel.

## Restore fails with `NETSDK1013: TargetFramework value ''`

**Symptom.** `dotnet restore <path.csproj>` during build fails with `NETSDK1013: The TargetFramework value '' was not recognized` — but only in Docker builds, never locally.

**Cause.** Two combined mistakes:
1. Our `.csproj` files rely on `Directory.Build.props` to set `TargetFramework`.
2. If the restore stage uses `dotnet restore backend/backend.slnx` and the solution includes `Tests.csproj` while `.dockerignore` excludes `backend/Tools/Tests/`, the solution file references a project that is not in the build context → restore fails on the missing csproj.

**Fix.** Two guardrails:
1. Restore stage must copy all `Directory.*.props` files (we use `COPY --parents backend/backend.slnx **/Directory.*.props **/*.csproj`).
2. Do not `dotnet restore` a solution that references excluded projects. List the six production `.csproj` files explicitly in the Dockerfile restore step. When you add a new production service, add a `dotnet restore` line for it alongside the existing five.

## BuildKit cache-mount race across parallel publishes

**Symptom.** Concurrent `dotnet publish` on 6 services intermittently fails with `Could not find a part of the path '/root/.nuget/packages/<pkg>/<ver>/lib/.../X.dll'`. Different services fail on different packages between runs — a classic race signature.

**Cause.** We used `RUN --mount=type=cache,id=nuget,...` to share the NuGet cache across build stages, then ran six parallel `publish` stages that all wrote to it. BuildKit does not lock shared cache mounts by default — two writers racing on the same file yield a half-written file for a third reader.

**Fix (historical, superseded).** The current Dockerfile avoids the problem entirely by publishing all six services **sequentially in a single RUN** inside one `publish-all` stage. No cache-mount needed. If you ever fork the Dockerfile back to per-service publish stages, add `sharing=locked` to the cache mount: `--mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked`.

## Coolify routes to wrong port / one port per service (monolith)

**Symptom.** A service with several exposed ports returns 502 / Gateway Timeout although the container is healthy; or only one of several domains of the monolith container `backend` works.

**Cause.** Coolify generates Traefik labels from the **Domains** field and keeps one port per service (its API drops `:port`). With several ports Traefik has no deterministic backend.

**Fix.** In the monolith mode `backend` listens on five ports (8081-8085), so its routers are written by hand as Traefik labels in `docker-compose.monolith.yaml` and the Domains of `backend` stay **empty** in Coolify. Do not fill them: Coolify would add a second router for one port. Another host or port - edit the labels in the compose. In the services mode every service has the single port 8080, so a Domain without a port is fine.

## Dev: Aspire persistent container stuck on wrong network

**Symptom.** `aspire run` locally boots OK, but pgbouncer logs `DNS lookup failed: postgres: result=-2` forever. Services cannot reach Postgres. Happens after a config or Aspire version change.

**Cause.** `DbUpstreamFactory` uses `WithLifetime(ContainerLifetime.Persistent)` on the Postgres container so dcp reuses it between `aspire run` invocations. When the internal dcp network model changes (e.g. an Aspire upgrade added the `aspire-persistent-network` bridge), persistent containers keep their old `NetworkMode=bridge` and never join the new network. Other services (pgbouncer) spawn fresh on the new network and cannot see the stranded Postgres.

**Fix.** Kill the persistent containers so the next `aspire run` recreates them on the current network:
```bash
docker rm -f postgres-<dcp-id> pgbouncer-<dcp-id>
```
`docker ps | grep -E "postgres|pgbouncer"` to find the IDs. This has to be re-done after Aspire upgrades that change internal networking.

## Dev: port collision with standalone local Postgres

**Symptom.** `aspire run` fails to start Postgres: `Ports=map[] ExposedPorts=...` — container is alive but no host-port binding. All downstream services time out.

**Cause.** Someone left `ml-pg` (a standalone `docker run postgres -p 9832:5432`) running on the host. Aspire's `DbUpstreamFactory` also tries to bind host port 9832 (the Postgres port of `backend/Orchestration/Aspire/Program.cs`). The second bind silently fails with `isProxied: false`, leaving the container unrouted, and dcp then also does not attach it to the aspire bridge.

**Fix.** Before `aspire run`:
```bash
docker stop ml-pg
```
Symmetric hygiene before the reverse: when switching from local compose testing to `aspire run`, stop whatever container was bound to 9832.

Long-term option: the dev ports are the +400 set (Postgres 9832, pgbouncer 9833, see `DEPLOY.md`) precisely so that the dev clusters of other games run side by side; a collision means a container of another project holds the port.

## Console: `Failed to load resource: 404` for `_framework/blazor.web.js` (Blazor admin dead)

**Symptom.** `https://console.post-radio.ru/login` loads, but every page is dead — no buttons clickable, top-bar links return 404, browser console shows `blazor.web.js:1 Failed to load resource: the server responded with a status of 404`. `/_content/...` and `/css/...` work fine. `/_framework/blazor.web.js` returns 404 from prod, even though `MapStaticAssets()` is wired and the manifest (`<svc>.staticwebassets.endpoints.json`) lists the route.

**Cause (after a long detour).** The `mcr.microsoft.com/dotnet/sdk` image — both `:10.0`, `:10.0.201`, `:10.0.202` — does **not** auto-restore the private `Microsoft.AspNetCore.App.Internal.Assets` package, even for Web SDK projects that need it. That package is the actual carrier of `blazor.web.js`, `dotnet.js`, etc; without it, `dotnet publish` writes the manifest pointing at files that do not exist on disk (because they were never copied — never even fetched). Local hosts have the package because earlier projects pulled it; the SDK image starts clean and the implicit framework reference for Web SDK is not enough to drag it in.

The investigation that led here, in case the symptom returns and the fix is not obvious:
1. Cookies cleared, persistent keyring added — still 404.
2. `app.UseStaticFiles()` removed (it duplicates `MapStaticAssets`) — still 404.
3. `dotnet publish` repro on host: ConsoleGateway gets `wwwroot/_framework/` with 6 files. The same loop in Docker: empty.
4. SDK pinned 10.0.201 (matches host) — still 404.
5. Per-service `BaseIntermediateOutputPath` isolation tried — broke `ProjectReference` resolution (CS0246 everywhere) and reverted.
6. SWA tracking files (`staticwebassets*.json`, `*.StaticWebAssets.Up2Date`) deleted between iterations — still 404.
7. Repro built locally with our exact Dockerfile, `find / -name 'blazor.web.js'` → only `/src/publish/...` (a stale dev artifact from `tools/scripts/publish-local.sh` that slipped past `.dockerignore`). Nothing under `/usr/share/dotnet/`, nothing under `/root/.nuget/packages/`. The package that should ship it was never restored.
8. On host, the same `find / -name 'blazor.web.js'` finds it under `/home/<user>/.nuget/packages/microsoft.aspnetcore.app.internal.assets/10.0.5/_framework/blazor.web.js`. That package was nowhere in the Docker image's restored set.

**Fix.** Add an explicit reference in `ConsoleGateway.csproj` (or any other Web SDK project that interactively renders Blazor) plus a Central Package Management entry:

```xml
<!-- ConsoleGateway.csproj -->
<ItemGroup>
  <PackageReference Include="Microsoft.AspNetCore.App.Internal.Assets" />
  ...
</ItemGroup>
```

```xml
<!-- backend/Directory.Packages.props -->
<PackageVersion Include="Microsoft.AspNetCore.App.Internal.Assets" Version="10.0.5" />
```

The version must match (or be ≤) the `Microsoft.AspNetCore.App.Ref` pack version installed in the SDK image (`/usr/share/dotnet/packs/Microsoft.AspNetCore.App.Ref/<ver>/`) — currently `10.0.5`. When you bump the .NET SDK image, also bump this package version, otherwise restore will silently downgrade the framework reference.

**Verification.**

```bash
docker build -f backend/Orchestration/Dockerfile --target publish-all -t debug:latest .
docker run --rm debug:latest ls /app/out/ConsoleGateway/wwwroot/_framework/
# expect: blazor.server.js  blazor.web.js  blazor.server.js.{br,gz}  blazor.web.js.{br,gz}
```

If the output is empty after this fix, search the SDK image for the package — `docker run --rm debug:latest ls /root/.nuget/packages/ | grep aspnetcore.app.internal` — and bump the version in Directory.Packages.props if missing.

## Console (Blazor admin): `AntiforgeryValidationException: token could not be decrypted` after every redeploy

**Symptom.** The admin console only (the DataProtection keyring is lost on every container restart). Server logs show `Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException` wrapping `CryptographicException: The key {<guid>} was not found in the key ring`. Every form POST (every button, every save) fails silently after a redeploy.

**Cause.** ASP.NET Core DataProtection auto-generates an in-container keyring at `/root/.aspnet/DataProtection-Keys`. Container restart → fresh keyring → cookies set by the previous instance (auth cookie, antiforgery cookie) become undecryptable. Auth cookie failures redirect users to `/login`; antiforgery failures look like silent button no-ops.

**Fix.** Persist the keyring on a named volume:

```yaml
services:
  console:
    user: root        # the runtime image drops privileges; without root the volume is RO
    volumes:
      - console-keys:/root/.aspnet/DataProtection-Keys

volumes:
  console-keys:
```

Apply this to **every** Blazor Server-rendered service that uses cookies / antiforgery. After the next redeploy, ask users to clear cookies for the console host once — old cookies are encrypted with the now-discarded ephemeral key and will never decrypt again.

**Why `user: root`.** The aspnet base image runs the entrypoint as a non-root user by default in some variants. The `/root/...` directory is owned by root, so the writable volume mount needs root.

## `BaseIntermediateOutputPath` per service breaks ProjectReference resolution

**Symptom.** During the publish-all loop, the second iteration crashes with hundreds of `CS0246: type or namespace 'Grain' / 'IGrainFactory' / 'GenerateSerializerAttribute' could not be found` errors in transitive Infrastructure projects.

**Cause.** A previous attempt at fixing the missing-`_framework` issue passed `/p:BaseIntermediateOutputPath=/tmp/obj/<svc>/` and `/p:BaseOutputPath=/tmp/bin/<svc>/` to isolate per-service intermediate dirs. That property only applies to the **entry** project — every transitive `<ProjectReference>` keeps using the default `obj/` in its own source folder. Restore goes to `/tmp/obj/<svc>/`, transitives have no `project.assets.json` in their default `obj/`, and the C# compiler resolves none of the Orleans types.

**Fix.** Do **not** use `BaseIntermediateOutputPath` to isolate per-service publishes. Either (a) accept that obj/ is shared across the loop and clean SWA tracking between iterations, or (b) publish each service in its own copy of the source tree. The current Dockerfile uses (a) — sequential publish, shared obj/, and the `Microsoft.AspNetCore.App.Internal.Assets` package reference makes the static-asset issue moot.

## Console: `app.UseStaticFiles()` together with `app.MapStaticAssets()`

**Symptom.** Some Blazor static-asset routes serve correctly, others 404 — inconsistent depending on which middleware reaches the request first.

**Cause.** In ASP.NET Core 9+/Blazor Web App, `MapStaticAssets()` replaces `UseStaticFiles()` for wwwroot files **and** virtual framework assets. Calling both causes `UseStaticFiles` to short-circuit some paths (own-wwwroot files) before they hit the endpoint dispatch where `MapStaticAssets` would have served them. The two systems are mutually exclusive.

**Fix.** Remove `app.UseStaticFiles()`; keep only `app.MapStaticAssets()`:
```csharp
// before
app.UseHttpsRedirection();
app.UseStaticFiles();        // delete
...
app.MapStaticAssets();

// after
app.UseHttpsRedirection();
...
app.MapStaticAssets();
```
Done in the console host. Apply the same change to any other Web SDK service that mixes the two.

## Quick reference: where to look when a deploy goes sideways

| Symptom | First check | Second |
|---|---|---|
| Build never finishes | BuildKit log on Coolify — is `restore` `CACHED`? | `.dockerignore` not over-excluding |
| `lstat /backend` at build start | Coolify Base Directory / Compose Location fields | `context:` relative path in compose |
| `unknown flag: parents` | first line of Dockerfile uses `1.7-labs` | — |
| `NETSDK1013` during restore | `Directory.Build.props` copied into restore stage | no excluded `.csproj` in the solution being restored |
| Random missing NuGet file | publish still parallel on shared cache? | switch to sequential `publish-all` or add `sharing=locked` |
| 502 on multi-port service | Coolify Domain field has explicit `:port`? | other containers also claim the host |
| Migrator fails | `docker logs <migrator>` for Npgsql error | both `postgres` and `ConnectionStrings__postgres` set |
| Silo never goes healthy | `docker logs <silo>` for `OrleansQuery` errors | `OrleansClusteringSetup` ran (migrator logs) |
| Service unreachable via HTTPS | `coolify-proxy` access logs for the host | Traefik routers API for stale entries |
| Dev: pgbouncer `DNS lookup failed: postgres` | `docker ps` persistent postgres/pgbouncer still around? | `docker rm -f` them, rerun `aspire run` |
| Dev: Aspire postgres `Ports=map[]` | other Postgres on 9832? | `docker stop ml-pg` before `aspire run` |
| `CS0006` (metadata file not found) on a Coolify build | `deploy` mirror: is the path in `FRAMEWORK_PATHS` of `sync-deploy-branch.yml`? | `Framework.Analyzers.dll` and the framework props must be in the mirror |
| `backend` exits right after start, message about a missing setting | required env: `CONSOLE_TOKEN`, `Cors__AllowedOrigins`, `Orleans__ClusterId`/`ServiceId`, `MediaStorage__RootPath` | set it in the compose / Coolify, see below |
| pgbouncer crashes with `unknown parameter` | `suspend_timeout` in `pgbouncer.ini` (dev) | removed for 1.26, see below |
| Local `docker build` hangs on NuGet restore | VPN on the machine | build with network host, see below |
| RAM blew up after deploy | `docker stats --no-stream` filtered by project prefix | a service stuck in restart loop |
| Blazor `_framework/blazor.web.js` 404 | `Microsoft.AspNetCore.App.Internal.Assets` in csproj? | version matches SDK pack `Microsoft.AspNetCore.App.Ref/<ver>` |
| Blazor buttons silently dead | server logs for `AntiforgeryValidationException` | persistent DataProtection volume + `user: root` |
| `NU1902` advisory for OTel | bump OpenTelemetry.* to ≥ 1.15 in fork's ServiceDefaults csproj | do not disable TreatWarningsAsErrors |
| `CS0246` flood after Dockerfile tweak | per-service `BaseIntermediateOutputPath` was added? | revert — it breaks transitive ProjectReferences |
| `_blazor/negotiate` 502/503/504 then container is `Up healthy` | Traefik pool holding the previous container ID | `docker restart coolify-proxy` (kicks all sites for ~10 s) |
| Old Domains entries stay after switching the compose | `docker_compose_domains` of the app (API PATCH with `[]` is a no-op) | deploy: the reload of the compose from git prunes them, see below |
| Push deployed new code with the old compose | auto-deploy was ON while the app tracked the pushed branch | turn it OFF before the push, see below |

## CS0006 on Coolify: `metadata file '.../Framework.Analyzers.dll' could not be found`

**Symptom.** The Coolify build fails in restore / publish with `CS0006` or a missing project under `tools/framework/...`; the same code builds locally.

**Cause.** Coolify builds the `deploy` branch, a mirror made by `.github/workflows/sync-deploy-branch.yml` from `main`: the framework submodule is copied as plain files, only the paths of `FRAMEWORK_PATHS` (`backend shared common`, the root props and `global.json`, `client/core/Analyzers/Framework.Analyzers.dll`). A file the build needs and the list lacks is missing in the mirror (the analyzer dll is the usual one: `backend/Directory.Build.props` compiles with it).

**Fix.** Add the path to `FRAMEWORK_PATHS` in the workflow and run it (push to `main` under the watched paths, or `workflow_dispatch`). Check the mirror before Coolify does: `git archive` of the framework pin into a clean tree plus the copy step, then `docker compose -f backend/Tools/deploy/docker-compose.monolith.yaml build`. Never commit to `deploy` by hand: the workflow force-pushes it.

## `backend` fails at startup: a required setting is missing

**Symptom.** The container exits right after start (`restart: unless-stopped` loops it) with a message that a setting is empty.

**Cause.** The settings below are validated at startup and fail fast, there are no fallbacks:

| Setting | Where | Rule |
|---|---|---|
| `CONSOLE_TOKEN` | console | real value outside Development; the compose uses `${CONSOLE_TOKEN:?}`, so the deploy fails before the start if the Coolify variable is missing |
| `Cors__AllowedOrigins` | meta | meta throws outside Development when empty; `none` = no browser origin (the site reaches meta server to server through `/api`) |
| `Orleans__ClusterId`, `Orleans__ServiceId` | every cluster role | `post-radio` in both composes (`dev` in the dev cluster) |
| `MediaStorage__RootPath` | every cluster role | `/app/media` on the `media-data` volume; the old default `AppContext.BaseDirectory/media` is gone |
| `Monolith__Hosts__<Tag>__Port` | monolith | for `Silo`, `Coordinator`, `Meta`, `Console`, `Frontend`; tags are case-sensitive |
| `services__meta__http__0` | site and console | `http://localhost:8081` in the monolith, `http://meta:8080` in the services mode; the site throws without it |

**Fix.** Set the missing variable in the compose or in Coolify. Do not set `ASPNETCORE_HTTPS_PORT`: the site then answers `/ready` with a 307 and the healthcheck fails.

## pgbouncer 1.26 rejects `suspend_timeout`

**Symptom.** Dev pgbouncer (or a prod pgbouncer on a newer image) exits at start with an unknown-parameter error, roles never reach Postgres.

**Cause.** pgbouncer 1.26 removed `suspend_timeout`. The generated `pgbouncer.ini` of the dev cluster no longer has it.

**Fix.** Do not add it back. Both the dev cluster (`PgBouncerFactory`) and the compose files pin `edoburu/pgbouncer:v1.26.1-p0`; keep the two tags equal when updating.

## Local docker build cannot reach NuGet behind a VPN

**Symptom.** `docker compose build` (or `docker build`) hangs in `dotnet restore` or fails to reach `api.nuget.org`, while `dotnet restore` on the host works.

**Cause.** With a VPN on the machine (low MTU) the TLS of the traffic forwarded from the docker bridge stalls; the host network works. Local only: the build host of Coolify is not affected.

**Fix.** Build with the host network, without changing the repository: `docker build --network host ...` or a temporary compose override with `build: { network: host }` in `/tmp`.

## Switching the Coolify app to another compose layout (services -> monolith)

**Symptom.** After the app is pointed at another compose (`git_branch`, `docker_compose_location`), the Domains of the removed services (`meta`, `console`, `frontend`, `aspire_dashboard`) are still listed; or a push deploys the new code with the old compose before the switch is done.

**Cause.**
- Coolify API: `PATCH /applications/<uuid>` with `"docker_compose_domains": []` is accepted (200) but changes nothing; a PATCH with `docker_compose_raw` is rejected with `422 docker_compose_raw: This field is not allowed`. The domains of services absent from the new compose clear themselves when the deploy reloads the compose from git (read back after the deploy: `docker_compose_domains = null`); until then they name no service of the new compose and generate no labels.
- Auto-deploy fires on every push to the tracked branch: a commit that changes the compose layout, pushed while the app still tracks that branch with the old compose location, is built with the old compose.

**Fix.** Order of the switch, as done in the monolith migration (`docs/tasks/complete/framework_migration_monolith.md`):
1. Auto-deploy OFF (`PATCH {"is_auto_deploy_enabled": false}`, read it back), a rollback branch at the old commit.
2. Push the code; let the `Sync deploy branch` workflow update `deploy`.
3. PATCH branch / base directory / compose location, deploy, check; do not try to clear the domains by API.
4. Auto-deploy ON after the checks. Generated `SERVICE_FQDN_*` / `SERVICE_URL_*` env of the old services stay listed; the monolith compose does not read them.
