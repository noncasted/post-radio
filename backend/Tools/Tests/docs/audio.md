# Audio Tests
- `AudioServicesStartupTests`, `PlaylistLoaderTests` и `SongStateStorageTests` проверяют создание плейлиста YouTube без импорта из SoundCloud, его исключение из синхронизации и сохранение ручного выбора без изменения даты, источника и остальных плейлистов песни.
- `TrackCheckTests` проверяет ссылки SoundCloud, доступность полного аудио, отсутствие записи в хранилище, фрагменты и неподдерживаемые форматы.

Post-radio audio tests live in `Meta/Audio/`:

- backend/frontend playable-track policy alignment;
- invalid playback candidate classification;
- load-candidate filtering for `IsLoadingOverridden` imports;
- song log formatting for missing metadata;
- metadata merge behavior for cached and fetched song data, including preserved import flags.
- playlist synchronization removes confirmed missing tracks, keeps tracks without metadata, and rejects incomplete track lists.
- `PlaylistLoaderTests`, `DownloadAnnouncementTests` и `SongStateStorageTests` проверяют отметку новых треков, порог для анонса строго больше 31 секунды, повторную загрузку и сохранение плейлистов.
- `SongStateStorageTests` проверяет однократный анонс YouTube после неудачной загрузки и защиту импорта от перезаписи.
- `SongStateStorageTests` (integration): `SongState.IsValid = false` keeps the `IsValid` key in the serialized state and
  in the stored row, and reads back as false (the old serializer dropped default values, so false read back as true).
- `SongStateStorageTests` (integration): refreshing a track in another playlist preserves the earlier removal.
