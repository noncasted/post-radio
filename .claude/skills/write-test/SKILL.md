---
name: write-test
description: Write xUnit v3 tests for post-radio backend code (backend/Tools/Tests) - unit tests of the Meta and Frontend logic and integration tests over the in-process Orleans cluster with PostgreSQL (Testcontainers). Use whenever the user asks to write, create or add tests for a post-radio feature - grains, states, collections, audio, images, online, frontend services - or says "cover this with tests", "add test coverage", "напиши тесты", "покрой тестами". Benchmarks (ClusterTestRoot) are the `benchmark` skill; tests of the framework code live in tools/framework.
---

# Write tests

Тесты post-radio - xUnit v3 на Microsoft Testing Platform в `backend/Tools/Tests` (запуск и логи: `.claude/docs/TESTING.md`).
Проза - по-русски, код и идентификаторы - по-английски.

## Что здесь тестируется, а что нет

- Здесь: код игры - `backend/Meta` (Audio, Images, Online), `backend/Frontend`, `backend/Orchestration` (композиция ролей,
  регистрация states), то есть то, чего нет во фреймворке.
- Не здесь: messaging, state, transactions, side effects, execution, cluster, console, reactive-примитивы - это код фреймворка
  (`tools/framework/backend/*`, `tools/framework/common`), его тесты лежат в `tools/framework/backend/Tests` и
  `tools/framework/common/Tests~`. Нашёл баг фреймворка - тест и фикс в самом фреймворке отдельной задачей (`tools/framework`
  read-only из задач игры), не копия здесь.
- Нагрузка и пропускная способность - не тест, а бенчмарк: skill `benchmark` (`backend/Tools/Benchmarks`, `ClusterTestRoot`).

## Перед тестом

1. Прочитай код фичи: интерфейс grain, реализацию, state, коллекцию, сервис.
2. Найди 1-2 ближайших теста (`Meta/Audio/*Tests.cs`, `Meta/Online/ListenerPresenceTests.cs`, `Meta/Audio/SongStateStorageTests.cs`) - они эталон соглашений.
3. Выбери тип:

| Что проверяем | Тип | База |
|---|---|---|
| Чистая логика (парсер, политика, merge, форматирование) | unit, без кластера | обычный класс, `[Fact]` / `[Theory]` |
| Сервис с зависимостями | unit с подменой | `NSubstitute` (`Substitute.For<T>()`), `NullLogger<T>.Instance` |
| Grain, state, коллекция, транзакция | интеграционный | `IntegrationTestBase<OrleansTestClusterFixture>` + `[Collection(nameof(OrleansIntegrationCollection))]` |
| Side effects игры | интеграционный | `IntegrationTestBase<SideEffectTestFixture>` + `[Collection(nameof(SideEffectIntegrationCollection))]` |

## Unit-тест

```csharp
using FluentAssertions;
using Meta.Audio;
using Xunit;

namespace Tests.Meta.Audio;

public class PlayableTrackPolicyTests
{
    [Theory]
    [InlineData(true, true, 41_000L, true)]
    [InlineData(true, true, 30_000L, false)]
    [InlineData(true, true, null, false)]
    public void PlaybackGate_RejectsInvalidOrShortTracks(bool isLoaded, bool isValid, long? durationMs, bool expected)
    {
        AudioTrackValidation.IsPlayableAudio(isLoaded, isValid, durationMs).Should().Be(expected);
    }
}
```

## Интеграционный тест

Схема (эталон - `Meta/Audio/SongStateStorageTests.cs`; `ISong` - `backend/Meta/Audio/Songs/Song.cs`, ключ
`IGrainWithIntegerKey`; хелпер `GetGrain` базы - по `Guid` / `string`, для другого ключа - `GrainFactory.GetGrain<T>(key)`):

```csharp
using FluentAssertions;
using Infrastructure.State;
using Meta.Audio;
using Tests.Fixtures;
using Xunit;

namespace Tests.Meta.Audio;

[Collection(nameof(OrleansIntegrationCollection))]
public class SongStateStorageTests(OrleansTestClusterFixture fixture)
    : IntegrationTestBase<OrleansTestClusterFixture>(fixture)
{
    [Fact]
    public async Task SetValid_False_StoredAsFalse()
    {
        var song = GrainFactory.GetGrain<ISong>(42);

        await song.SetValid(false);

        var info = GetSiloService<IGrainStatesRegistry>().Get<SongState>();
        var identity = new StateIdentity { Key = 42L, Type = info.Name, TableName = info.TableName, Extension = null };
        (await GetSiloService<DirectStorage>().Read<SongState>(identity)).IsValid.Should().BeFalse();
    }
}
```

