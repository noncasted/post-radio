# Audio Tests

Post-radio audio tests live in `Meta/Audio/`:

- backend/frontend playable-track policy alignment;
- invalid playback candidate classification;
- load-candidate filtering for `IsLoadingOverridden` imports;
- song log formatting for missing metadata;
- metadata merge behavior for cached and fetched song data, including preserved import flags.
- playlist synchronization removes confirmed missing tracks, keeps tracks without metadata, and rejects incomplete track lists.
- `PlaylistLoaderTests` проверяет, что пустой Fetch возвращает ноль, а общий Fetch учитывает новый трек из двух плейлистов один раз.
- `SongStateStorageTests` (integration): `SongState.IsValid = false` keeps the `IsValid` key in the serialized state and
  in the stored row, and reads back as false (the old serializer dropped default values, so false read back as true).
- `SongStateStorageTests` (integration): refreshing a track in another playlist preserves the earlier removal.
