# Post Radio

Post Radio is a web radio at [post-radio.ru](https://post-radio.ru). You open the page, pick a playlist and listen while a slideshow of images runs behind the player. You can pause, skip a track or change the volume.

![Post Radio](docs/preview.webp)

## Stack

- .NET 10, Orleans, PostgreSQL with PgBouncer
- Blazor Server for the player and the admin console
- Aspire for local development, Docker Compose on Coolify for production
- xUnit v3 on Microsoft Testing Platform

## Services

| Service | Project | Role |
|---------|---------|------|
| `silo` | `Orchestration/Silo` | Hosts Orleans grains and their state |
| `coordinator` | `Orchestration/Coordinator` | Tracks the deploy epoch and signals when the cluster is ready |
| `meta` | `Orchestration/MetaGateway` | HTTP API for the player: playlists, songs, audio, images, listener heartbeats |
| `frontend` | `Frontend` | The public player |
| `console` | `Orchestration/ConsoleGateway` | Admin console, protected by `CONSOLE_TOKEN` |
| `migrator` | `Tools/DeploySetup` | Applies database migrations before the cluster starts |

Grains keep their state as `jsonb` in PostgreSQL. Audio files and images sit on a shared volume under `MediaStorage__RootPath`.

## Repository layout

```
backend/
  Cluster/          deploy epoch, coordination, service discovery
  Common/           reactive primitives (Lifetime, EventSource, Viewable*), storage helpers
  Infrastructure/   Orleans state, grain storage, messaging, metrics, logging
  Meta/             domain logic: playlists, songs, images, online listeners
  Frontend/         public player
  Console/          admin console pages
  Orchestration/    Aspire AppHost and service entry points
  Tools/            tests, benchmarks, deploy files
tools/              scripts and song metadata
```

## Running locally

You need the .NET 10 SDK and Docker. Aspire starts PostgreSQL 17 and PgBouncer in containers and runs the services next to them.

```bash
dotnet run --project backend/Orchestration/Aspire/Aspire.csproj --launch-profile http
```

The console accepts `local-dev-token` in development. To pass SoundCloud credentials or a SOCKS5 proxy, set `Audio__SoundCloudAuthorization` and `Audio__Socks5Proxy` in your environment.

## Tests

```bash
dotnet test backend/Tools/Tests/Tests.csproj
dotnet test backend/Tools/Tests/Tests.csproj -- --filter-class "*OnlineTrackerTests"
```

Integration tests start an Orleans test cluster and a PostgreSQL container through Testcontainers, so Docker has to be running.

## Production

Coolify builds the `deploy` branch (a mirror of `main` made by a GitHub workflow) with `backend/Tools/deploy/docker-compose.monolith.yaml`. The compose file runs the migrator, then one `backend` container that hosts the silo, coordinator, meta, console and the site. Traefik routes public traffic to the site, `meta` and `console`. [`COOLIFY.md`](backend/Tools/deploy/COOLIFY.md) lists the environment variables and setup steps.
