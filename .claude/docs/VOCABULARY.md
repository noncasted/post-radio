# Vocabulary Index

Единая терминология. При сомнении — используй основной термин из этого списка.

Общие термины фреймворка (Lifetime, EventSource, ViewableProperty, Grain, State\<T\>, StateCollection, messaging) описаны в
доках фреймворка: `tools/framework/.claude/docs/COMMON_LIFETIMES.md`, `COMMON_REACTIVE_BASICS.md`, `COMMON_ORLEANS.md`,
`MESSAGING.md`. Здесь - только основные термины и то, что есть лишь в post-radio.

## Reactive (backend)

Реализация: `tools/framework/common/Reactive` (assembly `Framework.Common`, namespace `Internal`; до фреймворка - `Common.Reactive`).

| Concept | Primary Term | Aliases | Doc / folder |
|---------|--------------|---------|--------------|
| Managed lifetime | Lifetime | IReadOnlyLifetime, scope lifetime | COMMON_LIFETIMES.md |
| Lifetime termination | Terminate | End, dispose, cleanup | COMMON_LIFETIMES.md |
| Parent-child lifetime | Lifetime hierarchy | Nesting | COMMON_LIFETIMES_PATTERNS.md |
| Auto-cleanup subscription | Lifetime-scoped subscription | Auto-unsubscribe | COMMON_LIFETIMES.md |
| Fire event | Invoke | Emit, send, signal | — |
| Observable event | EventSource | Event stream | `tools/framework/common/Reactive/Events/` |
| Value + lifetime | LifetimedValue | State container | `tools/framework/common/Reactive/Events/` |
| Observable property | ViewableProperty | Reactive property | `tools/framework/common/Reactive/DataTypes/` |
| Observable list | ViewableList | Reactive list | `tools/framework/common/Reactive/DataTypes/` |
| Observable dictionary | ViewableDictionary | Reactive map | `tools/framework/common/Reactive/DataTypes/` |
| Future-only subscription | Advise | Subscribe to future events | — |
| Immediate + future subscription | View | Subscribe with initial callback | — |

## Orleans

Подробно: `tools/framework/.claude/docs/COMMON_ORLEANS.md`, доставка сообщений - `MESSAGING.md`.

| Concept | Primary Term | Notes |
|---------|--------------|-------|
| Distributed actor | Grain | `IGrainWithGuidKey` / `IGrainWithStringKey` / `IGrainWithIntegerKey` (`ISong`) |
| Grain state | State<T> | Inject via `[State]` attribute, implements `IStateValue` |
| Cross-grain transaction | InTransaction | Use `orleans.InTransaction(...)` for atomicity |
| Transactional method | [Transaction] | Only on interface methods called inside InTransaction |
| Persistent collection | StateCollection<TKey, TValue> | Loads from DB, syncs via messaging |
| Orleans access facade | IOrleans | Central entry point — `GetGrain`, `InTransaction`, `Serializer` |
| Push update to subscribers | PushTransactionalQueue | Via `IMessaging`; listen - `ListenDurableQueue` (was `ListenQueue`), needs a Lifetime |
| Grain activation callback | OnActivateAsync | First call after idle |
| Grain deactivation callback | OnDeactivateAsync | Throw to keep grain alive |
| Re-entrant grain | `[Reentrant]` | Required for grains forwarding to observers (`CLAUDE_MISTAKES.md` lesson 2) |

## Deploy Epoch

Код: `tools/framework/backend/Cluster/Deploy`, контракт - `tools/framework/.agents/docs/BACKEND_CLUSTER.md`.

| Concept | Primary Term | Description |
|---------|--------------|-------------|
| Cluster deploy identity | DeployId | Random Guid на каждый старт координатора; ключ для epoch-scoped grains |
| Deploy source of truth | IDeployManagement | Persistent grain (key=DeployId) с LastHeartbeat + CoordinatorReady |
| Deploy members store | IServiceDiscoveryStorage | Persistent grain; `Update(overview)` = upsert + stale prune + snapshot |
| Deploy identity pipe | DeployIdPipe | RuntimePipe: сервисы спрашивают текущий DeployId при старте |
| Scoped epoch lifetime | DeployLifetime | Дочерний lifetime внутри IDeployContext, терминируется на смене epoch |
| Epoch-aware component | IDeployAware | `OnDeployChanged(newId, lifetime)` — пересоздать подписки |
| Deploy-scoped persistent sync | DeploymentState\<T\> | Заменил LiveState; канал включает DeployId |
| Epoch watchdog | DeployHealthChecker | Hosted service, опрашивает pipe + heartbeat |
| Old-deploy cleanup | IDeployCleanup | Удаляет state rows для всех DeployId ≠ текущего |

