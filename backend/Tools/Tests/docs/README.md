# Test Coverage Tracker

This project contains only the tests of the post-radio code. The framework code (messaging, state, transactions, side
effects, execution, cluster, reactive primitives) is tested in the framework: `tools/framework/backend/Tests`,
`tools/framework/common/Tests~`.

- `Meta/Audio/` - audio domain: [audio.md](audio.md).
- `Meta/Chat/` - ник администратора, запрет похожих гостевых ников и их замена в истории, вложения администратора, запрет гостевых загрузок, удаление файлов и ограничение частоты для слушателей.
- `Meta/Images/` - инициализация грейна по файлу, исключение архива и сохранение ссылки при восстановлении.
- `Frontend/` - заглушка по умолчанию, недоступность галереи, плеера и API через сайт и напрямую на MetaGateway, вход в закрытый плеер, проверка сессии для файлов и API, публичные домены радио и галереи, общий лимит запросов по IP за прокси, приём ссылок на музыку и файлов изображений через прокси, проверка и удаление заявок.
- `Meta/Telegram/` - беззвучная публикация текста, фото и альбомов в канал, совместный анонс импорта с YouTube и SoundCloud, списки исполнителей и треков по плейлистам, разбиение длинных постов, отправка фотографий альбомами до восьми файлов с общим числом загруженных фонов только в последней публикации, склонения, пустые операции, отсутствие токена и сбой сети.
- `Meta/Online/` - listener presence of the meta host: [online.md](online.md).
- `Fixtures/`, `Grains/` - the in-process Orleans cluster over PostgreSQL (Testcontainers) and its test grains, the
  pixel-swarm layout: [infrastructure.md](infrastructure.md).

## How to run

`dotnet test` does not work on this SDK; build and run the test exe (`.claude/docs/TESTING.md`):

```bash
dotnet build backend/Tools/Tests/Tests.csproj

# Everything (integration tests need Docker)
backend/Tools/Tests/bin/Debug/net10.0/Tests

# Fast unit tests of the audio domain
backend/Tools/Tests/bin/Debug/net10.0/Tests --filter-namespace "Tests.Meta.Audio"
```
