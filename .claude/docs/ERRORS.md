# Errors & Fixes: Quick Lookup Table

Быстрый справочник типовых проблем в backend-проекте. Общие для всех игр правила - в доках фреймворка
(`tools/framework/.claude/docs`, индекс `INDEX.md`); здесь - симптомы, на которые натыкались в post-radio.

---

## Runtime / Memory

| Симптом | Причина | Как чинить |
|---------|---------|------------|
| `ArgumentNullException` в `Advise`/`View`/`ListenQueue` | `null` вместо Lifetime | Передай реальный Lifetime — см. [COMMON_LIFETIMES.md](../../tools/framework/.claude/docs/COMMON_LIFETIMES.md) |
| Callback срабатывает после удаления элемента коллекции | Подписка привязана к родительскому lifetime, а не к `item.Lifetime` | Используй `item.Lifetime` или `parent.Child()` |
| ViewableProperty View не даёт начального значения | Используется `Advise()` вместо `View()` | `View` = initial + future, `Advise` = future only |
| Observer callback блокирует всю grain-очередь на 50+ сек | Grain с `_observer` не `[Reentrant]` + dead-client | См. [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md) lesson 2: `[Reentrant]` + `WaitAsync(timeout)` + discard observer на ошибке |
| После `MarkCoordinatorReady()` своё же состояние читается 55 сек | Сам-себя ждёшь через только что стартовавший Orleans-клиент | Не опрашивай после локального `await`; см. [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md) lesson 3 |

---

## Чат

