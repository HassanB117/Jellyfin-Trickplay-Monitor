# Jellyfin Trickplay Monitor

[![Build](https://github.com/HassanB117/Jellyfin-Trickplay-Monitor/actions/workflows/build.yml/badge.svg)](https://github.com/HassanB117/Jellyfin-Trickplay-Monitor/actions/workflows/build.yml)

A lightweight Jellyfin dashboard plugin for monitoring Trickplay generation in real time.

It shows what Jellyfin is processing, how far it has progressed, and whether the generated Trickplay data is healthy.

## Features

- Live item, progress, speed, and estimated time remaining
- Generated and estimated thumbnail counts
- Current and configured resolutions
- Extraction, post-processing, completed, and unknown states
- Completion confirmation through Jellyfin's Trickplay metadata
- Library summary with videos and stored Trickplay data
- Persistent history for the 25 most recent observed jobs
- On-demand, read-only tile integrity checks
- Responsive dashboard page
- Admin-only API endpoints

The plugin does not run a background library scanner and does not require access to the Docker socket.

## Requirements

- Jellyfin 10.11.11
- Linux or a Linux-based Jellyfin container
- A Jellyfin administrator account

The plugin targets .NET 9 and Jellyfin ABI `10.11.11.0`.

## Installation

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

The page refreshes live status once per second. Library summary and history data are cached and refreshed less often. Integrity checks run only when requested from the history list.

## How it works

The plugin observes Jellyfin's direct FFmpeg child process and recognizes the Trickplay command used by Jellyfin 10.11. It counts only JPEG files that match the active output sequence and resolves the source through Jellyfin's library database.

After FFmpeg exits, the monitor waits for Jellyfin to save the matching Trickplay metadata before reporting the job as completed.

Media paths, temporary paths, and process IDs are not exposed by the API.

## Building

Build and test with:

```bash
./build.sh
```

Or use the .NET CLI:

```bash
dotnet restore
dotnet test --configuration Release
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

## Limitations

- Linux only because live process discovery uses `/proc`.
- If multiple Trickplay jobs run at once, the oldest matching process is shown.
- Progress and ETA are estimates. They are unavailable for keyframe-only extraction.
- Jellyfin does not expose the completed FFmpeg exit reason, so some interrupted jobs are reported as unknown rather than failed.
- History includes only jobs observed while the status endpoint was being polled.
- The library summary is not an exact eligibility or completion percentage.
- Integrity checks are read-only and never repair or delete files.

## Plugin ID

`3f3dc06b-8c39-4fe1-9053-f5c8340d18a6`
