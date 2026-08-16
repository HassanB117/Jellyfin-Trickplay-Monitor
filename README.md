# Jellyfin Trickplay Monitor

Real-time **per-item** progress, finalization state, and ETA for Jellyfin trickplay generation.

This is the first development build (`0.1.0`) of the plugin based on the working
host-side monitor prototype.

## What v0.1 does

- Detects Jellyfin's active trickplay FFmpeg process on Linux via `/proc`.
- Reads the real source file, `fps=` extraction rate, and temporary `%08d.jpg` directory.
- Resolves the source path back to the Jellyfin library item.
- Uses Jellyfin `RunTimeTicks` to estimate the expected image count.
- Counts JPEGs currently generated.
- Calculates:
  - per-item progress %
  - rolling images/sec
  - elapsed time
  - ETA
- Tracks the observable pipeline stages: `Idle`, `Extracting`, `Finalizing`,
  `Completed`, and `Unknown`.
- Confirms completion only after Jellyfin saves positive Trickplay metadata for the
  newly generated width.
- Shows effective per-item resolutions when more than one width is configured.
- Provides a cached library summary using Jellyfin metadata rather than scanning
  Trickplay files.
- Adds a live Jellyfin dashboard page.
- Exposes two admin-only API endpoints:
  - `GET /TrickplayMonitor/Status`
  - `GET /TrickplayMonitor/LibrarySummary`

## Target

- Jellyfin Server **10.11.11**
- .NET **9**
- Linux / Docker Jellyfin servers

The current public Jellyfin plugin template targets `net9.0`. The package references
are pinned to Jellyfin 10.11.11 so the compiled shared-API references match that
server version. A future repository package must separately declare its `targetAbi`.

## Build

Install the .NET 9 SDK, then:

```bash
dotnet publish Jellyfin.Plugin.TrickplayMonitor/Jellyfin.Plugin.TrickplayMonitor.csproj \
  -c Release \
  -o ./publish
```

Run the focused unit tests with:

```bash
dotnet test Jellyfin.Plugin.TrickplayMonitor.sln -c Release
```

The plugin has no third-party runtime dependencies.

## Build on GitHub instead

Push this project to a GitHub repository. The included workflow:

`.github/workflows/build.yml`

builds the plugin and uploads `TrickplayMonitor-plugin` as a workflow artifact.

## Manual install in Jellyfin Docker

After building, create a plugin directory in Jellyfin's config volume and copy:

`Jellyfin.Plugin.TrickplayMonitor.dll`

For a common Docker mapping where the container has `/config`:

```bash
mkdir -p "/path/to/jellyfin/config/plugins/Trickplay Monitor"
cp publish/Jellyfin.Plugin.TrickplayMonitor.dll \
   "/path/to/jellyfin/config/plugins/Trickplay Monitor/"
```

Restart Jellyfin.

Then open:

**Dashboard → Plugins → Trickplay Monitor**

The page is registered as a plugin configuration page and is intentionally not added
to Jellyfin's main navigation.

## API example

While signed in as an administrator:

`GET /TrickplayMonitor/Status`

Example response:

```json
{
  "stage": "Extracting",
  "available": true,
  "active": true,
  "itemId": "00000000-0000-0000-0000-000000000000",
  "itemName": "Interstellar",
  "productionYear": 2014,
  "currentWidth": 320,
  "targetWidths": [320, 640],
  "completedWidths": [],
  "generatedFrames": 418,
  "expectedFrames": 966,
  "progressPercent": 43.27,
  "imageIntervalSeconds": 10.0,
  "imagesPerSecond": 0.42,
  "elapsedSeconds": 995,
  "etaSeconds": 1304.8
}
```

`GET /TrickplayMonitor/LibrarySummary` returns a ten-minute cached count of library
videos, videos with at least one saved Trickplay record, stored item-and-width
records, and configured widths. These are metadata counts—not an eligibility or
overall completion percentage.

## How detection works

Jellyfin trickplay FFmpeg jobs have the distinctive combination:

- FFmpeg process
- `-f image2`
- video filter containing `fps=...`
- numbered JPEG output such as `/tmp/jellyfin/<id>/%08d.jpg`

The plugin inspects process argument arrays directly from `/proc/<pid>/cmdline`, so
paths containing spaces do not need shell parsing.

Detection is limited to FFmpeg processes directly launched by Jellyfin, requires the
10.11 trickplay MJPEG/image2 command shape, and constrains the numbered JPEG output to
Jellyfin's configured temporary directory. Only files matching that numbered output
pattern are counted.

It does **not** require access to the Docker socket.

## v0.1 limitations

- Linux process detection only.
- If more than one trickplay extraction process exists simultaneously, v0.1 shows
  the oldest active one.
- Expected frame count, progress, and ETA are estimates (`duration × extraction fps`).
- In keyframe-only mode, expected frames, progress, and ETA are deliberately reported
  as unknown because `duration × fps` is not a valid final count.
- Some unusual timestamp/interlacing media may produce a slightly different final
  image count.
- Completion reconciliation is demand-driven by the status endpoint and retained in
  memory only. A generation run that occurs entirely while the page is not polling
  cannot be reconstructed afterward.
- If matching metadata cannot be proven within 90 seconds, the result is `Unknown`,
  not `Failed`; Jellyfin exposes no retained FFmpeg exit result through the public API.
- Existing metadata at the same width is not treated as proof that a new run finished.
- Library summary counts include all non-virtual library videos, including videos
  that may not currently be eligible for Trickplay generation.
- Media and temporary filesystem paths are not exposed by the status API.

## Plugin ID

`3f3dc06b-8c39-4fe1-9053-f5c8340d18a6`
