# Claude Code Instructions

## Overview

Backend-only проект на **.NET 10 + Orleans + Aspire (dev) / Docker Compose + Coolify (prod) + PostgreSQL + Blazor**
(Blazor для консольной админки, публичный сайт на HTML, CSS и JavaScript). Unity-клиента нет: `client/` и `shared/` в этом репозитории отсутствуют.

## Framework (`tools/framework`)

Общая база наших игр - git submodule `tools/framework` (pin - тег релиза, сейчас `v0.18.2`) со своими `CLAUDE.md`
(прочитай их перед любой правкой там).
- Базовые backend-проекты живут во фреймворке: `tools/framework/backend/Common`, `Infrastructure`, `Cluster`, `Console`
  (и `Session`, `Hosting`, `ClientTelemetry`, `MatchMetrics`, которые post-radio не использует); reactive-примитивы -
  `tools/framework/common` (assembly `Framework.Common`, namespace `Internal`; бывший `Common.Reactive`).
- Проекты игры ссылаются на них `ProjectReference` -> `../tools/framework/backend/...`; версии пакетов -
  `tools/framework/Directory.Packages.props`, его импортирует `backend/Directory.Packages.props`.
- Контракт каждой папки фреймворка (что игра регистрирует и на что может опираться) - в `CLAUDE.md` этой папки
  (`tools/framework/backend/Cluster/CLAUDE.md` - deploy epoch и монолит, `tools/framework/backend/Infrastructure/CLAUDE.md` -
  телеметрия, `tools/framework/backend/Console/CLAUDE.md` - консоль).
- Правка в `tools/framework` влияет на все игры: в задаче игры submodule не трогаем; изменение фреймворка - отдельная
  задача с коммитом и push внутри submodule, затем коммит нового pointer здесь. Обновление на новый релиз - skill
  `update-framework`.
- Общие skills - симлинки `.claude/skills/<name> -> ../../tools/framework/.claude/skills/<name>`; значения post-radio для
  них - `.claude/project-skills.md`, `.claude/control.json` (кластер), `.claude/code-audit.json`. Свои skills проекта -
  настоящие папки: `override-invalid-tracks`, `write-test`.

## Структура репозитория

- `backend/Meta/` — доменные grains игры: `Audio/` (songs, playlists, загрузка и импорт), `Images/`, `Media/`
  (`MediaStorage`), `Frontend/` (`FrontendOptions`, namespace `Cluster.Configs`), `Operations/` (`OperationProgress`);
  онлайн считает трекер фреймворка (`AddOnlineTracker`), своего `Online/` нет
- `frontend/` — публичный сайт радио: `index.html`, `css/`, `js/` и статические ресурсы
- `backend/Console/` — страницы радио в консоли фреймворка (assembly `Console.Game`): `Radio/`, `Home/`, `Actions/`
- `backend/Orchestration/` — `Aspire/` (dev-only AppHost); библиотеки ролей с `<Role>Host.Build` (`Silo`, `Coordinator`,
  `MetaGateway` с `Presence/ListenerPresence`, `ConsoleGateway`, `Frontend` для раздачи сайта и проксирования API); exe ролей `Services/<Role>` (+ `Services/Frontend`,
  `Services/Coordinator/config.*.json`) и `Roles.props`; `Monolith/` (`MonolithRunner`, все роли в одном процессе,
  prod); `GameComposition/` (`GameRoles`, `GameModule`); `Extensions/` (`AddServiceDefaults`, `ProjectsSetupExtensions`);
  `Dockerfile` (target `monolith`)
- `backend/Tools/` — `Tests/` (xUnit v3 + MS Testing Platform), `Benchmarks/`, `deploy/` (docker-compose.monolith.yaml, docker-compose.yaml, COOLIFY.md), `DeploySetup/` (migrator), `Generators/`
  (`StatesLookup`)
- `.github/workflows/sync-deploy-branch.yml` — зеркало `main` -> ветка `deploy` с файлами фреймворка (Coolify не тянет submodule)
- `backend/post-radio.slnx` — solution
- `tools/framework/` — submodule фреймворка (см. выше)
- `tools/scripts/` — скрипты (`get-test-log.sh`, `sync-audio.py`, `benchmark-*.sh`, `aspire-*.sh`)
- `backend/.telemetry/` (gitignored) — локальные logs, metrics

## Framework docs

Паттерны, общие для всех игр на фреймворке, - в `tools/framework/.claude/docs`. Индекс с ключевыми словами и
архитектурными принципами:

Прочитай `tools/framework/.claude/docs/INDEX.md` и `tools/framework/.claude/docs/ARCHITECTURE_PRINCIPLES.md` перед началом работы.

## Keyword → Documentation (FAST LOOKUP)

Доки этой игры - в `.agents/docs` (`docs/...` ниже — путь от `.agents/`); общие - по индексу выше, путь
`tools/framework/.claude/docs/...`.

