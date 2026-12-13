---
task: Collect and verify 219 local audio files for Post Radio
updated: 2026-12-13 04:04
---
# Decisions taken without the user
## Session 2026-12-13 03:45
Start at 1ee1814. No Unity project or editor. Radio catalogue HTTP 200.
### Needs attention
Verify uncertain editions before publishing.
### Decisions
1. Keep all files local in audio-dump/recovery. Publishing is a separate step.
2. Use sequential downloads and verify decoded audio, tags and duration. Keep unconfirmed alternatives separate.
3. Preserve current working tree changes.
### Incidents
Parallel extension downloads did not consistently save. Sequential downloads verified.
### Postponed for the user
Publication.
### Initial status
 M backend/Console/Radio/SongsList.razor
 M docs/image-catalog.json
 M docs/shorts/registry.json
 M docs/shorts/workflow.md
?? backend/Console/Radio/SongLinks.razor
?? docs/tasks/auto/2026-12-13_music_decisions.md
4. Do not install extra software. Only trusted tools with at least 10,000 likes are eligible. Check other catalogues and saved sources for gaps.

### Final review
5. Compare available SoundCloud excerpts with decoded audio. Use Deezer previews matched by ISRC and archive samples as independent checks. Preserve the difference for «Пятно» in the catalogue. The old copy matches the download more closely than the preview does.
6. Package 212 Yandex downloads, four SoundCloud downloads and three verified local archive files. Keep the 7 tracks outside active playlists labelled. The separate local folder and ZIP have no effect on the cluster.

### Result
219 distinct files passed full decoding and duration checks. All 189 SoundCloud preview comparisons completed. The archive passed CRC verification. No extra software was installed. No uploads, commits or deployments. Unity is not used. No cluster changes.
Needs attention before publishing: review «Пятно» and confirm usage rights.
Postponed: publication, as requested. No manual recovery step needed.
Radio catalogue HTTP 200
 M backend/Console/Radio/SongsList.razor
 M docs/image-catalog.json
 M docs/shorts/registry.json
 M docs/shorts/workflow.md
?? backend/Console/Radio/SongLinks.razor
?? docs/tasks/auto/2026-12-13_music_decisions.md

## Follow-up under explicit publication approval
The user subsequently requested production restoration and a single Telegram announcement, then explicitly approved the API release and backfill. Backups and report are under audio-dump/recovery/release-219.
216 files changed, 3 identical, 219 verified. Playlist membership unchanged. Seven tracks remain outside playlists.
Released cbb45e7. Read back 212 Yandex Music IDs, four SoundCloud records and three YouTube records. The public API briefly returned 502 during the container restart and recovered with 958 tracks.
Post 51 was edited in place with all titles grouped by playlist. Do not append a listening link or promotional footer to announcements.
