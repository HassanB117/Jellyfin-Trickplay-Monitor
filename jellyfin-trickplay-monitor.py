#!/usr/bin/env python3
'''
Jellyfin Trickplay Live Monitor
--------------------------------
Read-only monitor for Jellyfin running in Docker.

Shows:
- current movie/episode
- generated / expected trickplay frames
- estimated per-item percentage
- generation speed
- elapsed time
- ETA
- estimated finish time

Requirements:
- Linux host
- Python 3
- Docker CLI
- permission to run `docker`
'''

import argparse
import datetime as dt
import math
import os
import re
import subprocess
import sys
import time
from collections import deque
from dataclasses import dataclass
from pathlib import PurePosixPath
from typing import Deque, Dict, Optional, Tuple


@dataclass
class TrickplayJob:
    pid: int
    elapsed_seconds: int
    command: str
    input_path: str
    output_pattern: str
    temp_dir: str
    fps: float
    ffprobe_path: str


def run(cmd, timeout=10):
    return subprocess.run(
        cmd,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        timeout=timeout,
    )


def docker_ok(container: str) -> Tuple[bool, str]:
    try:
        p = run(["docker", "inspect", "-f", "{{.State.Running}}", container], timeout=8)
    except FileNotFoundError:
        return False, "Docker CLI was not found."
    except subprocess.TimeoutExpired:
        return False, "Docker did not respond in time."

    if p.returncode != 0:
        msg = p.stderr.strip() or f'Container "{container}" was not found.'
        return False, msg

    if p.stdout.strip().lower() != "true":
        return False, f'Container "{container}" is not running.'

    return True, ""


def parse_elapsed_text(value: str) -> int:
    '''Parse ps etime values like 12, 01:23, 01:02:03, 2-03:04:05.'''
    value = value.strip()

    if value.isdigit():
        return int(value)

    days = 0
    if "-" in value:
        day_text, value = value.split("-", 1)
        days = int(day_text)

    parts = [int(x) for x in value.split(":")]
    if len(parts) == 2:
        hours = 0
        minutes, seconds = parts
    elif len(parts) == 3:
        hours, minutes, seconds = parts
    else:
        return 0

    return days * 86400 + hours * 3600 + minutes * 60 + seconds


def get_process_lines(container: str):
    '''
    Prefer etimes (elapsed seconds). Fall back to etime on hosts where etimes
    is not supported.
    '''
    for elapsed_col in ("etimes", "etime"):
        p = run(
            ["docker", "top", container, "-eo", f"pid,{elapsed_col},args"],
            timeout=8,
        )
        if p.returncode == 0:
            lines = p.stdout.splitlines()
            if lines:
                return lines[1:]
    return []


def extract_input_path(command: str) -> Optional[str]:
    # Jellyfin puts -i before -noautoscale/-an/-sn/-vf in its trickplay command.
    match = re.search(
        r'\s-i\s+(.+?)(?=\s+(?:-noautoscale|-an|-sn|-vf)\b)',
        " " + command,
    )
    if not match:
        return None

    value = match.group(1).strip().strip('"').strip("'")
    if value.startswith("file:"):
        value = value[5:]
    value = value.strip().strip('"').strip("'")
    return value or None


def extract_output_pattern(command: str) -> Optional[str]:
    # Typical output: /tmp/jellyfin/<id>/%08d.jpg
    match = re.search(r'([^\s"\']*%0?\d*d\.jpg)["\']?\s*$', command)
    if match:
        return match.group(1)

    matches = re.findall(r'([^\s"\']*%[^/\s]*d\.jpg)', command)
    return matches[-1] if matches else None


def extract_fps(command: str) -> Optional[float]:
    # Typical filter: fps=0.10000000149011612
    match = re.search(
        r'(?<![A-Za-z0-9_])fps=([0-9]+(?:\.[0-9]+)?(?:[eE][+-]?\d+)?)',
        command,
    )
    if not match:
        return None

    try:
        value = float(match.group(1))
        return value if value > 0 else None
    except ValueError:
        return None


def extract_ffprobe_path(command: str) -> str:
    # Matches /usr/lib/jellyfin-ffmpeg/ffmpeg, /opt/jellyfin/ffmpeg/ffmpeg, etc.
    match = re.search(r'(?:"|\')?(/[^\s"\']*/ffmpeg)\b', command)
    if match:
        return os.path.join(os.path.dirname(match.group(1)), "ffprobe")
    return "ffprobe"


