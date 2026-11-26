## Framework migration (v0.18.2) and monolith deploy

### What was done
- Framework is a submodule `tools/framework` pinned to `v0.18.2`; the old copies `backend/{Common,Infrastructure,Cluster}`
  and the 33 framework files of `backend/Console` are deleted; game code (Meta, Frontend, Console.Game) is on the framework API.
- Roles split into libraries (`<Role>Host.Build`) + exes `Orchestration/Services/<Role>`; new `Orchestration/Monolith`
  (`MonolithRunner`, 5 hosts in one process) and `GameComposition` (`GameRoles`, `GameModule`).
- Prod runs the monolith without aspire-dashboard / resource-service; logs and traces go to the observability stack of firstvds
  (skill `backend-logs`). Dev keeps `aspire run` (AppHost SDK 13.6.4).
- Shared skills are links into the framework; framework-owned docs removed from `.claude/docs`. Tests 66/66.
- Code: one commit `79888c2` on main (477 files); framework repo commit `0ccb17cc` (deploy/registry.json, deploy/CLAUDE.md).

### Key files
- `backend/Orchestration/Monolith/Program.cs`, `backend/Orchestration/GameComposition/GameModule.cs`
- `backend/Orchestration/MetaGateway/Presence/ListenerPresence.cs` (heartbeat -> framework online tracker)
- `backend/Tools/deploy/docker-compose.monolith.yaml` (ports 8081-8085, Traefik labels), `backend/Orchestration/Dockerfile`
- `.github/workflows/sync-deploy-branch.yml` (mirror `main` -> `deploy` with the framework files)
- `.claude/docs/DEPLOY.md`, `.claude/docs/DEPLOY_TROUBLESHOOTING.md`, `backend/Tools/deploy/COOLIFY.md`

### Notes
- Prod: Coolify app `mgo7n5r8ych8ssfb19gi4i29` (firstvds), branch `deploy`, base `/backend/Tools/deploy`, compose
  `/docker-compose.monolith.yaml`, Domains empty (routing by compose labels), auto-deploy ON. Volumes `media-data`,
  `console-keys` reused. Env: DB_*, CONSOLE_TOKEN, SOUNDCLOUD_*; ASPIRE_TOKEN / OTEL_API_KEY deleted.
- Rollback anchor: branch `pre-framework` = `1cef641` (old services compose `/docker-compose.yaml`, branch setting `main`).
  DB backup before the switch: `/root/backups/post-radio/post-radio-postgres-20261126T210605Z.dump` on firstvds.
- User decisions: online -> framework tracker (`Meta/Online` deleted, `online/daily_metrics` history not migrated);
  heap diagnostics deleted (the framework console heap button has no responder - framework gap); dev ports +400
  (dashboard 7500, meta 7501, console 7503, pg 9832); `RestoreInvalidSongMarks` dropped (prod had no lost `IsValid=false`,
  the 14 rows without the key are pre-`Id(7)` tracks on air; the framework serializer stores `false` now); mirror
  workflow without a token (framework repo is public).
- `FrontendOptions` keeps `namespace Cluster.Configs` (stored `$type`); `MediaStorage__RootPath` is required.
- Open: Coolify still lists generated `SERVICE_FQDN_*` / `SERVICE_URL_*` of the old services (unused); `pre-framework`
  can be deleted once the user is sure.
