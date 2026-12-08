# Jellyfin Trickplay Monitor

[![Build](https://github.com/HassanB117/Jellyfin-Trickplay-Monitor/actions/workflows/build.yml/badge.svg)](https://github.com/HassanB117/Jellyfin-Trickplay-Monitor/actions/workflows/build.yml)

A lightweight Jellyfin dashboard plugin for monitoring Trickplay generation in real time.

It shows what Jellyfin is processing, how far it has progressed, and whether the generated Trickplay data is healthy.

## Features

- Live item, progress, speed, and estimated time remaining
- Generated and estimated thumbnail counts
- Current and configured resolutions
- Extraction, awaiting confirmation, completed, and unknown states
- Completion confirmation through Jellyfin's Trickplay metadata and changed output for replacement jobs
- Library summary with videos and stored Trickplay data
- Persistent history for the 25 most recent observed jobs
- Background observation while the dashboard is closed, with restart checkpoints
- Expandable history with item links, timestamps, observed widths, and per-item tile checks
- On-demand, read-only tile integrity checks
- Responsive dashboard page
- Admin-only API endpoints

The plugin does not run a background library scanner and does not require access to the Docker socket.

## Requirements

- Jellyfin 12.x (minimum 12.0)
- Linux or a Linux-based Jellyfin container
- A Jellyfin administrator account

Version 0.3.x targets .NET 10 and Jellyfin ABI `12.0.0.0`. Jellyfin 10.11 and 13 are outside its support policy. Version 0.2.1.0 remains the historical build for Jellyfin 10.11.11; it is not maintained as a separate support branch.

## Installation

### Plugin repository (recommended — automatic updates)

1. Open **Dashboard → Plugins → Manage Repositories** (gear icon) → **+**.
2. Set **Repository Name** to `HassanB117 Plugins` and **Repository URL** to:

```text
https://raw.githubusercontent.com/HassanB117/jellyfin-plugins/main/manifest.json
```

3. Open **Dashboard → Plugins → Catalog**, install **Trickplay Monitor**, and restart Jellyfin.
4. Open **Dashboard → Trickplay Monitor**.

### Manual installation

1. Download the latest package from [Releases](https://github.com/HassanB117/Jellyfin-Trickplay-Monitor/releases).
2. Extract `Jellyfin.Plugin.TrickplayMonitor.dll`.
3. Create a plugin directory named `Trickplay Monitor` inside Jellyfin's plugin directory.
4. Copy the DLL into that directory.
5. Restart Jellyfin.
6. Open **Dashboard → Trickplay Monitor**.

For Docker installations, the plugin directory is normally inside the mounted Jellyfin configuration volume:

```text
/config/plugins/Trickplay Monitor/Jellyfin.Plugin.TrickplayMonitor.dll
```

If the page does not appear immediately after installation, reload the dashboard or sign in again.

## Usage

Open **Dashboard → Trickplay Monitor**, then start Jellyfin's **Generate Trickplay Images** scheduled task.

The server observes processes once per second during extraction or completion reconciliation, and every five seconds while idle. Observation runs independently of the dashboard.

The visible page refreshes status once per second during activity and every five seconds while idle. Hidden tabs suspend browser polling. Library summaries refresh every five minutes and history every 30 seconds, with additional refreshes when the displayed job reaches an outcome.

Use **Show all outcomes** to access all 25 retained entries. Each entry has its own **Check tile files** action. Checks run only when requested and distinguish missing files, empty files, and incomplete checks. A successful result means expected files are present and non-empty; image decoding is not tested.

## How it works

One hosted background worker observes Jellyfin's direct FFmpeg child process and recognizes the Trickplay command used by Jellyfin 12. It counts only JPEG files that match the active output sequence and resolves the source through Jellyfin's library database. Status requests read a shared snapshot and do not start additional observers.

After FFmpeg exits, the monitor waits for matching saved output and all required widths before reporting completion. For previously stored widths, it requires changed metadata/output evidence rather than treating old data as a successful replacement. Resolution transitions are grouped into one observed item outcome, and recent items can still be reconciled while the next item extracts.

Existing files imported by Jellyfin during a library scan contribute to the library summary without creating a generation-history entry. In-flight checkpoints become unknown outcomes after a server restart; the recorded finish time is the last checkpoint, not a confirmed generation finish.

Media paths, temporary paths, and process IDs are not exposed by the API.

## Building

Building requires the .NET 10 SDK. Dashboard regression tests also require Node.js 22 or newer and have no npm dependencies.

Build and test with:

```bash
./build.sh
```

Or use the .NET CLI:

```bash
dotnet restore
dotnet test --configuration Release
node --test tests/dashboard.test.cjs
dotnet publish Jellyfin.Plugin.TrickplayMonitor/Jellyfin.Plugin.TrickplayMonitor.csproj --configuration Release
```

Release packages are produced from [`build.yaml`](build.yaml) using the Jellyfin Plugin Repository Manager format. A package contains the plugin DLL and generated `meta.json` metadata.

## API

All endpoints require Jellyfin administrator access.

| Endpoint | Purpose |
| --- | --- |
| `GET /TrickplayMonitor/Status` | Current extraction or post-processing status |
| `GET /TrickplayMonitor/LibrarySummary` | Cached library and Trickplay metadata summary |
| `GET /TrickplayMonitor/History` | Recent observed job outcomes |
| `GET /TrickplayMonitor/Integrity/{itemId}` | On-demand tile integrity check for one item |

`Status.ProgressPercent` and `EtaSeconds` describe the current resolution's extraction, not a whole-library or whole-item ETA. `CompletedWidths` lists stored metadata widths; `ConfirmedWidths` lists observed widths with newly saved output confirmed. The API stage `Finalizing` is displayed as **Awaiting confirmation** and does not assert that tile assembly is currently running.

History entries' `Widths` list the extraction widths observed during that run. Earlier releases used this field for stored metadata widths.

Since 0.3.0.0, a successful integrity status is `FilesPresent` (previously `Healthy`). Resolution results include `CheckedTiles`, `MissingTiles`, `EmptyTiles`, and `CheckComplete`. The retained `Healthy` boolean means only that every expected file was checked and is non-empty. Checks inspect at most 10,000 tiles across an item. Unchecked files remain unknown, and invalid layouts are reported as incomplete.

## Limitations

- Linux only because live process discovery uses `/proc`.
- If multiple Trickplay jobs run at once, the oldest matching process is shown.
- Progress and ETA are estimates based on media runtime and interval. With keyframe-only extraction enabled, extraction may finish slightly before the estimated total because FFmpeg stops at the last keyframe.
- Jellyfin does not expose the completed FFmpeg exit reason, so some interrupted jobs are reported as unknown rather than failed.
- Polling can miss jobs shorter than the observation interval. History cannot reconstruct work completed before the plugin started observing.
- Replacement confirmation is conservative: if new output cannot be distinguished from existing data, the outcome remains unknown. File timestamps and metadata do not provide an FFmpeg exit code.
- The monitor waits up to 90 seconds after observed process disappearance for completion evidence. Slow saves may therefore produce an unknown outcome.
- Old history entries whose timestamps were not saved by earlier versions display an unknown time; those timestamps cannot be reconstructed.
- The library summary is not an exact eligibility or completion percentage.
- Integrity checks are read-only and never repair or delete files.

## Plugin ID

`3f3dc06b-8c39-4fe1-9053-f5c8340d18a6`