def find_job(container: str) -> Optional[TrickplayJob]:
    for line in get_process_lines(container):
        parts = line.strip().split(None, 2)
        if len(parts) < 3:
            continue

        pid_text, elapsed_text, command = parts
        lower = command.lower()

        # Distinguishes trickplay image extraction from ordinary playback transcodes.
        if "ffmpeg" not in lower:
            continue
        if "-f image2" not in lower:
            continue
        if ".jpg" not in lower:
            continue
        if "fps=" not in lower:
            continue

        input_path = extract_input_path(command)
        output_pattern = extract_output_pattern(command)
        fps = extract_fps(command)

        if not input_path or not output_pattern or not fps:
            continue

        try:
            pid = int(pid_text)
        except ValueError:
            pid = 0

        return TrickplayJob(
            pid=pid,
            elapsed_seconds=parse_elapsed_text(elapsed_text),
            command=command,
            input_path=input_path,
            output_pattern=output_pattern,
            temp_dir=str(PurePosixPath(output_pattern).parent),
            fps=fps,
            ffprobe_path=extract_ffprobe_path(command),
        )

    return None


def count_jpegs(container: str, directory: str) -> Optional[int]:
    # Directory is passed as $1, so spaces/special characters are safe.
    shell = r'''
d="$1"
if [ ! -d "$d" ]; then
    echo 0
    exit 0
fi
find "$d" -maxdepth 1 -type f -name '*.jpg' 2>/dev/null | wc -l
'''
    p = run(
        ["docker", "exec", container, "sh", "-c", shell, "sh", directory],
        timeout=10,
    )
    if p.returncode != 0:
        return None

    try:
        return int(p.stdout.strip())
    except ValueError:
        return None


def probe_duration(container: str, job: TrickplayJob) -> Optional[float]:
    candidates = [job.ffprobe_path]
    if job.ffprobe_path != "ffprobe":
        candidates.append("ffprobe")

    for ffprobe in candidates:
        p = run(
            [
                "docker", "exec", container,
                ffprobe,
                "-v", "error",
                "-show_entries", "format=duration",
                "-of", "default=noprint_wrappers=1:nokey=1",
                job.input_path,
            ],
            timeout=20,
        )
        if p.returncode == 0:
            try:
                duration = float(p.stdout.strip())
                if duration > 0:
                    return duration
            except ValueError:
                pass

    return None


def format_duration(seconds: Optional[float]) -> str:
    if seconds is None or not math.isfinite(seconds):
        return "--:--"

    seconds = max(0, int(round(seconds)))
    hours, rem = divmod(seconds, 3600)
    minutes, secs = divmod(rem, 60)

    if hours:
        return f"{hours:d}:{minutes:02d}:{secs:02d}"
    return f"{minutes:02d}:{secs:02d}"


def progress_bar(percent: float, width: int = 42) -> str:
    percent = max(0.0, min(100.0, percent))
    filled = int(round(width * percent / 100.0))
    return "█" * filled + "░" * (width - filled)


def human_interval_from_fps(fps: float) -> str:
    interval = 1.0 / fps
    if abs(interval - round(interval)) < 0.01:
        return f"{int(round(interval))}s"
    return f"{interval:.2f}s"


def clear_screen():
    print("\033[2J\033[H", end="")


def get_rate(
    history: Deque[Tuple[float, int]],
    count: int,
    process_elapsed: int,
) -> Optional[float]:
    now = time.monotonic()
    history.append((now, count))

    while history and now - history[0][0] > 60:
        history.popleft()

    if len(history) >= 2:
        oldest_t, oldest_count = history[0]
        delta_t = now - oldest_t
        delta_count = count - oldest_count
        if delta_t >= 8 and delta_count > 0:
            return delta_count / delta_t

    if process_elapsed > 0 and count > 0:
        return count / process_elapsed

    return None


