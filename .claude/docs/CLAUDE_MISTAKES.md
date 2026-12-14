# AI Self-Learning Log

Исторический лог ошибок и уроков — читать перед правками в deploy/Orleans/tests. Код уроков 2-3 теперь живёт во
фреймворке (`tools/framework/backend/Cluster`): правило остаётся, правка такого кода - задача фреймворка.

---

## Lesson 1: `new Lifetime()` в тестах и бенчмарках (CRITICAL)

### Ошибка
```csharp
// WRONG — orphan lifetime, не будет терминирован если тест бросит до Terminate()
var lifetime = new Lifetime();
balancer.Run(lifetime);
// ... логика теста ...
lifetime.Terminate(); // не выполнится если выше брошено исключение
```

### Правильно
```csharp
// CORRECT (бенчмарк, backend/Tools/Benchmarks) — handle.Lifetime авто-терминируется ClusterTestRoot
balancer.Run(handle.Lifetime);
// Нужен дочерний? handle.Lifetime.Child()

// CORRECT (xUnit-тест, backend/Tools/Tests) — класс наследует Fixtures/LifetimeTest, Dispose терминирует TestLifetime
balancer.Run(TestLifetime);
```

### Почему важно
`ClusterTestRoot` создаёт Lifetime на каждый тест и терминирует после `Run()` (успех или падение). `new Lifetime()` обходит это: при исключении подписки и фоновые циклы остаются висеть, текут ресурсы и влияют на следующие тесты.

### Правило
В бенчмарках никогда не `new Lifetime()` — только `handle.Lifetime` или `handle.Lifetime.Child()`. В xUnit-тестах - `TestLifetime`
базы `Fixtures/LifetimeTest` или lifetime фикстуры (`.claude/skills/write-test/SKILL.md`).

---

## Lesson 2: Observer-grain обязан быть `[Reentrant]`

### Ошибка
```csharp
// WRONG — non-reentrant grain держит observer reference
public class RuntimePipe : Grain, IRuntimePipe
{
    private IRuntimePipeObserver? _observer;

    public Task BindObserver(IRuntimePipeObserver observer) { _observer = observer; return Task.CompletedTask; }

    public async Task<TResponse> Send<TResponse>(object message)
    {
        // Вызов _observer.Send() блокирует 30 сек когда клиент мёртв.
        // Non-reentrant grain сериализует все вызовы → новый BindObserver ждёт
        // за каждым зависшим Send. Рестарт координатора = 50+ сек заморозки.
    }
}
```

### Правильно
```csharp
using Orleans.Concurrency;

[Reentrant]
public class RuntimePipe : Grain, IRuntimePipe
{
    public async Task<TResponse> Send<TResponse>(object message)
    {
        var observer = _observer; // snapshot
        try { return await observer!.Send<TResponse>(message).WaitAsync(timeout); }
        catch (Exception ex)
        {
            if (ReferenceEquals(_observer, observer)) _observer = null; // discard dead
            throw;
        }
    }
}
```

### Правило
- Любой grain, форвардящий вызовы на observer, у которого процесс-владелец может умереть, должен быть `[Reentrant]` + **сбрасывать** observer при ошибке Send.
- Один застрявший `_observer.Send(...)` на non-reentrant grain блокирует всю очередь — свежий `BindObserver` ждёт, пока Orleans по одному выгребет очередь через outer response timeout (50 сек).
- Orleans даёт отключённым клиентам ~65 сек grace — в течение этого окна grain всё ещё маршрутизирует callback'и на мёртвого клиента.

---

## Lesson 3: Не жди свою же state-запись

### Ошибка
```csharp
// Процесс координатора:
await _loop.OnLocalSetupCompleted(lifetime);    // grain.MarkCoordinatorReady() → true
// Потом симметрично с остальными сервисами:
await WaitCoordinatorReady();                    // опрашивает grain.GetState() 55 секунд
                                                 // пока не увидит CoordinatorReady=true
```

Orleans-клиент координатора только что рестартанул; силос маршрутизирует опрос через свежее подключение. Initialize/MarkCoordinatorReady прошёл (первый бёрст), но последующие чтения висят в транзиентном роутинге пока силос не выкинет предыдущего клиента (~65 сек grace). Остальные сервисы (со своими клиентами) видят `CoordinatorReady=true` мгновенно.

### Правильно
```csharp
if (_discovery.Self.Tag == ServiceTag.Coordinator)
{
    // Координатор только что сделал await grain.MarkCoordinatorReady() — уже true.
}
else
{
    await WaitCoordinatorReady();
}
```

### Правило
Процесс, только что сделавший await собственной записи в grain, не должен опрашивать его. Локальный `await` — уже подтверждение. Симметричный startup-код для координатора и участников провоцирует «координатор ждёт самого себя» и может маскировать роутинг-задержки Orleans на минуты.

---

## Lesson 4: Запомни файловую структуру .telemetry

См. [TELEMETRY.md](TELEMETRY.md). Частая ошибка — писать логи в произвольную папку; всё должно идти через `TelemetryPaths.GetTelemetryDir(subfolder)` фреймворка (`backend/.telemetry/<subfolder>`).

---

## Lesson 5: xUnit v3 filter syntax

