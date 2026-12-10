# Post Radio

Post Radio is a web radio at [post-radio.ru](https://post-radio.ru). You open the page, pick a playlist and listen while a slideshow of images runs behind the player. You can pause, skip a track or change the volume.

![Post Radio](docs/preview.webp)

## Stack

- .NET 10, Orleans, PostgreSQL with PgBouncer
- HTML, CSS and JavaScript for the public site
- Blazor Server for the admin console
- Aspire for local development, Docker Compose on Coolify for production
- xUnit v3 on Microsoft Testing Platform

## Services

| Service | Project | Role |
|---------|---------|------|
| `silo` | `Orchestration/Silo` | Hosts Orleans grains and their state |
| `coordinator` | `Orchestration/Coordinator` | Tracks the deploy epoch and signals when the cluster is ready |
| `meta` | `Orchestration/MetaGateway` | HTTP API for playlists, audio, images, chat and listener presence |
| `frontend` | `Orchestration/Frontend` | Serves the public site and proxies `/api` to MetaGateway |
| `console` | `Orchestration/ConsoleGateway` | Admin console, protected by `CONSOLE_TOKEN` |
| `migrator` | `Tools/DeploySetup` | Applies database migrations before the cluster starts |

Grains keep their state as `jsonb` in PostgreSQL. Audio files and images sit on a shared volume under `MediaStorage__RootPath`.

## Repository layout

```
frontend/
  index.html        player and chat markup
  css/              site styles
  js/               playback, playlists, slideshow and chat
backend/
  Meta/             domain logic and Orleans grains
  Console/          admin console pages
  Orchestration/    Aspire AppHost, services, and production monolith
  Tools/            tests, benchmarks, and deploy files
tools/
  framework/        shared framework submodule
  scripts/          development scripts
  metadata/         song metadata
```

## Running locally

You need the .NET 10 SDK and Docker. Aspire starts PostgreSQL 17 and PgBouncer in containers and runs the services next to them.

```bash
dotnet run --project backend/Orchestration/Aspire/Aspire.csproj --launch-profile http
```

The radio site is available at [localhost:5200](http://localhost:5200). Its files are copied from `frontend/` when the service is built. The browser loads playlists and chat through the same-origin `/api` proxy.

The console accepts `local-dev-token` in development. To pass SoundCloud credentials or a SOCKS5 proxy, set `Audio__SoundCloudAuthorization` and `Audio__Socks5Proxy` in your environment.

## Tests

```bash
dotnet run --project backend/Tools/Tests/Tests.csproj
dotnet run --project backend/Tools/Tests/Tests.csproj -- --filter-class "*OnlineTrackerTests"
```

Integration tests start an Orleans test cluster and a PostgreSQL container through Testcontainers, so Docker has to be running.

## Production

Coolify builds the `deploy` branch (a mirror of `main` made by a GitHub workflow) with `backend/Tools/deploy/docker-compose.monolith.yaml`. The compose file runs the migrator, then one `backend` container that hosts the silo, coordinator, meta, console and the site. The mirror includes `frontend/`, and changes there trigger a new deploy. The monolith serves those files on port 8083. Traefik routes public traffic to the site, `meta` and `console`. [`COOLIFY.md`](backend/Tools/deploy/COOLIFY.md) lists the environment variables and setup steps.
