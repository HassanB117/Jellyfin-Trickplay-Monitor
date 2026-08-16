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
import shutil
from collections import deque
from dataclasses import dataclass
from pathlib import PurePosixPath
from typing import Deque, Dict, Optional, Tuple



class C:
    RESET = "\033[0m"
    BOLD = "\033[1m"
    DIM = "\033[2m"
    CYAN = "\033[96m"
    BLUE = "\033[94m"
    GREEN = "\033[92m"
    YELLOW = "\033[93m"
    MAGENTA = "\033[95m"
    RED = "\033[91m"
    GRAY = "\033[90m"
    WHITE = "\033[97m"


def paint(text: str, *codes: str, enabled: bool = True) -> str:
    if not enabled:
        return text
    return "".join(codes) + text + C.RESET


def terminal_width(default: int = 80) -> int:
    try:
        return max(60, shutil.get_terminal_size((default, 24)).columns)
    except Exception:
        return default


def truncate_middle(value: str, width: int) -> str:
    if width <= 3 or len(value) <= width:
        return value
    left = max(1, (width - 1) // 2)
    right = max(1, width - left - 1)
    return value[:left] + "…" + value[-right:]


class LiveScreen:
    """Render one dashboard in-place instead of appending a new block each refresh."""

    def __init__(self, enabled: bool = True):
        self.enabled = enabled and sys.stdout.isatty()
        self.started = False

    def __enter__(self):
        if self.enabled:
            # Alternate screen + hide cursor. Most Linux terminals, SSH,
            # Unraid web terminal, xterm, GNOME Terminal, etc. support this.
            sys.stdout.write("\033[?1049h\033[?25l\033[2J\033[H")
            sys.stdout.flush()
            self.started = True
        return self

    def draw(self, content: str):
        if self.enabled:
            # Home cursor, draw current dashboard, clear anything left from
            # the previous frame. No scrolling / no new "message".
            sys.stdout.write("\033[H" + content + "\033[J")
            sys.stdout.flush()
        else:
            # stdout is not an interactive terminal (e.g. redirected to a
            # file/docker logs). True live rewriting is impossible there.
            print(content, flush=True)

    def __exit__(self, exc_type, exc, tb):
        if self.started:
            # Restore cursor and original terminal screen.
            sys.stdout.write("\033[?25h\033[?1049l")
            sys.stdout.flush()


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


def progress_bar(percent: float, width: int = 42, color: bool = True) -> str:
    percent = max(0.0, min(100.0, percent))
    filled = int(round(width * percent / 100.0))
    done = "█" * filled
    left = "░" * (width - filled)

    if percent >= 90:
        done_color = C.GREEN
    elif percent >= 50:
        done_color = C.CYAN
    else:
        done_color = C.BLUE

    return (
        paint(done, done_color, C.BOLD, enabled=color)
        + paint(left, C.GRAY, enabled=color)
    )


def human_interval_from_fps(fps: float) -> str:
    interval = 1.0 / fps
    if abs(interval - round(interval)) < 0.01:
        return f"{int(round(interval))}s"
    return f"{interval:.2f}s"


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


def build_display(
    job: TrickplayJob,
    count: Optional[int],
    duration: Optional[float],
    rate: Optional[float],
    color: bool,
) -> str:
    width = terminal_width()
    inner = min(74, max(54, width - 4))
    bar_width = max(24, min(48, inner - 18))

    title = PurePosixPath(job.input_path).name
    title = truncate_middle(title, inner - 16)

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

    lines = []
    lines.append(
        paint("🪄  JELLYFIN TRICKPLAY MONITOR", C.CYAN, C.BOLD, enabled=color)
    )
    lines.append(paint("═" * inner, C.GRAY, enabled=color))
    lines.append("")
    lines.append(
        paint("Now processing  ", C.GRAY, enabled=color)
        + paint(title, C.MAGENTA, C.BOLD, enabled=color)
    )
    lines.append("")

    if percent is not None:
        pct_color = C.GREEN if percent >= 90 else (C.CYAN if percent >= 50 else C.BLUE)
        lines.append(
            "["
            + progress_bar(percent, bar_width, color=color)
            + "]  "
            + paint(f"{percent:6.2f}%", pct_color, C.BOLD, enabled=color)
        )
    else:
        lines.append(
            "["
            + paint("?" * bar_width, C.GRAY, enabled=color)
            + "]  "
            + paint("--.--%", C.GRAY, enabled=color)
        )

    lines.append("")

    def row(label: str, value: str, value_color: str = C.WHITE):
        return (
            paint(f"{label:<12}", C.GRAY, enabled=color)
            + paint(value, value_color, enabled=color)
        )

    if expected is not None and count is not None:
        lines.append(row("Frames", f"{count:,} / ~{expected:,}", C.WHITE))
    elif count is not None:
        lines.append(row("Frames", f"{count:,} / unknown", C.YELLOW))
    else:
        lines.append(row("Frames", "unavailable", C.RED))

    lines.append(row("Interval", f"1 image / {human_interval_from_fps(job.fps)}"))
    lines.append(row("Video", format_duration(duration)))
    lines.append(row("Elapsed", format_duration(job.elapsed_seconds)))

    if rate:
        lines.append(row("Speed", f"{rate:.3f} images/sec", C.CYAN))
    else:
        lines.append(row("Speed", "calculating…", C.YELLOW))

    if eta is not None:
        finish = dt.datetime.now().astimezone() + dt.timedelta(seconds=eta)
        lines.append(row("ETA", format_duration(eta), C.YELLOW))
        lines.append(row("Finishes", f"~{finish.strftime('%H:%M:%S')}", C.GREEN))
    else:
        lines.append(row("ETA", "calculating…", C.YELLOW))
        lines.append(row("Finishes", "calculating…", C.YELLOW))

    lines.append("")
    lines.append(
        paint("PID          ", C.GRAY, enabled=color)
        + paint(str(job.pid), C.DIM, enabled=color)
    )
    lines.append(
        paint("Temp frames  ", C.GRAY, enabled=color)
        + paint(truncate_middle(job.temp_dir, inner - 13), C.DIM, enabled=color)
    )
    lines.append("")
    lines.append(
        paint(
            "Live estimate from Jellyfin's actual trickplay JPEG output.",
            C.GRAY,
            C.DIM,
            enabled=color,
        )
    )
    lines.append(
        paint("Ctrl+C to exit.", C.GRAY, C.DIM, enabled=color)
    )

    return "\n".join(lines) + "\n"


def build_idle(container: str, color: bool) -> str:
    width = terminal_width()
    inner = min(74, max(54, width - 4))
    lines = [
        paint("🪄  JELLYFIN TRICKPLAY MONITOR", C.CYAN, C.BOLD, enabled=color),
        paint("═" * inner, C.GRAY, enabled=color),
        "",
        paint("Container     ", C.GRAY, enabled=color)
        + paint(container, C.WHITE, enabled=color),
        "",
        paint("● ", C.YELLOW, C.BOLD, enabled=color)
        + paint("Waiting for a trickplay job…", C.YELLOW, enabled=color),
        "",
        "Start Jellyfin's “Generate Trickplay Images” scheduled task,",
        "or leave this monitor open until the next item begins.",
        "",
        paint("Ctrl+C to exit.", C.GRAY, C.DIM, enabled=color),
    ]
    return "\n".join(lines) + "\n"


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
        default=1.0,
        help="Refresh interval in seconds (default: 1)",
    )
    parser.add_argument(
        "--no-color",
        action="store_true",
        help="Disable ANSI colors",
    )
    parser.add_argument(
        "--no-live",
        action="store_true",
        help="Disable in-place terminal dashboard and print each refresh instead",
    )
    args = parser.parse_args()

    if args.refresh < 0.25:
        args.refresh = 0.25

    color = (
        not args.no_color
        and "NO_COLOR" not in os.environ
        and sys.stdout.isatty()
    )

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
        with LiveScreen(enabled=not args.no_live) as screen:
            while True:
                job = find_job(args.container)

                if job is None:
                    screen.draw(build_idle(args.container, color=color))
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

                screen.draw(
                    build_display(
                        job=job,
                        count=count,
                        duration=duration,
                        rate=rate,
                        color=color,
                    )
                )

                time.sleep(args.refresh)

    except KeyboardInterrupt:
        return 0


if __name__ == "__main__":
    raise SystemExit(main())
