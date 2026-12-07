# Trigger Keywords → Documentation

Быстрый поиск документации по ключевому слову. Используй при старте задачи.

Общие доки фреймворка лежат в `tools/framework/.claude/docs` (их таблица ключевых слов - `INDEX.md`, он импортирован в
`.claude/CLAUDE.md`). Ниже ссылки на них даны путём от этой папки.

---

## Orleans / Grains / State

**Keywords:** grain, IGrainWithGuidKey, IGrainWithStringKey, IGrainWithIntegerKey, State<T>, IStateValue, [GenerateSerializer], [Id(N)], [Transaction], StatesLookup, StateCollection, IOrleans, GetGrain, InTransaction, IStateStorage, jsonb, OnActivateAsync, OnDeactivateAsync, [Reentrant], observer

→ [COMMON_ORLEANS.md](../../tools/framework/.claude/docs/COMMON_ORLEANS.md)
→ Урок про observer-grain: [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md) lesson 2

---

## Messaging / Reactive (backend)

**Keywords:** IMessaging, PushTransactionalQueue, ListenDurableQueue, DurableQueue, RuntimeChannel, RuntimePipe, EventSource, LifetimedValue, ViewableProperty, ViewableList, ViewableDictionary, StateCollection.Updated, DeploymentState, Advise, View

→ [MESSAGING.md](../../tools/framework/.claude/docs/MESSAGING.md) + [COMMON_ORLEANS.md](../../tools/framework/.claude/docs/COMMON_ORLEANS.md) § Messaging
→ [COMMON_REACTIVE_BASICS.md](../../tools/framework/.claude/docs/COMMON_REACTIVE_BASICS.md)
→ Код: `tools/framework/common/Reactive/` (namespace `Internal`)

---

## Lifetime

**Keywords:** Lifetime, IReadOnlyLifetime, Terminate, Child, Intersect, TerminatedLifetime, DeployLifetime, resource scope, cleanup, disposal

→ [COMMON_LIFETIMES.md](../../tools/framework/.claude/docs/COMMON_LIFETIMES.md) + [COMMON_LIFETIMES_PATTERNS.md](../../tools/framework/.claude/docs/COMMON_LIFETIMES_PATTERNS.md)
→ DeployLifetime: [VOCABULARY.md](VOCABULARY.md) § Deploy Epoch

---

## Deploy Epoch

**Keywords:** DeployId, IDeployManagement, IDeployContext, IDeployAware, DeployIdPipe, DeployLifetime, DeploymentState, IServiceDiscoveryStorage, DeployHealthChecker, IDeployCleanup, cluster restart, coordinator ready, epoch

→ [VOCABULARY.md](VOCABULARY.md) § Deploy Epoch + [DEPLOY.md](DEPLOY.md) + [DEPLOY_TROUBLESHOOTING.md](DEPLOY_TROUBLESHOOTING.md)
→ Контракт: `tools/framework/.agents/docs/BACKEND_CLUSTER.md`

---

## Aspire / Docker / Coolify

**Keywords:** aspire run, Aspire AppHost, dcp, docker-compose, Coolify, Traefik, PgBouncer, DbUpstreamFactory, PgBouncerFactory, migrator, init-container, Dockerfile, DeploySetup, PostResourcesSetup

→ [DEPLOY.md](DEPLOY.md) — архитектура dev↔prod
→ [DEPLOY_TROUBLESHOOTING.md](DEPLOY_TROUBLESHOOTING.md) — проблемы при разворачивании
→ Логи прода: skill `backend-logs`; запуск dev-кластера: skill `start-cluster` / `control`

---

## Blazor Frontend Console

**Keywords:** Blazor, .razor, @inject, [Inject], UiComponent, ComponentBase, InvokeAsync, StateHasChanged, [Parameter, EditorRequired], LucideIcon, BbAlert, ToastService, NavigationManager, early return

→ [BLAZOR.md](../../tools/framework/.claude/docs/BLAZOR.md)

---

## Tests (xUnit v3)

**Keywords:** xUnit v3, Microsoft Testing Platform, UseMicrosoftTestingPlatformRunner, xunit.runner.json, filter-class, filter-method, filter-namespace, ITestOutputHelper, TestResults, UTF-16LE, get-test-log, IntegrationTestBase, OrleansTestClusterFixture

→ [TESTING.md](TESTING.md) + skill `.claude/skills/write-test/SKILL.md`
→ Бенчмарки (ClusterTestRoot, handle.Lifetime): skills `benchmark`, `benchmark-analyse`

---

## Telemetry / Logs / Metrics

**Keywords:** .telemetry, telemetry, metrics, MetricsSnapshotService, FileLoggerProvider, TelemetryPaths, OpenTelemetry, AddTelemetryDefaults, ServiceDefaultsExtensions

→ [TELEMETRY.md](TELEMETRY.md) + [LOGGING.md](../../tools/framework/.claude/docs/LOGGING.md)

---

## Code Style / Architecture

**Keywords:** member order, _camelCase, naming, TryGetValue, braces, inline init, collection init, fail fast, catch at boundary

→ [CODE_STYLE_FULL.md](../../tools/framework/.claude/docs/CODE_STYLE_FULL.md)
→ План фичи или рефакторинга: [ARCHITECTURE_PATTERNS.md](../../tools/framework/.claude/docs/ARCHITECTURE_PATTERNS.md), skill `plan-architecture`

---

## Audio / Songs

**Keywords:** IsLoadingOverridden, ImportAudio, Load audio, DownloadSong, InvalidTracksRedownload, TrackDurationRepair, SongLoadingOverriddenException, AudioSource, YouTubeUrl, IsSnipped, sync-audio, override-invalid-tracks, audio-dump, upload-only

→ [VOCABULARY.md](VOCABULARY.md) §Audio + [ERRORS.md](ERRORS.md) §Audio + [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md) lesson 6
→ Skill: `.claude/skills/override-invalid-tracks/SKILL.md` (`/override-invalid-tracks`)

---

## Vocabulary

**Keywords:** terminology, naming convention, synonyms, Advise vs View

→ [VOCABULARY.md](VOCABULARY.md)

---

## Self-Learning Log

**Keywords:** past mistake, lesson, anti-pattern, recurring error

→ [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md)