| Симптом | Причина | Как чинить |
|---------|---------|------------|
| Чат принимает «поц.панк» за ссылку | Фильтр адресов без протокола считал любое слово после точки доменной зоной | Сверять последнюю метку со списком зон IANA. См. [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md#lesson-7-домены-без-протокола-в-чате) |
| После перезагрузки сайта текст виден, запрос картинки чата возвращает HTTP 429 | Статика и API исчерпали общий лимит на IP | Проверить, что браузер повторяет загрузку через пять секунд, если сообщение ещё в чате. См. [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md#lesson-9-загрузка-вложений-чата-после-перезагрузки-страницы) |
| У сообщения с ником «Админ» виден ID слушателя | В нике могут быть похожие буквы другого алфавита, например греческая Α (U+0391) | Проверить `IsAdmin` и кодовые точки имени. Добавить вариант в тесты сервера и формы. См. [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md#lesson-10-подмена-букв-в-нике-администратора) |

---

## Orleans / State

| Симптом | Причина | Как чинить |
|---------|---------|------------|
| `[Id(N)]` конфликт при десериализации | Пропуск в нумерации или повторение | Сделай [Id] последовательными без разрывов; см. [COMMON_ORLEANS.md](../../tools/framework/.claude/docs/COMMON_ORLEANS.md) |
| State не загружается / падает на чтении | State не зарегистрирован | [COMMON_ORLEANS.md](../../tools/framework/.claude/docs/COMMON_ORLEANS.md) § Adding New State |
| `StateCollection` не синхронизируется | Нет `builder.AddStateCollection<...>()` | [COMMON_ORLEANS.md](../../tools/framework/.claude/docs/COMMON_ORLEANS.md) § StateCollection |
| jsonb payload не читается | Пишут в таблицу state в обход `IStateStorage` | Только `State<T>` / `IStateStorage` фреймворка; [COMMON_ORLEANS.md](../../tools/framework/.claude/docs/COMMON_ORLEANS.md) § Storage |
| `[Transaction]` атрибут — непонятно где ставить | На интерфейсе grain, только если вызывается внутри `InTransaction(...)` | [COMMON_ORLEANS.md](../../tools/framework/.claude/docs/COMMON_ORLEANS.md) § Grain Pattern |

---

## Tests (xUnit v3 / MS Testing Platform)

| Симптом | Причина | Как чинить |
|---------|---------|------------|
| `--filter "FullyQualifiedName~..."` игнорируется | Это синтаксис xUnit v2, убран в v3 | `backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-class "*SongTests"` ([TESTING.md](TESTING.md)) |
| `TestResults/*.log` нечитаемый (mojibake) | xUnit v3 пишет UTF-16LE | `tools/scripts/get-test-log.sh` → открывать `*.utf8.log` |
| `dotnet test`: "Testing with VSTest target is no longer supported" | .NET 10 SDK + Microsoft Testing Platform | Собери проект и запусти exe `Tests` ([TESTING.md](TESTING.md)) |
| Логи не создаются | Нет `UseMicrosoftTestingPlatformRunner` в csproj | Добавить `<UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>` + `<OutputType>Exe</OutputType>` |
| `xunit.runner.json` игнорируется | Не копируется в output | `<Content Include="xunit.runner.json" CopyToOutputDirectory="PreserveNewest"/>` |
| Тесты виснут | Deadlock / infinite loop / bad SQL / `Task.Delay` как синхронизация | Найти корень в коде, не увеличивать таймауты |
| Orphan Lifetime при падении теста | `new Lifetime()` без гарантированного `Terminate()` | Бенчмарк - `handle.Lifetime`; xUnit - `finally` / `DisposeAsync`; [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md) lesson 1 |

---

## Deploy / Infrastructure

| Симптом | Причина | Где смотреть |
|---------|---------|--------------|
| `aspire run` грузит Debug-сборки (~870 MB) | Баг Aspire #13659 | Это dev-only; prod собирается Release через Dockerfile |
| В prod не работает то, что работало локально | В prod `Aspire/Program.cs` вообще не запускается | См. [DEPLOY.md](DEPLOY.md) — правь `docker-compose.monolith.yaml` / `Dockerfile` |
| PgBouncer поведение отличается dev ↔ prod | Dev — Aspire `AddContainer` sidecar, prod — first-class compose service | [DEPLOY.md](DEPLOY.md) |
| Миграции не применились | В prod нужен отдельный init-container `migrator` (DeploySetup) | [DEPLOY.md](DEPLOY.md) + [DEPLOY_TROUBLESHOOTING.md](DEPLOY_TROUBLESHOOTING.md) |
| После смены compose в Coolify остались Domains старых сервисов; PATCH `docker_compose_domains: []` ничего не меняет | Coolify API принимает пустой список как no-op, `docker_compose_raw` - 422 | Не чистить через API: deploy перечитывает compose из git и сам убирает домены; auto-deploy выключать до push, меняющего compose ([DEPLOY_TROUBLESHOOTING.md](DEPLOY_TROUBLESHOOTING.md) § Switching the Coolify app) |

---

## Audio

| Симптом | Причина | Как чинить |
|---------|---------|------------|
| Веб-плеер остаётся на треке, а звук остановился | События готовности буфера и видимость вкладки сбрасывали отсчёт без движения позиции. Буферизация имела отдельный таймаут в 90 секунд | Следить за продвижением `audio.currentTime`. Отправлять `startup-timeout`, `buffering-timeout` или `progress-timeout` в `skip-report` и переходить к следующему треку |
| Load audio / redownload / duration repair перетирает импортированный mp3 | Путь не смотрит на `SongState.IsLoadingOverridden` | Не качать: `IsLoadCandidate(..., isLoadingOverridden)`, `DownloadSong` бросает `SongLoadingOverriddenException` до `SaveAudio`. Логи `SKIP-WARN … loading overridden` — ожидаемая политика, не ошибка |
| `AudioTrackValidation.IsLoadCandidate(...)` снова ставит импорт в очередь | Не передан `isLoadingOverridden` (default `false`) | Всегда передавай `state.IsLoadingOverridden` |
| Merge/SaveEdit сбрасывает защиту | `SongData` собран без `IsLoadingOverridden` | Копируй флаг как `SongMetadataMerge` / `SongsList.SaveEdit` |

---

## Build / .csproj

| Симптом | Причина | Как чинить |
|---------|---------|------------|
| Новый .cs не компилируется | (Обычно **не** проблема — у нас SDK-style, glob авто-подхватывает) | Проверь, что файл не под `<Compile Remove>`; что путь не исключён в `Directory.Build.props` |
| Тип из `Common.Reactive` не найден | Reactive-примитивы переехали во фреймворк | `using Internal;` (`tools/framework/common`, assembly `Framework.Common`) |
| `Newtonsoft.Json` vs `System.Text.Json` путаница | Orleans требует Newtonsoft — `OrleansJsonSerializer` / `JsonUtils.Settings` | Используй `JsonUtils.Settings` (`tools/framework/backend/Common/Extensions/JsonUtils.cs`) |
| Blazor `@inject` не работает | Директива `@inject` в разметке | Только `[Inject]` в `@code` блоке — см. [BLAZOR.md](../../tools/framework/.claude/docs/BLAZOR.md) § Rule 2 |

---

## Reactive / Messaging (backend)

| Симптом | Причина | Как чинить |
|---------|---------|------------|
| Подписчик queue не получает события | Тип push не совпадает с тем, что слушают (`PushTransactionalQueue` / `PushDirectQueue` vs `ListenDurableQueue`) | Согласуй тип push и listen; [MESSAGING.md](../../tools/framework/.claude/docs/MESSAGING.md) |
| `ListenDurableQueue` теряется после рестарта кластера | Привязан к глобальному lifetime, а не `DeployLifetime` | Подпишись в `IDeployAware.OnDeployChanged`, используй `deployLifetime` |
| Blazor страница не обновляется при изменении состояния | Используется `Advise` без `InvokeAsync(StateHasChanged)` | См. [BLAZOR.md](../../tools/framework/.claude/docs/BLAZOR.md) § Rule 4 |

---

## Использование таблицы

1. Нашёл симптом в первой колонке.
2. Прочитал причину.
3. Перешёл по ссылке в «Как чинить» за деталями.

Если паттерн новый — добавь строку и обнови [CLAUDE_MISTAKES.md](CLAUDE_MISTAKES.md).