См. [TESTING.md](TESTING.md). Частая ошибка — использовать `--filter "FullyQualifiedName~..."` (v2-синтаксис, тихо игнорируется в v3). Правильно — запускать собранный exe `backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-class "*ClassName"` (`dotnet test` на .NET 10 SDK не работает).

---

## Lesson 6: Не перекачивать `IsLoadingOverridden`

### Ошибка
Новый путь Load / `DownloadSong` / InvalidTracksRedownload / TrackDurationRepair качает SoundCloud и пишет `media/audio/{id}.mp3` без проверки `SongState.IsLoadingOverridden`. Импорт с консоли/YouTube затирается. `IsLoadCandidate(isLoaded, isValid, durationMs)` без четвёртого аргумента тоже тихо возвращает импорт в очередь (default `false`).

### Правильно
- `ImportAudio` вызывает `CompleteImport`, который сохраняет источник, длительность и `IsLoadingOverridden = true` одним обновлением.
- Кандидаты на качку: `AudioTrackValidation.IsLoadCandidate(..., state.IsLoadingOverridden)`.
- `DownloadSong` бросает `SongLoadingOverriddenException` **до** `SaveAudio`.
- Catch этого исключения не вызывает `SetValid(false)` и не трогает файл.
- Merge/`UpdateData` копируют флаг.

### Правило
Импортированный файл — источник истины. Любой новый download-path обязан смотреть на `IsLoadingOverridden` и обрабатывать `SongLoadingOverriddenException`.

---

## Lesson 7. Домены без протокола в чате

Шаблон «слово.слово» блокировал сообщения вроде «поц.панк». Для адреса без протокола `ChatLinks` сверяет
последнюю метку с локальной копией списка IANA. Международные зоны приводятся к ASCII через IDNA.
Копия хранится в `backend/Meta/Chat/tlds-alpha-by-domain.txt`. [Список зон IANA](https://data.iana.org/TLD/tlds-alpha-by-domain.txt)

---

## Lesson 8. Сторожевой таймер веб-плеера

`canplay`, `playing` и `timeupdate` могут приходить при неподвижной позиции. Для таймаута учитывай
продвижение `audio.currentTime`. Видимость вкладки сохраняй для диагностики, а таймер приостанавливай
при явной паузе пользователя.

---

## Lesson 9. Загрузка вложений чата после перезагрузки страницы

В `PublicRateLimit` статика сайта и запросы чата расходуют общий лимит на IP. При быстрой перезагрузке
страницы браузер может получить историю, а на запрос картинки получить HTTP 429. В `radio-chat-history.js`
загружай картинки по мере прокрутки и при ошибке повторяй запрос один раз через пять секунд, пока сообщение
есть в чате. Повторный снимок истории сохраняет существующие элементы и сам загрузку не возобновляет.

---

## Lesson 10. Подмена букв в нике администратора

Гость написал «Αдмин» с греческой альфой U+0391. Проверка учитывала только кириллическую и латинскую «А».
В `ChatNames` и `radio-chat-names.js` сравнивай ники после нормализации NFKD, без пробелов,
знаков форматирования и комбинируемых знаков. Проверяй похожие буквы в каждой позиции.
До нормализации отклоняй гостевые ники с U+202E, который меняет порядок букв при отображении.
Для старых гостевых сообщений применяй проверку при чтении. Роль автора задаёт только `IsAdmin`.

---

## Accumulation Log

| # | Дата | Файл | Ошибка | Урок | Статус |
|---|------|------|--------|------|--------|
| 1 | 2026-03 | Tests/* (ClusterTestRoot) | `new Lifetime()` вместо `handle.Lifetime` | Lifetime в тестах | Fixed |
| 2 | 2026-03 | Cluster/Coordination/RuntimePipe.cs (теперь фреймворк) | Non-reentrant observer-grain | `[Reentrant]` + discard | Fixed |
| 3 | 2026-04 | Cluster/Coordination/* (теперь фреймворк) | Координатор ждёт свою же запись | Локальный `await` = подтверждение | Fixed |
| 6 | 2026-08 | Meta/Audio/* | Load/redownload перетирает импортированный mp3 | `IsLoadingOverridden` + `SongLoadingOverriddenException` | Fixed |
| 7 | 2026-12 | Meta/Chat/ChatLinks.cs | Чат блокирует текст с точкой внутри слова | Сверять доменную зону адреса без протокола со списком IANA | Fixed |
| 8 | 2026-12 | frontend/js/radio-player.js | Таймаут зависшего трека сбрасывался без воспроизведения | Проверять продвижение позиции воспроизведения | Fixed |
| 9 | 2026-12 | frontend/js/radio-chat-history.js | После перезагрузки сайта вложение не появилось из-за HTTP 429 | Повторить загрузку один раз через пять секунд | Fixed |
| 10 | 2026-12 | Meta/Chat/ChatNames.cs | Гость выдал себя за администратора с помощью греческой альфы | Проверять похожие буквы после нормализации ника | Fixed |

---

## Процесс обновления

При обнаружении нового паттерна:
1. Добавь раздел «Lesson N» выше.
2. Обнови таблицу Accumulation Log.
3. Если ошибка периодическая — добавь строку в [ERRORS.md](ERRORS.md).
