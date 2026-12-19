# Coolify deployment

Production is one Coolify application (Docker Compose build pack) with two compose locations of the same repository, both in the base directory `/backend/Tools/deploy`:

| Mode | Compose Location | When |
| --- | --- | --- |
| Monolith (normal) | `/docker-compose.monolith.yaml` | always; one container `backend` runs every role |
| Services (fallback) | `/docker-compose.yaml` | rollback / debugging a single role; one container per role |

Coolify builds Release Docker images on its own host and runs the stack through Docker Compose: no `aspire run`, no nested Docker daemon, no privileged deploy container. There is no Aspire dashboard in the deploy: logs and traces go to the observability stack of the host (see [Telemetry](#telemetry)).

## Monolith mode

```text
Coolify Docker host + Traefik (TLS)
├── pgbouncer          (DB sidecar, DB_HOST=<managed Postgres>)
├── migrator           (one-shot: Orleans schema, state/audit/benchmark tables)
└── backend            (Orchestration/Monolith: silo, coordinator, meta, console, site in ONE process)
volumes: media-data (/app/media), console-keys (/root/.aspnet/DataProtection-Keys)
```

`backend` is the `monolith` target of `backend/Orchestration/Dockerfile`, entry `dotnet Monolith.dll` (`MonolithRunner` of the framework, `tools/framework/.agents/docs/BACKEND_CLUSTER.md` § Monolith). One port per host:

| Host | Port | Public domain (Traefik labels of `backend`) |
| --- | --- | --- |
| meta | 8081 | `meta.post-radio.ru`, `hide.post-radio.ru`, `hide.post-radio.com` (закрытый плеер) |
| console | 8082 | `console.post-radio.ru` |
| frontend (site) | 8083 | `post-radio.ru`, `www.post-radio.ru`, `post-radio.com`, `www.post-radio.com` |
| Галерея | 8083 | `pictures.post-radio.ru`, `pictures.post-radio.com` |
| silo | 8084 | - |
| coordinator | 8085 | - |

- Пока радио на паузе, публичные домены отдают заглушку, галерея и публичный API закрыты. В монолите `PrivateRadio__Enabled=true` включает вход на `hide.post-radio.ru` и `hide.post-radio.com` по `CONSOLE_TOKEN`. Передавайте ключ только в форме входа. Для плеера используется отдельная сессия.
- Coolify keeps one port per service, so the compose carries the Traefik routers itself (labels of `backend`: http redirect + https routers, resolver `letsencrypt`, network `post-radio-production`). **The Domains of `backend` stay empty** in Coolify. Another host - edit the labels in the compose.
- Healthcheck: `/ready` of all five ports; the container is healthy when all hosts are. A failing host stops the process (`restart: unless-stopped` restarts it); SIGTERM stops every host and exits 0 (`stop_grace_period: 30s`).
- `DOTNET_gcServer=0` (workstation GC, less idle memory); `SERVICE_NAME=post-radio` is the `service.name` of spans and metrics, the logs carry the role.
- The site proxies `/api` to meta and the console reaches meta by `services__meta__http__0=http://localhost:8081`.
- `console-keys` and `media-data` are the same volume names as in the services compose, so data and cookies carry over between the modes (the console sets the application name `post-radio-console`).

Галерея открывается в корне обоих поддоменов, локально на `/pictures/`. Ссылка `/#<guid>` использует идентификатор грейна `ImageMetadata`. В каталог входят только активные файлы. На старте Meta синхронизирует их с грейнами.

Радио и галерея делят лимит на IP в одном процессе frontend. С 50-го запроса за 5 секунд сервер отвечает HTTP 429 без очереди. Проверки здоровья исключены. Порт 8083 доступен только через Traefik, который передаёт адрес клиента через `X-Forwarded-For`. Для прямого доступа к Meta отдельный лимит задают метки Traefik.

## Coolify application settings

- **Build Pack:** Docker Compose
- **Git Branch:** `deploy` (the mirror, see [Deploy mirror](#deploy-mirror); `main` has the framework as a submodule that Coolify does not fetch)
- **Base Directory:** `/backend/Tools/deploy` (the folder of the composes: Coolify runs `docker compose` with it as the project directory, and `build.context: ../../..` of the composes resolves to the repository root only from there, `DEPLOY_TROUBLESHOOTING.md` § `lstat /backend`)
- **Docker Compose Location:** `/docker-compose.monolith.yaml` (relative to the base directory; services mode: `/docker-compose.yaml`)
- **Domains:** empty for every service (the labels route)
- **Custom Docker Options:** empty (no `--privileged`)
- **Destination Network:** `post-radio-production` (external; the name is in the compose and in `traefik.docker.network`)

Prerequisites on the host: the Destination network `post-radio-production` with Postgres and `coolify-proxy` on it, and the external network `observability` of the logs and traces stack (`tools/framework/.agents/docs/OBSERVABILITY.md`). Without either, `docker compose up` fails on the external network.

Switching modes: change the Compose Location, deploy once (Coolify loads the compose of that deploy), keep Domains empty in the monolith. Old containers of the other mode are removed by Coolify.

## Deploy mirror

Coolify does not fetch git submodules, so it builds the orphan branch `deploy`, generated by `.github/workflows/sync-deploy-branch.yml`:

- trigger: push to `main` that touches `backend/**`, `frontend/**`, `tools/metadata/**`, `tools/framework`, `.dockerignore`, `.editorconfig` or the workflow itself; or `workflow_dispatch`. A push that touches none of them does not redeploy;
- content: `MIRROR_PATHS` of this repository + the framework at the commit `main` pins, as plain files, only `FRAMEWORK_PATHS` under `tools/framework/` (`backend shared common`, root props, `global.json`, `client/core/Analyzers/Framework.Analyzers.dll`);
- the branch is force-pushed from a fresh repository: never commit to `deploy` by hand;
- no secrets: the framework repository `noncasted/framework` is public and is fetched anonymously; the push of `deploy` uses the built-in `GITHUB_TOKEN` (`permissions: contents: write`);
- while the application is on `deploy`, the push of the branch triggers the Coolify webhook, so a workflow run is a deploy;
- a build file missing from the mirror shows up as `CS0006` in the Coolify build: add the path to `FRAMEWORK_PATHS` (`DEPLOY_TROUBLESHOOTING.md`).

## Environment variables

Set these in Coolify; mark secrets as secret values. Only variable names are listed here.

| Name | Purpose |
| --- | --- |
| `DB_HOST` | Coolify-internal hostname of the managed Postgres resource |
| `DB_PORT` | Postgres port, optional, default `5432` |
| `DB_NAME` | Database name |
| `DB_USER` | Database user |
| `DB_PASSWORD` | Database password (secret) |
| `CONSOLE_TOKEN` | Admin login token for `/login?token=...` (secret; **required**, the compose fails without it) |
| `TELEGRAM_BOT_TOKEN` | Необязательный секрет от @BotFather. Добавьте бота в @posttradio администратором с правом публикации сообщений. После изменения секрета переразверните приложение. Без токена автопубликация отключена. |
| `CHAT_OPENCODE_GO_API_KEY` | Go API key for chat moderation (secret). Chat publishes immediately and removes messages that Go blocks in the background. Messages stay visible if the key is blank or Go cannot return a verdict. Enable Global regions in OpenCode Console to use DeepSeek V4.1 Flash. |
| `SOUNDCLOUD_PROXY` | Optional SOCKS5 proxy for SoundCloud traffic. Set it when tracks download as 30s previews: SoundCloud resolves streaming rights by request region and reports `policy=SNIP` for tracks not licensed where the deploy runs. |
| `SOUNDCLOUD_AUTH` | Optional full `Authorization` header, e.g. `OAuth <token>`. Authenticates the session but does not lift regional restrictions (secret). |

For local Aspire, set `Parameters:chat-opencode-go-api-key` in the AppHost's .NET user secrets.

Removed with the Aspire dashboard: `ASPIRE_TOKEN`, `OTEL_API_KEY` (delete them in Coolify).

Both SoundCloud variables default to blank, which means anonymous and direct. The first line of every playlist load or redownload run prints the resolved session (`proxy=`, `geo=`, `probedTrackPolicy=`), so a deploy can be checked against what SoundCloud actually sees.

Literals set by the compose (not Coolify variables), all validated at startup (fail fast, `DEPLOY_TROUBLESHOOTING.md`): `Orleans__ClusterId` / `Orleans__ServiceId` = `post-radio`, `Cors__AllowedOrigins=none` (the browser reaches meta only through the site `/api` proxy), `MediaStorage__RootPath=/app/media`, `Monolith__Hosts__<Tag>__Port`, `services__meta__http__0`. The compose passes both `postgres` and `ConnectionStrings__postgres`; keep both because the migrator and application helpers read different key shapes. The compose uses literals instead of `${NAME:-default}` because Coolify keeps the first default value it saw.

## Migrator

`migrator` is the image of `backend/Tools/DeploySetup/Dockerfile`; it runs before `backend` (`service_completed_successfully`) and exits. It creates the Orleans clustering schema and the state, audit, chat and benchmark tables. No data repair step is needed for the move to the framework serializer: production had no lost `IsValid = false` marks (song rows without the key are rows of valid tracks written before `[Id(7)]`), and the framework serializer stores `false` from now on.

## Telemetry

Logs and traces go to the observability stack of the host (the contract for the games: `tools/framework/.agents/docs/OBSERVABILITY.md`), read through the `backend-logs` skill (`prod logs post-radio ...`, `prod traces ...`). The compose sets it all, no Coolify variables: `OTEL_EXPORTER_OTLP_ENDPOINT=http://otlp:4318`, `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf` (VictoriaLogs rejects OTLP JSON), `OTEL_RESOURCE_ATTRIBUTES=service.namespace=post-radio,deployment.environment=production`, `Telemetry__ExportMetrics=false` (the stack stores no metrics). `backend` (and in the services mode every .NET service) joins `observability`; `backend` has `gw_priority: 100` on `post-radio-production`.

## Build model

Build context is the repository root (the mirror root on Coolify). `backend/Orchestration/Dockerfile` restores the project graph once; the services target publishes `backend/Orchestration/Services/<Role>/<Role>.Service.csproj` (`Silo`, `Coordinator`, `MetaGateway`, `ConsoleGateway`, `Frontend`; assembly = role name) and each service image copies its output by `ASSEMBLY_NAME`; the `monolith` target publishes `backend/Orchestration/Monolith/Monolith.csproj` (output `hosts/<Role>/` with each host's appsettings and coordinator `config.*.json`, `wwwroot/` for the console and `frontend/` for the public site). The standalone Frontend publish also includes `frontend/`. Both copy `tools/metadata/` next to the binaries.

For fast local smoke tests of the services mode, run `./tools/scripts/publish-local.sh` and include `docker-compose.local.yaml`; it switches every .NET image to `Dockerfile.prebuilt`.

## Services mode (fallback)

`docker-compose.yaml`: `pgbouncer`, `migrator`, `silo`, `coordinator`, `meta`, `console`, `frontend`, each on port 8080, domains set per service in the Coolify UI (`SERVICE_FQDN_<NAME>_8080`), same variables as above. Readiness order:

```text
pgbouncer ─┐
migrator ──┴─> silo ─> coordinator ─┬─> meta ─> frontend
                                   └─> console
```

`media-data` is mounted at `/app/media` for `silo`, `coordinator`, `meta` and `console`; `console-keys` at `/root/.aspnet/DataProtection-Keys` for the console (`user: root`).

## Local smoke test

Create `backend/Tools/deploy/.env.local` from `.env.example` (`DB_HOST=host.docker.internal` if Postgres runs on the host), create the network once (`docker network create observability`), then:

```bash
./tools/scripts/publish-local.sh

docker compose \
  --env-file backend/Tools/deploy/.env.local \
  -f backend/Tools/deploy/docker-compose.yaml \
  -f backend/Tools/deploy/docker-compose.local.yaml \
  up --build -d
```

Host ports of the local overlay: `meta` <http://localhost:7100>, `console` <http://localhost:7102>, `frontend` <http://localhost:7103>. These are ports of the compose smoke test only; the dev cluster (`aspire run`) uses 7500+ (`.claude/docs/DEPLOY.md`). The monolith compose can be built and run locally with the same `--env-file`; on a machine behind a VPN build with the host network (`DEPLOY_TROUBLESHOOTING.md`).

## Troubleshooting notes

- If containers cannot resolve the managed Postgres hostname, they are not on the same Coolify Destination network as Postgres. Verify the network name and the per-service `networks` entries.
- If Traefik routes to a dead or unreachable backend IP, keep `traefik.docker.network` pinned to the same external network used by all public services.
- If Blazor console buttons fail after redeploy, check that `console-keys` is mounted at `/root/.aspnet/DataProtection-Keys` and the container runs as `root`.
- Logs and traces: the `backend-logs` skill; more cases in `.claude/docs/DEPLOY_TROUBLESHOOTING.md`.

## Проверка SoundCloud перед добавлением в плейлист

Консоль принимает запросы `POST /console/api/audio/...` с заголовком `Authorization: Bearer <CONSOLE_TOKEN>`.
Без настроенного токена эти методы не регистрируются. Cookie от сайта консоли для них недостаточно.

```bash
curl -fsS https://console.post-radio.ru/console/api/audio/check \
  -H "Authorization: Bearer $CONSOLE_TOKEN" \
  --json '{"urls":["https://soundcloud.com/artist/track","https://soundcloud.com/artist/other"]}'
```

- `check` принимает `{"url":"..."}` или `{"urls":[...]}` с 1–25 прямыми HTTPS-ссылками на треки.
  Ответ содержит массив в порядке запроса. Для добавления выбирайте только `available: true`.
  Длительность `durationMs` измеряется по скачанному аудио. Проверка не меняет каталог и не публикует анонс.
  `preview` означает фрагмент, `no_progressive` — отсутствие подходящего прямого потока,
  `too_short` — не более 31 секунды, `incomplete` — запись короче заявленной более чем на две секунды.
  Результат зависит от региона и сессии сервера.
- `fetch` синхронизирует плейлисты и возвращает по каждому `success` и списки ID `created`, `updated`, `removed`.
- `load` скачивает недостающее аудио и запускает анонс в Telegram по правилам консоли.
  В ответе `tracks` содержит результаты попыток, `newTracks` — число новых треков для анонса.

Для `fetch` и `load` тело не требуется. Параметр запроса `?playlistId=<GUID>` ограничивает операцию одним
плейлистом. Без него операция охватывает все плейлисты. Одновременный запуск второй операции синхронизации
через API вернёт HTTP 409.