Подписка, которая должна жить ровно одну эпоху кластера, привязывается к `DeployLifetime`:

```csharp
public async Task OnDeployChanged(Guid deployId, IReadOnlyLifetime deployLifetime)
{
    // умрёт сама при следующем рестарте кластера
    await _messaging.ListenDurableQueue<MyUpdate>(deployLifetime, queueId, OnUpdate);
}
```

## Aspire / Deploy

| Concept | Primary Term | Notes |
|---------|--------------|-------|
| Dev orchestrator | Aspire AppHost + dcp | `backend/Orchestration/Aspire/Program.cs` — **только dev** |
| Prod orchestrator | Docker Compose + Coolify Traefik | `backend/Tools/deploy/docker-compose.monolith.yaml` (запасной режим - `docker-compose.yaml`, сервисами) |
| Monolith | один процесс `Monolith.dll` (`backend/Orchestration/Monolith`), все роли - хосты на своих портах | prod-режим; 8081 meta, 8082 console, 8083 site, 8084 silo, 8085 coordinator |
| MonolithRunner / MonolithHost | раннер фреймворка и хост одной роли внутри монолита | `tools/framework/.agents/docs/BACKEND_CLUSTER.md` § Monolith |
| Services/\<Role\> | exe каждой роли: `backend/Orchestration/Services/<Role>/<Role>.Service.csproj` | Silo, Coordinator, MetaGateway, ConsoleGateway, Frontend; библиотеки ролей - `Orchestration/<Role>`, сайт - `backend/Frontend` |
| Deploy mirror | ветка `deploy`, генерируется `.github/workflows/sync-deploy-branch.yml` из `main` (+ submodule как обычные файлы) | Coolify собирает её; руками не коммитить; без секретов (фреймворк публичный) |
| PgBouncer (dev) | Aspire sidecar | `PgBouncerFactory` |
| PgBouncer (prod) | Compose service | First-class resource |
| Migrations (prod) | migrator init-container | `DeploySetup` |
| Migrations (dev) | PostResourcesSetup.Run | Вызывается из AppHost до старта silo (и значит всех ролей) |
| Dev cluster ports | набор +400 | dashboard 7500, meta 7501, console 7503, coordinator 6401, silo 6402, frontend 5200, pg 9832, pgbouncer 9833 |

## Audio

| Concept | Primary Term | Notes |
|---------|--------------|-------|
| Imported audio lock | `IsLoadingOverridden` | Audio imported outside the SoundCloud loader (console upload, YouTube, local client). Load / redownload / duration repair must not replace the file |
| Playable local file | `IsLoaded` + `IsValid` + duration ≥ 31s | Playback gate; not a lock against overwrite |
| Session preview | `IsSnipped` | SoundCloud served a 30s preview for this session; retry is allowed |
| Import origin | `AudioSource` / `YouTubeUrl` | Where the file came from; UI badge `imported` maps to `IsLoadingOverridden`, not to `AudioSource` |

## Правила (не использовать синонимы)

- Не смешивать: `Lifetime` vs `Token` (token — часть lifetime, не синоним).
- Не смешивать: `Advise` vs `View` (разное поведение при старте).
- Не смешивать: `EventSource` vs `ViewableProperty` (событие vs состояние).
- Не смешивать: `State<T>` vs `StateCollection<K,V>` (один vs множество).
- Не смешивать: `Aspire` vs `Coolify` (dev vs prod orchestrator — разные среды).
- Не смешивать: `IsLoadingOverridden` vs `IsLoaded` vs `IsValid` vs `IsSnipped` vs `AudioSource`.
- В одном ответе используй один и тот же термин.