| Keywords | Go to |
|----------|-------|
| grain, IGrainWithGuidKey, [Transaction], State\<T\>, IStateValue, [GenerateSerializer], [Id(N)], StatesLookup, AddStates, StateCollection, IOrleans, GetGrain, InTransaction, OnActivateAsync, OnDeactivateAsync, [Reentrant], jsonb, IStateStorage | tools/framework/.claude/docs/COMMON_ORLEANS.md |
| messaging, IMessaging, PushTransactionalQueue, ListenDurableQueue, DurableQueue, RuntimePipe, RuntimeChannel, queue subscription | tools/framework/.claude/docs/MESSAGING.md + COMMON_ORLEANS.md § Messaging |
| Lifetime, IReadOnlyLifetime, Advise, View, Terminate, Child, Intersect, TerminatedLifetime, memory leak | tools/framework/.claude/docs/COMMON_LIFETIMES.md, COMMON_LIFETIMES_PATTERNS.md |
| EventSource, LifetimedValue, ViewableProperty, ViewableList, ViewableDictionary, reactive, observable, namespace `Internal` | tools/framework/.claude/docs/COMMON_REACTIVE_BASICS.md + `tools/framework/common/Reactive/` |
| Blazor, razor, @inject, [Inject], UiComponent, ComponentBase, InvokeAsync, StateHasChanged, [Parameter], ToastService, LucideIcon, BbAlert, early return | tools/framework/.claude/docs/BLAZOR.md |
| member order, _camelCase, TryGetValue, braces, inline init, fail fast, code style | tools/framework/.claude/docs/CODE_STYLE_FULL.md |
| plan of a feature or a refactoring, analogue in this game | tools/framework/.claude/docs/ARCHITECTURE_PATTERNS.md + `.claude/project-skills.md` § architecture |
| DeployId, IDeployManagement, IDeployContext, IDeployAware, DeployIdPipe, DeployLifetime, DeploymentState, IServiceDiscoveryStorage, DeployHealthChecker, cluster restart, coordinator ready, epoch | docs/VOCABULARY.md (Deploy Epoch) + docs/DEPLOY.md + `tools/framework/backend/Cluster/CLAUDE.md` |
| aspire run, Aspire AppHost, dcp, docker-compose, Coolify, Traefik, PgBouncer, DbUpstreamFactory, PgBouncerFactory, migrator, Dockerfile, DeploySetup, PostResourcesSetup | docs/DEPLOY.md |
| deploy troubleshooting, prod broken, compose logs, pgbouncer error, migration failed | docs/DEPLOY_TROUBLESHOOTING.md + skill `backend-logs` |
| start cluster, stop, rebuild, ports of the dev cluster | skills `start-cluster`, `control` + `.claude/project-skills.md` § start-cluster |
| xUnit v3, Microsoft Testing Platform, UseMicrosoftTestingPlatformRunner, xunit.runner.json, filter-class, filter-method, ITestOutputHelper, TestResults, UTF-16LE, get-test-log, IntegrationTestBase, write a test | docs/TESTING.md + skill `write-test` |
| benchmark, ClusterTestRoot, handle.Lifetime | skills `benchmark`, `benchmark-analyse` |
| telemetry, metrics, logs, backend/.telemetry, FileLoggerProvider, MetricsSnapshotService, TelemetryPaths, OpenTelemetry | docs/TELEMETRY.md |
| audio, IsLoadingOverridden, ImportAudio, DownloadSong, redownload, sync-audio, invalid tracks | docs/VOCABULARY.md § Audio + docs/ERRORS.md § Audio + skill `override-invalid-tracks` |
| error lookup, why X fails, memory leak, build error, test error, deploy error | docs/ERRORS.md |
| terminology, naming, Advise vs View, primary terms | docs/VOCABULARY.md |
| common mistakes, past lessons, anti-patterns | docs/CLAUDE_MISTAKES.md |
| trigger keywords, documentation finder | docs/TRIGGERS.md |

## Архитектурная сводка

**Orleans grains** (подробно - `tools/framework/.claude/docs/COMMON_ORLEANS.md`):
- Состояние через `State<T>` + `[State]` constructor injection, типы реализуют `IStateValue` с `[GenerateSerializer]` и последовательными `[Id(N)]`.
- Регистрация state и коллекций - по § Adding New State и § StateCollection дока фреймворка.
- Транзакции — через `IOrleans.InTransaction(...)`; `[Transaction]` атрибут — только на методах интерфейса, вызываемых внутри транзакции.
- Grain, форвардящий на observer клиента, — обязательно `[Reentrant]` + `WaitAsync(timeout)` + discard observer на ошибке.