- States игры - `IDirectStateValue` (`State<T>.Update` пишет сразу, без транзакции): методы grain-а вызываются напрямую.
  `RunTransaction(...)` - для методов с `[Transaction]` на интерфейсе.
- Silo в фикстуре один на коллекцию и живёт между тестами, а база сбрасывается перед каждым: активированный grain держит
  state прошлого теста в памяти - в каждом тесте свой ключ grain-а.

- `IntegrationTestBase.InitializeAsync` сбрасывает базу перед каждым тестом (`Database.ResetDatabaseAsync()`): ручная очистка не
  нужна, тест не зависит от порядка.
- Хелперы базы: `GetGrain<T>(key)`, `GetSiloService<T>()`, `RunTransaction(...)` (бросает при неуспехе транзакции),
  `DrainSideEffectsAsync()` (только с `SideEffectTestFixture`).
- Сервисы игры, нужные grain-ам, регистрируются в `ConfigureSiloServices` фикстуры (`Fixtures/OrleansTestClusterFixture.cs`);
  коллекции домена, которые тест не проверяет, - `Substitute.For<...>()` там же. Новый state игры попадает в фикстуру через
  тот же реестр states, что и в продакшене (`StatesLookup`, `AddStates()`), а не отдельным списком в тесте.
- Тестовые grain-ы (не тесты) - в `Grains/`.
- Ожидание асинхронного результата - через ожидание условия с таймаутом (как в фикстурах), не `Task.Delay`.

## Lifetime в тестах

Никогда `new Lifetime()` в самом тесте: при падении теста подписки и фоновые циклы остаются жить и ломают следующие тесты
(`.claude/docs/CLAUDE_MISTAKES.md` lesson 1). Unit-тест, которому нужен lifetime, наследуется от `Fixtures/LifetimeTest`
(как `LifetimeTest` фреймворка): xUnit создаёт экземпляр класса на каждый тест и вызывает `Dispose`, который терминирует
`TestLifetime`, упал тест или нет; дочерние - `TestLifetime.Child()`. Интеграционные тесты берут lifetime у фикстуры.
`Lifetime` - namespace `Internal` (`tools/framework/common`).

```csharp
public class ListenerPresenceTests : LifetimeTest
{
    [Fact]
    public async Task Touch_NewListener_PushesSliceWithIt()
    {
        var deployContext = Substitute.For<IDeployContext>();
        deployContext.DeployLifetime.Returns(TestLifetime);
        // ...
    }
}
```

Время - через `TimeProvider` в конструкторе сервиса; в тесте `Fixtures/ManualTimeProvider` (`Advance(...)`) вместо
ожидания реального времени.

## Правила

- Один класс - одно поведение; несколько аспектов - несколько классов (`SongMetadataMergeTests`, `AudioImportFileNameTests`).
- Имена: класс `{Feature}Tests`, метод `Subject_Condition_Result`.
- Папка повторяет домен игры: `Meta/Audio`, `Meta/Online`, `Meta/Images`, `Frontend`; namespace `Tests.<папки>`. csproj
  SDK-style - новый файл подхватывается сам.
- Assertions - `FluentAssertions` (`.Should()`), с контекстом в `because`, когда значение неочевидно.
- Тестируется поведение, не реализация: happy path, затем края (пусто, дубль, невалидный ввод), запись -> чтение обратно.
- Не удаляй и не ослабляй падающий тест, не увеличивай таймауты - ищи причину (`.claude/docs/TESTING.md` § Debugging).
- Новый тест добавь в трекер покрытия `backend/Tools/Tests/docs/` (README.md, `audio.md`, `online.md`).

## Проверка

```bash
dotnet build backend/Tools/Tests/Tests.csproj
backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-class "*SongStateTests"
tools/scripts/get-test-log.sh   # логи UTF-16LE -> *.utf8.log
```

Интеграционные тесты поднимают PostgreSQL в Docker (Testcontainers): Docker должен работать. Сборка пишет в тот же `bin`,
из которого работает Aspire-кластер: останови кластер перед сборкой (`.claude/skills/control/control cluster stop`).
