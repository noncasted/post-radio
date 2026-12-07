# Telemetry & Logging

Local (dev) telemetry files are stored in `backend/.telemetry/` (gitignored by the `.telemetry/` line of `.gitignore`).
Production logs and traces go over OTLP to the observability stack of the host and are read with the `backend-logs` skill.

The writers are code of the framework; their contract (`AddTelemetryDefaults`, OTLP endpoints, the monolith):
`tools/framework/.agents/docs/BACKEND_INFRASTRUCTURE.md`, `tools/framework/.agents/docs/BACKEND_CLUSTER.md`.

## Directory Structure

```
backend/.telemetry/
  logs/             — backend file logs, one file per service (all levels including Trace)
  metrics/          — metrics snapshots, one JSON per role
  heap-reports/     — heap reports saved from the Console Monitoring page
```

## Shared Utility

`tools/framework/backend/Infrastructure/TelemetryPaths.cs`:
- `FindProjectRoot()` — walks up from `AppContext.BaseDirectory` looking for `.git` (a directory, or a `gitdir:` file of a
  worktree / submodule)
- `GetTelemetryDir(subfolder)` — returns `<root>/backend/.telemetry/{subfolder}`, creates it if needed; `null` when no
  `.git` is found (a deployed container)
- `RequireTelemetryDir(subfolder)` — the same, but throws without `.git` (dev-only writers)

Every writer resolves its folder through it, never a path of its own (`CLAUDE_MISTAKES.md` lesson 4).

## Backend File Logs (`backend/.telemetry/logs/`)

**Writer:** `tools/framework/backend/Infrastructure/Logging/FileLoggerProvider.cs`

- Registered by `builder.AddTelemetryDefaults()` of the framework (called in `AddServiceDefaults` of
  `backend/Orchestration/Extensions`) only in the Development environment (Aspire)
- Minimum level: **Trace** (all levels written to file)
- Output: `{service name}.log` (e.g. `silo.log`, `metagateway.log`), append mode
- Format: `[timestamp] [TRC/DBG/INF/WRN/ERR/CRT] [category] message`
- Logs go to both Aspire (OpenTelemetry) and file simultaneously
- Prod has no Aspire dashboard and no file logs: logs and traces go over OTLP to the observability stack of the host, read with the `backend-logs` skill (`backend/Tools/deploy/COOLIFY.md` § Telemetry)

## Metrics (`backend/.telemetry/metrics/`)

**Writer:** `tools/framework/backend/Cluster/Monitoring/MetricsSnapshotService.cs`

- Dev only (`AddMetricsSnapshots`); in other environments metrics go through OpenTelemetry only
- Output: `metrics_{role}.json` by `IServiceEnvironment.Tag` (e.g. `metrics_silo.json`, `metrics_metagateway.json`)
- Contains counters, histograms with min/max/avg/sum