**Reactive (backend)**:
- `EventSource<T>`, `LifetimedValue<T>`, `ViewableProperty<T>`, `ViewableList<T>`, `ViewableDictionary<K,V>` живут в `tools/framework/common/Reactive/` (namespace `Internal`).
- Любая подписка (`Advise`, `View`, `ListenDurableQueue`) требует `Lifetime`, иначе утечка.
- Epoch-scoped подписки — на `DeployLifetime` из `IDeployContext`.

**Blazor** (подробно - `tools/framework/.claude/docs/BLAZOR.md`):
- `@inject` только в `@code` через `[Inject]`, не директивой.
- Страницы с реактивной подпиской наследуются от `UiComponent` — получают `OnSetup(IReadOnlyLifetime)`.
- Состояния грузятся с `early return` паттерном; коллекции рендерятся через отдельный компонент.

**Deploy**:
- Dev и prod **не делят runtime**. Dev — `aspire run` (`backend/Orchestration/Aspire/Program.cs`), prod — Docker Compose под Coolify (`backend/Tools/deploy/`).
- Prod **никогда** не запускает `Aspire/Program.cs`.
- Миграции в prod — отдельный `migrator` init-container.

## Critical Rules

1. **Не лезь внутрь `/bin` и `/obj`** — только исходники.
2. **Ответы и комментарии**: проза — по-русски, идентификаторы/код — по-английски.
3. **Без эмодзи** в коде и доках (в т.ч. галочек и крестиков — используй `OK:` / `WRONG:` или `[+]/[-]`).
4. **UTF-8**, в том числе для C#. Тестовые логи xUnit v3 — UTF-16LE, конвертируй через `tools/scripts/get-test-log.sh` перед чтением.
5. **.csproj — SDK-style**: новые `.cs` подхватываются glob-ом автоматически, вручную `<Compile Include>` **не нужен**. Если файл не попадает в сборку — проверь `Directory.Build.props` и `<Compile Remove>` в самом csproj.
6. **Не смешивай dev и prod deploy** — правка в `Aspire/Program.cs` не влияет на prod; правка в `docker-compose.monolith.yaml` / `docker-compose.yaml` не влияет на dev. См. docs/DEPLOY.md.
7. **Lifetime в тестах и бенчмарках** — в бенчмарках только `handle.Lifetime` / `handle.Lifetime.Child()`; в xUnit-тестах `Terminate()` гарантирован (`finally` / `DisposeAsync`). См. docs/CLAUDE_MISTAKES.md lesson 1.
8. **Observer-grain обязан быть `[Reentrant]`** + должен сбрасывать мёртвый observer. См. docs/CLAUDE_MISTAKES.md lesson 2.
9. **`tools/framework` не правится из задачи игры** — это submodule, общий для всех игр; см. § Framework.
10. **Обновляй knowledge base** — новый anti-pattern этой игры — в `docs/CLAUDE_MISTAKES.md` + `docs/ERRORS.md`; правило, верное для всех игр, — в доки фреймворка (отдельной задачей).
11. **При компакции контекста** сохраняй: Orleans grain pattern, правила Lifetime, список изменённых файлов, in-progress task state.
12. **Скиллы — исполняемые процедуры, а не справка** — `.claude/skills/**/SKILL.md` содержат runnable workflows. Если намерение пользователя совпадает с доменом скилла, выполняй его шаги немедленно. Не пересказывай и не анализируй содержимое файла как справку.
13. **Подбор фонов для радио** — перед подбором сверяй ссылки и хеши изображений с `docs/image-catalog.json`. Сразу после выбора пользователя записывай принятые изображения и их источники. После загрузки, архивации или восстановления обновляй сведения о файлах в хранилище.

## Full Documentation

**Этой игры (`.agents/docs`):**
- `docs/DEPLOY.md` — архитектура dev↔prod deploy
- `docs/DEPLOY_TROUBLESHOOTING.md` — проблемы и обходы при разворачивании
- `docs/TESTING.md` — xUnit v3 / Microsoft Testing Platform workflow
- `docs/TELEMETRY.md` — `backend/.telemetry/` структура, метрики, логи
- `docs/ERRORS.md` — таблица ошибок с причинами и фиксами
- `docs/VOCABULARY.md` — единая терминология (Deploy Epoch, Audio)
- `docs/CLAUDE_MISTAKES.md` — лог накопленных уроков
- `docs/TRIGGERS.md` — keyword → doc (дублирует таблицу выше, с дополнительными контекстами)

**Фреймворка (`tools/framework/.claude/docs`, индекс `INDEX.md`):** `COMMON_ORLEANS.md`, `MESSAGING.md`,
`COMMON_LIFETIMES.md`, `COMMON_LIFETIMES_PATTERNS.md`, `COMMON_REACTIVE_*.md`, `BLAZOR.md`, `CODE_STYLE_FULL.md`,
`API_DESIGN_FULL.md`, `ARCHITECTURE_PRINCIPLES.md`, `ARCHITECTURE_PATTERNS.md`, `DECISION_TREES.md`, `LOGGING.md`.
