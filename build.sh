#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="$ROOT/publish"

rm -rf "$OUT"
dotnet publish "$ROOT/Jellyfin.Plugin.TrickplayMonitor/Jellyfin.Plugin.TrickplayMonitor.csproj" \
  -c Release \
  -o "$OUT"

echo
echo "Built plugin:"
ls -lh "$OUT/Jellyfin.Plugin.TrickplayMonitor.dll"
