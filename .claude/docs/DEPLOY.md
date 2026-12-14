# Deploy architecture

## Overview

Two parallel deployment models that **do not share a runtime**:

| | Dev (`aspire run`) | Prod (Coolify Docker Compose) |
|---|---|---|
| Entry point | `backend/Orchestration/Aspire/Program.cs` | `backend/Tools/deploy/docker-compose.monolith.yaml` (fallback: `docker-compose.yaml`, one container per role) |
| Orchestrator | Aspire AppHost + dcp | Docker Compose + Coolify Traefik |
| Processes | one `dotnet` process per role (Silo, Coordinator, MetaGateway, ConsoleGateway, Frontend) | **monolith**: one process `Monolith.dll`, every role as a host on its own port |
| Postgres | Aspire-managed container `postgres:17.11` | External Coolify-managed resource |
| PgBouncer | Aspire `AddContainer` sidecar (`PgBouncerFactory`) | First-class compose service, `edoburu/pgbouncer:v1.26.1-p0` (same tag as dev) |
| Dashboard | AppHost dashboard (http://localhost:7500) | none; logs and traces go to the observability stack of the host (`backend-logs` skill) |
| TLS / routing | `localhost:<port>` | Coolify Traefik + Let's Encrypt, labels in the compose |
| Migrations | `PostResourcesSetup.Run` in the AppHost, before the silo (so before every role) | Dedicated `migrator` init-container (`DeploySetup`) |
| Source | working tree | branch `deploy` (mirror of `main`, see below) |

Production **never** boots `Aspire/Program.cs`. AppHost is dev-only.

- changing how something runs in prod: edit `docker-compose.monolith.yaml` (and `docker-compose.yaml` for the fallback) or `Dockerfile`
- changing how `aspire run` feels: edit `Aspire/Program.cs` / `DbUpstreamFactory` / `PgBouncerFactory`

## Временная приостановка радио

По умолчанию `PublicRadio:Enabled` выключен и в dev, и в prod. На основных доменах Frontend отдаёт только
`frontend/index.html` по адресам `/` и `/index.html`. Галерея, статика плеера и прокси `/api` недоступны.
На `meta.post-radio.ru` нет маршрутов радио и чата, включая медиа. Консоль и проверки здоровья продолжают работать.

В монолите `PrivateRadio__Enabled=true` включает закрытый плеер на `https://hide.post-radio.ru/` и `https://hide.post-radio.com/`.
Traefik направляет оба домена в MetaGateway. Вход через форму POST с ключом консоли. Для плеера, его файлов и API
действует отдельная сессионная cookie на каждом домене. Страницы галереи недоступны и после входа.
Для отключения закройте доступ через `PrivateRadio__Enabled=false` и пересоздайте контейнер.
В режиме отдельных сервисов и в Aspire закрытый плеер по умолчанию выключен.

Для возобновления задайте `PublicRadio__Enabled=true` в окружении процесса монолита и пересоздайте контейнер.
В режиме отдельных сервисов передайте переменную обоим процессам Frontend и MetaGateway. В Compose укажите её
в `environment` соответствующих сервисов. Основной страницей снова станет `frontend/radio.html`, вернутся галерея и API.

## Dev cluster

Ports are the "+400" set, so the dev clusters of other games run side by side:

| What | Port |
|---|---|
| AppHost dashboard | 7500 (OTLP 19470, resource service 20669) |
| meta (MetaGateway) | 7501 |
| console (ConsoleGateway) | 7503 |
| coordinator | 6401 |
| silo | 6402 |
| frontend (site) | 5200 |
| Postgres / pgbouncer (host) | 9832 / 9833 |
| Orleans (localhost clustering, Development only) | silo 11511, gateway 30410 |

- Dev Postgres volume: `post-radio-postgres-data` (empty on first start).
- `ProcessCleanup` (`Local:KillPrevious=true`) kills only processes whose executable lies under this repo.
- Orleans in Development uses localhost clustering (`LocalSiloPort` / `LocalGatewayPort` in `Extensions/OrleansSetupExtensions.cs`); outside Development ADO.NET clustering with the Orleans default ports.
- Dev env of the roles: `Orleans__ClusterId=dev`, `Orleans__ServiceId=dev`, `Benchmarks__Enabled=true`, `MediaStorage__RootPath=<repo>/.media`, console `CONSOLE_TOKEN=local-dev-token` (auth is off in Development). Start/stop: skills `start-cluster`, `control`.

## Production: the monolith

```
pgbouncer  (healthcheck pg_isready)
  ▼
migrator   (DeploySetup image, restart "no", exits 0)
  ▼
backend    (target `monolith`, Monolith.dll: silo, coordinator, meta, console, site)
```

| Host | Port | Route |
|---|---|---|
| meta | 8081 | `meta.post-radio.ru`, `hide.post-radio.ru`, `hide.post-radio.com` (закрытый плеер) |
| console | 8082 | `console.post-radio.ru` |
| frontend (site) | 8083 | `post-radio.ru`, `www.post-radio.ru`, `post-radio.com`, `www.post-radio.com` |
| Галерея | 8083 | `pictures.post-radio.ru`, `pictures.post-radio.com` |
| silo | 8084 | internal |
| coordinator | 8085 | internal |

- All ports are `expose` only; Traefik routers are labels of `backend` (Coolify cannot route several ports of one service, the Domains of `backend` stay empty).
- Healthcheck: `/ready` of all five ports. `/ready` of the cluster hosts reports Orleans started (`OrleansReadyHealthCheck`), of the coordinator also `DeployId != Guid.Empty` (`CoordinatorReadyHealthCheck`); the site has its own `self` check. The console lets `/health`, `/alive`, `/ready` through its auth middleware.
- The runner (`MonolithRunner`, `MonolithHost`; `tools/framework/.agents/docs/BACKEND_CLUSTER.md` § Monolith) starts each host with its own content root `hosts/<Tag>` and port from `Monolith:Hosts:<Tag>:Port`; SIGTERM stops every host and exits 0. A failing host stops the process.
- Volumes: `console-keys` -> `/root/.aspnet/DataProtection-Keys` (console auth and antiforgery cookies; `user: root`), `media-data` -> `/app/media` (`MediaStorage__RootPath`).
- Networks: external `post-radio-production` (Coolify Destination, with Postgres) and external `observability` (logs and traces stack); `docker-compose.yaml` services join both too.
- Env, secrets, Coolify settings, the mirror and the migrator: `backend/Tools/deploy/COOLIFY.md`.

### Services mode (fallback)

`docker-compose.yaml`: the same pgbouncer and migrator plus `silo`, `coordinator`, `meta`, `console`, `frontend` as separate containers on port 8080 with `ASSEMBLY_NAME` build-arg of the shared Dockerfile; domains per service in the Coolify UI. Used to roll back to separate processes; the code is the same.

## File layout

```
frontend/                   # public site: HTML, CSS, JavaScript and images
backend/
  Orchestration/
    Aspire/                   # dev only: Program.cs, Startup/{DbUpstreamFactory,PgBouncerFactory,ProcessCleanup,LogCleanup}.cs
    Silo, Coordinator, MetaGateway, ConsoleGateway, Frontend/   # host libraries (Orchestration.<Role>), Roles.props
    Services/<Role>/<Role>.Service.csproj             # exes: Silo, Coordinator, MetaGateway, ConsoleGateway, Frontend (Program.cs, appsettings)
    Monolith/Monolith.csproj  # Monolith.dll: MonolithRunner, hosts of all roles
    Dockerfile                # targets: services runtime (ASSEMBLY_NAME) and `monolith`
    Dockerfile.prebuilt       # runtime-only image for local compose smoke tests
    Extensions/               # AddServiceDefaults, ProjectsSetupExtensions.AddStates(), Orleans setup, ready health checks
  Tools/
    DeploySetup/              # migrator: PostResourcesSetup, states, audit, benchmarks, Orleans clustering SQL
    deploy/                   # docker-compose.monolith.yaml, docker-compose.yaml, docker-compose.local.yaml, COOLIFY.md, .env.example
.github/workflows/sync-deploy-branch.yml   # main -> branch `deploy`
```

The base projects (Cluster, Infrastructure, Common, Console, `MonolithRunner`) live in `tools/framework/backend/` (submodule).

## Dockerfile

One Dockerfile, build context = repo root, `# syntax=docker/dockerfile:1.7-labs` (`COPY --parents`):

- `restore` stage: slnx, csproj and `Directory.*.props` only, so a code edit does not invalidate the NuGet layer. SDK image pinned by `DOTNET_SDK_TAG`.
- `publish-all` (services): publishes `Services/<Role>/<Role>.Service.csproj` of every role sequentially, output `/app/out/<name>`; final stage `runtime` copies one by `ASSEMBLY_NAME` and runs `dotnet <name>.dll`.
- `publish-monolith` + `monolith`: publishes `Monolith/Monolith.csproj`, copies `tools/metadata/` next to the binaries, `ENTRYPOINT ["dotnet", "Monolith.dll"]` (exec form, SIGTERM reaches the runner). The publish output has `hosts/<Role>/` and `wwwroot/` for the console assets and `frontend/` for the public site.
- The migrator has its own `backend/Tools/DeploySetup/Dockerfile`.
- `.dockerignore` excludes tests, docs, `bin/`, `obj/`, `publish/`.

`Microsoft.AspNetCore.App.Internal.Assets` is referenced explicitly by the console (version pinned in `backend/Directory.Packages.props`): the SDK image does not restore it implicitly and `_framework/blazor.web.js` would 404. When bumping the SDK image tag, bump the package to the `Microsoft.AspNetCore.App.Ref` version of the image (`DEPLOY_TROUBLESHOOTING.md`).

## Deploy mirror (`deploy` branch)

Coolify does not fetch submodules, so it builds the branch `deploy`: `.github/workflows/sync-deploy-branch.yml` copies the deployable subset of `main` (including `frontend/`) plus the needed paths of the framework pin (`FRAMEWORK_PATHS`) as plain files and force-pushes it. No secrets: the framework repo is public and fetched anonymously, the push uses the built-in `GITHUB_TOKEN`. Details: `backend/Tools/deploy/COOLIFY.md` § Deploy mirror.

## Env vars from Coolify

```
DB_HOST DB_PORT DB_NAME DB_USER DB_PASSWORD    # pgbouncer + connection strings
CONSOLE_TOKEN                                  # console login (required, secret)
SOUNDCLOUD_AUTH SOUNDCLOUD_PROXY               # optional
```

Everything else is literal in the compose. Secrets are marked Secret in the Coolify UI.

## docker-compose.local.yaml overlay

Used together with `docker-compose.yaml` for local smoke tests of the services mode:

```bash
./tools/scripts/publish-local.sh     # dotnet publish -> publish/<Service>/
docker compose --env-file backend/Tools/deploy/.env.local \
  -f backend/Tools/deploy/docker-compose.yaml -f backend/Tools/deploy/docker-compose.local.yaml up --build -d
```

It swaps the Dockerfile for `Dockerfile.prebuilt`, replaces the external networks with local bridges (create `observability` once: `docker network create observability`) and maps host ports 7100 (meta), 7102 (console), 7103 (frontend). These are not dev-cluster ports.

## Coolify application configuration

See `backend/Tools/deploy/COOLIFY.md`: Build Pack Docker Compose, Git Branch `deploy`, Base Directory `/backend/Tools/deploy`, Compose Location `/docker-compose.monolith.yaml` (services mode `/docker-compose.yaml`), Domains empty, no `--privileged`.

## Why dev and prod are split

`aspire run` runs services through `dotnet run` (Debug regardless of `--configuration Release`, Aspire bug #13659), adds AppHost + dcp overhead and needs a nested Docker daemon (`--privileged`) in a deploy container. `aspire publish` yields only a scaffold without Dockerfiles or Traefik labels. So prod is a hand-written compose with Release images, and the monolith keeps the idle footprint of the five roles in one process (~240 MB RSS measured locally, workstation GC).
