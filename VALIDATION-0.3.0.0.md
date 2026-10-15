# 0.3.0.0 validation

Date: 2026-10-16. Candidate: 0.3.0.0, targeting Jellyfin ABI 12.0.0.0 and .NET 10.

## Local automated checks

- Release build: passed with all analyzers enabled and warnings treated as errors.
- .NET tests: 66 passed.
- Dashboard regression tests: 4 passed.
- Formatting verification: passed.
- Mocked browser checks: passed for all 25 history entries, per-row item targeting, awaiting-confirmation wording, desktop/mobile layout, and JavaScript exceptions.

## Real Linux container checks

Docker Engine 29.7.2. Each server used fresh project-local configuration and disposable test accounts, with its HTTP port bound only to localhost. No existing Jellyfin server or media library was used.

| Check | Jellyfin 12.0 | Jellyfin 12.2 |
| --- | --- | --- |
| Plugin listed as Active, version 0.3.0.0 | Passed | Passed |
| Linux process inspection available | Passed | Passed |
| Real software extraction, 320 and 640 px | Passed | Passed |
| Background checkpoint without dashboard/status polling | Passed | Passed |
| One completed item outcome across both widths | Passed | Passed |
| All 144 expected tile files present and non-empty | Passed | Passed |
| Library summary: one video, two resolution records | Passed | Passed |
| Replacement generation produces another completed outcome | Passed | Passed |
| All four monitor endpoints reject anonymous access with 401 | Passed | Passed |
| All four monitor endpoints reject non-admin access with 403 | Passed | Passed |
| Real web login and plugin configuration page | Passed | Passed |
| Real history row and per-item tile check | Passed | Passed |
| Desktop and 390 px mobile layout, no horizontal overflow | Passed | Passed |
| No browser JavaScript exceptions during page checks | Passed | Passed |
| Missing and empty tile classification; originals restored | Not exercised | Passed |
| Restart during extraction recovers an Unknown outcome | Not exercised | Passed |
| Earlier completed history and timestamps survive restart | Not exercised | Passed |
| Successful generation after interrupted extraction | Not exercised | Passed |

The synthetic source was H.264, 1280×720 at 24 fps, approximately 30 minutes long. Extraction used a one-second interval, software decoding/encoding, one process thread, and 5×5 tiles. Each width produced 1,800 thumbnails and 72 tiles. Initial observations lasted approximately 83.20 seconds on 12.0 and 82.46 seconds on 12.2.

The generation test did not open the dashboard or poll the monitor Status endpoint. It waited for Jellyfin's scheduled task and then checked history and output. The observer independently persisted its in-flight checkpoints and final outcomes.

For the restart test, only the isolated 12.2 container was restarted during an observed replacement job. The interrupted observation recovered as Unknown with an explicit restart explanation. A subsequent replacement completed successfully; history contained the new completion, the interrupted observation, and the earlier completion.

For the tile test, one synthetic tile was temporarily removed and another made empty. Results reported exactly one missing and one empty tile. Both original files were restored, and the next check returned FilesPresent.

Image versions and digests used:

- `jellyfin/jellyfin:12.0` (server 12.0.0, FFmpeg 8.1.2): `sha256:baba630419915985442f315f08b0cf46d9f4c8a0cc4bd38e94a6d35751dd5ef5`
- `jellyfin/jellyfin:12.2` (server 12.2.0, FFmpeg 8.1.3): `sha256:357724bf0ae27a672c7cbaa899db2d9abeb13dbd8657ccce750258a4c059d037`

## Candidate package

`publish/TrickplayMonitor-0.3.0.0.zip` contains the DLL and `meta.json` derived from the release build metadata. Its DLL bytes match the plugin loaded in both test containers. ZIP contents and target ABI were verified locally.

Package SHA-256: `7bba87c78695f5878675dc4026b25d9e10697269a9c501b6c13e1ebc1f4d2fad`.

## Remaining coverage

The candidate is ready for testing on a representative Jellyfin 12 installation. These container checks do not establish GPU compatibility or large-library performance.

Hardware extraction was not exercised because no GPU device was exposed to the test containers. Large-library performance, alternate episode-version generation, imported/user-managed tile discovery, the scheduled-task cancel button, keyframe-only generation, and additional web themes were not exercised in this real-server run. Some corresponding parsing, width-planning, interruption, and metadata cases have automated test coverage, but that does not replace the remaining integration scenarios.

Test scripts, credentials, screenshots, configurations, and synthetic media remain under the ignored `.tools/integration` directory. Test containers are stopped after validation; their configuration is retained for follow-up tests.
