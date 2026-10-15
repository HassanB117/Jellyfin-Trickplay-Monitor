# Trickplay Monitor 0.3.0.0 — draft release plan

Prepared: 2026-10-16. The core scope is implemented locally: Jellyfin 12/.NET 10 migration, background observation, restart checkpoints, full retained history, per-item tile checks, output reconciliation, and adaptive dashboard refresh. Stretch features remain deferred. Core Linux/container checks now pass on Jellyfin 12.0 and 12.2; see [validation results](VALIDATION-0.3.0.0.md) for evidence and remaining integration coverage.

## Direction

Make 0.3.0.0 the first Jellyfin 12-only release, with reliable observation when the dashboard is closed and a more useful history page.

The support policy is Jellyfin 12.x only. Drop 10.11 support and do not promise compatibility with Jellyfin 13. Keep the existing plugin ID so Jellyfin recognizes the upgrade. Leave 0.2.1.0 available as the historical 10.11 build, without maintaining a second branch.

Keep Linux and Linux containers as the supported environments for live observation in this release. Windows/macOS live process discovery would be a separate project.

## Verified upstream changes

- Jellyfin 12 requires .NET 10 and rebuilt plugins. It can discover existing Trickplay files during scans and supports alternate episode versions. These affect our build, coverage counts, and item identity handling. [Official 12.0 announcement](https://jellyfin.org/posts/jellyfin-release-12.0/)
- The reviewed 12.0 `ITrickplayManager` exposes metadata and tile operations, but no live job-progress events. Keep process observation unless a suitable supported integration is verified. [Interface source](https://github.com/jellyfin/jellyfin/blob/v12.0/MediaBrowser.Controller/Trickplay/ITrickplayManager.cs)
- Jellyfin 12.2 is already a stable release; include it in integration testing. [12.2 release](https://github.com/jellyfin/jellyfin/releases/tag/v12.2)

## Required: migrate and establish correctness

1. Retarget the plugin and test projects to `net10.0`; update both CI workflows and packaging inputs.
2. Start with the published Jellyfin 12.0.0 packages as the minimum baseline. Verify package compatibility and the server's actual plugin ABI before setting `targetAbi`; raise the documented minimum if later APIs become necessary. [Controller package](https://www.nuget.org/packages/Jellyfin.Controller/12.0.0)
3. Update `build.yaml`, assembly versions, requirements, installation guidance, and the release description together when implementation is ready.
4. Validate FFmpeg command recognition against real Jellyfin 12 software and hardware extraction commands. Preserve strict child-process and temporary-output matching so normal transcoding is not mistaken for Trickplay.
5. Validate source item/media-version resolution for movies and episodes. Preserve the 0.2.1.0 source-width cap and even-width reconciliation fix.
6. Test normal generation, multiple target widths, replacement of existing data, imported tiles, cancellation, and failure cleanup. Imported metadata must not become a fabricated generation-history entry.
7. Check dashboard loading, authentication, navigation, themes, and mobile layout in Jellyfin 12.

## Recommended core features

### Background observation

Move observation out of the status request into one server-managed worker. API requests read a cached snapshot, so opening several dashboards cannot create several observers.

Suggested starting cadence: one second while extracting or reconciling, five seconds while idle. Measure overhead before finalizing these defaults. Keep library summaries cached and integrity checks on demand; the worker observes jobs rather than scanning the whole library.

Record observed outcomes with the dashboard closed. Persist completed history and enough bounded in-flight state to explain an observation interrupted by a server restart. Do not infer success from a restart. Document that polling can still miss jobs shorter than its sampling interval, and that history cannot reconstruct earlier unobserved work.

Acceptance: closing every dashboard does not stop observation; reopening shows recorded outcomes; several clients share the same snapshot; shutdown cancels the worker cleanly.

### Make all saved history usable

The backend retains 25 outcomes, while the current page displays only five. Keep the bounded 25-entry store initially and expose every saved entry through a simple expanded view or paging.

Each row should support an item link, start/finish time, duration, observed widths, outcome explanation, and its own integrity-check action. Keep existing configuration/history readable across the upgrade. Retention settings and export can wait.

Acceptance: all retained entries are accessible and checking an older row checks that row's item.

### Clearer progress and outcomes

Distinguish the current width's extraction progress from completion of the whole item's required widths. Show extraction as estimated and metadata confirmation separately.

Use plain wording such as “Waiting for saved Trickplay metadata” after FFmpeg disappears. Process disappearance alone does not prove tile assembly is still running or establish an exit reason. Handle replacement jobs without requiring a previously absent width as the only proof of completion.

Keep an unknown outcome with a useful reason when evidence is insufficient. Show failed/cancelled outcomes only if a reliable source establishes them; task-level cancellation alone may not explain every item outcome.

### More precise integrity results

Rename the current successful check to “Tile files present” or equivalent. It checks expected file presence and non-zero length, not JPEG decodability.

Distinguish missing, empty, unavailable, and incomplete checks. Hitting a safety limit should report an incomplete check, rather than imply corruption. Preserve cancellation and per-item bounds.

### Adaptive dashboard refresh

Refresh rapidly while visible and active, more slowly while idle, and suspend browser polling in a hidden tab. Resume with a fresh snapshot. Background observation continues independently.

## Additional ideas, in priority order

| Idea | Value | Scope recommendation |
| --- | --- | --- |
| Multiple active jobs | Shows every matching extraction instead of only the oldest; keeps independent rates and outcomes | First stretch feature; design worker state so this can be added cleanly |
| Per-library coverage | Shows where stored Trickplay exists and where extraction is disabled | Follow-up unless bounded queries and eligibility rules are verified |
| Read-only diagnostics | Explains detection access, metadata availability, settings, and unresolved source items | Small stretch feature; keep paths and command lines private |
| Thumbnail preview | Lets an administrator inspect the generated result | Follow-up; use authenticated, bounded image access |
| History export | Helps compare runs and diagnose problems | Follow-up; exclude media paths and raw process details |
| Storage totals | Helps estimate Trickplay disk usage | Follow-up; explicit bounded audit rather than recurring filesystem walks |

Coverage must distinguish “has stored metadata,” “meets current settings,” and “files checked.” A library percentage needs a defined eligible denominator, including disabled libraries and alternate media versions. Keep partial results and timestamps visible.

## Remove or simplify

- Remove Jellyfin 10.11/.NET 9 build targets, dependency pins, and current-support wording. Do not add a compatibility layer for old servers.
- Remove the requirement to keep the dashboard open for observation.
- Remove the five-row-only history presentation.
- Replace unconditional one-second browser polling with adaptive refresh.
- Replace broad “Healthy” wording with the specific check performed.
- Replace ambiguous post-process wording with the evidence actually observed.
- Move technical summary counts, such as stored resolution records, into expandable details if they crowd out item status.

Retain process identity checks, source-width clamping, admin-only endpoints, bounded work, partial-summary reporting, metadata confirmation, and unknown outcomes. These protect correctness. There is no evidence yet that `/proc` observation can be removed.

## Defer beyond 0.3.0.0

Automatic repair/deletion, generation controls, queue-wide ETA, notifications/webhooks, unrestricted library audits, and Windows/macOS live observation. Each adds substantial behavior or requires stronger job evidence than we currently collect.

## Implementation order and release gates

1. Complete the .NET/Jellyfin migration and verify loading on the minimum supported 12 release and current stable 12.2.
2. Implement the shared worker and trustworthy per-item/per-width reconciliation.
3. Expose full retained history, per-row actions, precise integrity results, and adaptive refresh.
4. Add stretch features only after the core is stable.
5. Run the existing build, tests, analyzer and formatting checks; add focused behavioral tests for worker lifetime, history migration, replacement jobs, and observation gaps.
6. Run Linux/container integration checks with dashboard open and closed, software/hardware extraction, multiple widths, alternate episode versions, imported tiles, restart, cancellation, and missing/empty tiles.
7. Confirm unauthorized API access is rejected, private paths remain absent, and inspection cost stays bounded on a large library. Produce and smoke-test the packaged plugin before release.

Recommended release scope: migration + background observation + usable history + accurate outcome/integrity wording. Treat additional features as optional until these gates pass.

## Local validation

- Release build passes with all analyzers enabled and warnings treated as errors.
- .NET behavioral tests cover observation, shared snapshots, resolution transitions, replacement output, late metadata, restart recovery, XML history compatibility, privacy, and bounded tile checks.
- Four dependency-free dashboard regression tests pass; both CI workflows and `build.sh` run them.
- Headless Edge checks with mocked API responses pass for full history, per-row checks, awaiting-confirmation wording, and desktop/mobile layout. These do not establish compatibility with the real Jellyfin web shell or its themes.
- `dotnet format --verify-no-changes` passes and the release DLL is produced locally.
- Real Jellyfin 12.0/12.2 loading, authenticated endpoint checks, Linux process discovery, two-width software generation, background history, replacement generation, and the real web page pass. Restart recovery and missing/empty tile checks also pass on 12.2. See [validation results](VALIDATION-0.3.0.0.md); hardware and the remaining integration matrix still need coverage.
