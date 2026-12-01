#!/usr/bin/env python3
"""Publish ModPanel preview changes to the running Debug mod."""

from __future__ import annotations

import argparse
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SAMPLE = ROOT / "samples" / "ModPanelPreview"
PROJECT = SAMPLE / "ModPanelPreview.csproj"
STYLE_NAME = "style.json"
BEHAVIOR_NAME = "SidebarBehavior.dll"


def source_state() -> dict[Path, tuple[int, int]]:
    files = [PROJECT, ROOT / "Directory.Build.props"]
    files.extend(path for path in SAMPLE.rglob("*.cs") if not {"bin", "obj"}.intersection(path.relative_to(SAMPLE).parts))
    state = {}
    for path in files:
        try:
            stat = path.stat()
        except FileNotFoundError:
            continue
        state[path] = (stat.st_mtime_ns, stat.st_size)
    return state


def publish(path: Path, data: bytes) -> None:
    if path.is_file() and path.read_bytes() == data:
        return

    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as temp:
        pending = Path(temp.name)
        try:
            temp.write(data)
            temp.close()
            os.replace(pending, path)
        finally:
            pending.unlink(missing_ok=True)
    print(f"Published {path.name}", flush=True)


def publish_style(output: Path) -> None:
    target = output / STYLE_NAME
    try:
        style = (SAMPLE / STYLE_NAME).read_bytes()
    except FileNotFoundError:
        if target.is_file():
            target.unlink()
            print(f"Reset {target.name}", flush=True)
        return
    publish(target, style)


def publish_behavior(output: Path, dotnet: str, state: dict[Path, tuple[int, int]]) -> bool:
    with tempfile.TemporaryDirectory(prefix="kitlib-modpanel-") as build:
        cmd = [dotnet, "build", str(PROJECT), "-c", "Debug", "--nologo", "-o", build]
        result = subprocess.run(cmd, cwd=ROOT, check=False)
        if result.returncode:
            print("Build failed. The running preview will keep its current behavior.", file=sys.stderr)
            return False
        if source_state() != state:
            print("Source changed during compilation. Build again to publish the latest changes.", flush=True)
            return False
        publish(output / BEHAVIOR_NAME, (Path(build) / BEHAVIOR_NAME).read_bytes())
    return True


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--watch", action="store_true", help="Keep publishing on save")
    mode.add_argument("--clear", action="store_true", help="Reset the active preview to defaults")
    parser.add_argument("--dotnet", default="dotnet", help="Path to the dotnet executable")
    parser.add_argument("--output", type=Path, default=Path.home() / ".kitlib-dev" / "modpanel-preview")
    args = parser.parse_args()

    if args.clear:
        for name in (STYLE_NAME, BEHAVIOR_NAME):
            (args.output / name).unlink(missing_ok=True)
        return 0

    print(f"ModPanel preview directory: {args.output}", flush=True)
    if not args.watch:
        publish_style(args.output)
        return 0 if publish_behavior(args.output, args.dotnet, source_state()) else 1

    previous = None
    while True:
        publish_style(args.output)
        current = source_state()
        if current != previous:
            publish_behavior(args.output, args.dotnet, current)
            previous = current
        time.sleep(0.3)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        sys.exit(0)
    except OSError as exc:
        sys.exit(f"ModPanel preview: {exc}")