def display(
    job: TrickplayJob,
    count: Optional[int],
    duration: Optional[float],
    rate: Optional[float],
    clear: bool,
):
    if clear:
        clear_screen()

    title = PurePosixPath(job.input_path).name
    expected = None
    percent = None
    eta = None

    if duration is not None:
        expected = max(1, int(math.ceil(duration * job.fps)))

    if count is not None and expected:
        percent = min(100.0, count / expected * 100.0)
        remaining = max(0, expected - count)
        if rate and rate > 0:
            eta = remaining / rate

    print("🪄  JELLYFIN TRICKPLAY MONITOR")
    print("=" * 62)
    print()
    print(f"Now processing: {title}")
    print()

    if percent is not None:
        print(f"[{progress_bar(percent)}]  {percent:6.2f}%")
    else:
        print(f"[{'?' * 42}]   --.--%")

    print()

    if expected is not None and count is not None:
        print(f"Frames:      {count:,} / ~{expected:,}")
    elif count is not None:
        print(f"Frames:      {count:,} / unknown")
    else:
        print("Frames:      unavailable")

    print(f"Interval:    1 image / {human_interval_from_fps(job.fps)}")
    print(f"Video:       {format_duration(duration)}")
    print(f"Elapsed:     {format_duration(job.elapsed_seconds)}")

    if rate:
        print(f"Speed:       {rate:.3f} images/sec")
    else:
        print("Speed:       calculating…")

    if eta is not None:
        finish = dt.datetime.now().astimezone() + dt.timedelta(seconds=eta)
        print(f"ETA:         {format_duration(eta)}")
        print(f"Finishes:    ~{finish.strftime('%H:%M:%S')}")
    else:
        print("ETA:         calculating…")

    print()
    print(f"Temp frames: {job.temp_dir}")
    print(f"PID:         {job.pid}")
    print()
    print("Estimate = actual temp JPEGs produced / expected JPEGs for the video.")
    print("Ctrl+C to exit.")


def display_idle(container: str, clear: bool):
    if clear:
        clear_screen()

    print("🪄  JELLYFIN TRICKPLAY MONITOR")
    print("=" * 62)
    print()
    print(f"Container: {container}")
    print("No active trickplay FFmpeg job detected.")
    print()
    print("Start Jellyfin's “Generate Trickplay Images” scheduled task,")
    print("or leave this monitor open until the next item begins.")
    print()
    print("Ctrl+C to exit.")


def main():
    parser = argparse.ArgumentParser(
        description="Live per-item progress monitor for Jellyfin trickplay generation in Docker."
    )
    parser.add_argument(
        "--container", "-c",
        default="jellyfin",
        help='Jellyfin Docker container name (default: "jellyfin")',
    )
    parser.add_argument(
        "--refresh", "-r",
        type=float,
        default=2.0,
        help="Refresh interval in seconds (default: 2)",
    )
    parser.add_argument(
        "--no-clear",
        action="store_true",
        help="Do not clear the terminal between refreshes",
    )
    args = parser.parse_args()

    if args.refresh < 0.5:
        args.refresh = 0.5

    ok, error = docker_ok(args.container)
    if not ok:
        print(f"Error: {error}", file=sys.stderr)
        print(
            f"\nIf your container has another name, run:\n"
            f"  {sys.argv[0]} --container YOUR_CONTAINER_NAME",
            file=sys.stderr,
        )
        sys.exit(1)

    duration_cache: Dict[str, Optional[float]] = {}
    histories: Dict[Tuple[int, str], Deque[Tuple[float, int]]] = {}
    last_job_key = None

    try:
        while True:
            job = find_job(args.container)

            if job is None:
                display_idle(args.container, clear=not args.no_clear)
                last_job_key = None
                time.sleep(args.refresh)
                continue

            job_key = (job.pid, job.input_path)

            if job_key != last_job_key:
                histories.setdefault(job_key, deque())
                last_job_key = job_key

            if job.input_path not in duration_cache:
                duration_cache[job.input_path] = probe_duration(args.container, job)

            duration = duration_cache[job.input_path]
            count = count_jpegs(args.container, job.temp_dir)

            history = histories.setdefault(job_key, deque())
            rate = None
            if count is not None:
                rate = get_rate(history, count, job.elapsed_seconds)

            display(
                job=job,
                count=count,
                duration=duration,
                rate=rate,
                clear=not args.no_clear,
            )

            time.sleep(args.refresh)

    except KeyboardInterrupt:
        print("\n\nStopped.")
        return 0


if __name__ == "__main__":
    raise SystemExit(main())
