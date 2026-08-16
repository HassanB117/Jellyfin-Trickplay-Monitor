# Jellyfin Trickplay Monitor

Real-time **per-item** progress and ETA for Jellyfin trickplay generation.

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
- Adds a live Jellyfin dashboard page.
- Exposes an admin-only API endpoint:
  - `GET /TrickplayMonitor/Status`

## Target

- Jellyfin Server **10.11.11**
- .NET **9**
- Linux / Docker Jellyfin servers

The current public Jellyfin plugin template targets `net9.0`. The package references
are pinned to the current stable 10.11.11 server packages so Jellyfin's plugin
compatibility check matches the intended server version.

## Build

Install the .NET 9 SDK, then:

```bash
dotnet publish Jellyfin.Plugin.TrickplayMonitor/Jellyfin.Plugin.TrickplayMonitor.csproj \
  -c Release \
  -o ./publish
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

Depending on Jellyfin Web's menu rendering, it may also appear directly in the
dashboard navigation because `EnableInMainMenu` is enabled.

## API example

While signed in as an administrator:

`GET /TrickplayMonitor/Status`

Example response:

```json
{
  "active": true,
  "itemId": "00000000-0000-0000-0000-000000000000",
  "itemName": "Interstellar",
  "productionYear": 2014,
  "processId": 432,
  "generatedFrames": 418,
  "expectedFrames": 966,
  "progressPercent": 43.27,
  "imageIntervalSeconds": 10.0,
  "imagesPerSecond": 0.42,
  "elapsedSeconds": 995,
  "etaSeconds": 1304.8
}
```

## How detection works

Jellyfin trickplay FFmpeg jobs have the distinctive combination:

- FFmpeg process
- `-f image2`
- video filter containing `fps=...`
- numbered JPEG output such as `/tmp/jellyfin/<id>/%08d.jpg`

The plugin inspects process argument arrays directly from `/proc/<pid>/cmdline`, so
paths containing spaces do not need shell parsing.

It does **not** require access to the Docker socket.

## v0.1 limitations

- Linux process detection only.
- If more than one trickplay extraction process exists simultaneously, v0.1 shows
  the oldest active one.
- Expected frame count is an estimate (`duration × extraction fps`), matching the
  original monitor's approach.
- Some unusual timestamp/interlacing media may produce a slightly different final
  image count.
- This source package has been statically checked here, but was not compiled in the
  assistant environment because that environment does not have the .NET SDK.

## Plugin ID

`3f3dc06b-8c39-4fe1-9053-f5c8340d18a6`
