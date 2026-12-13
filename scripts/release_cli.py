#!/usr/bin/env python3
"""KitLib release engineering. Version edits, builds and publication are separate actions."""

from __future__ import annotations

import argparse
import contextlib
import datetime as dt
import json
import platform
import re
import shutil
import subprocess
import sys
from pathlib import Path

import publish_nexus
import publish_steam
import publish_release
from lib import release_build, release_notes
from lib.release_channels import CHANNELS, planned, publish, read, reconcile, targets
from lib.release_store import REPO, ReleaseError, clean_head, digest, git, locked, require, store

ROOT = Path(__file__).resolve().parents[1]
ALL = tuple(CHANNELS)


def channels(value):
    names = tuple(s.strip() for s in value.split(","))
    if not names or len(set(names)) != len(names) or set(names) - set(ALL):
        raise argparse.ArgumentTypeError("Select github,nexus,steam without duplicates")
    return names


def parser():
    ap = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    commands = ap.add_subparsers(dest="verb", metavar="COMMAND")

    def command(name, help_text, **kw):
        return commands.add_parser(name, help=help_text, description=help_text, allow_abbrev=False, **kw)

    command("history", "Show previous final tag, SHA, commits and changed paths for an Agent")
    p = command("prepare", "Preview a final version and migrate paired Unreleased notes")
    pick = p.add_mutually_exclusive_group(required=True)
    pick.add_argument("--version", help="X.Y.Z, including an already bumped but unlogged manifest")
    pick.add_argument("--bump", choices=("major", "minor", "patch"))
    p.add_argument("--notes", type=Path, help="Agent JSON with base, head and paired entries (see RELEASE.md)")
    p.add_argument("--date", default=dt.date.today().isoformat(), help="YYYY-MM-DD")
    edit = p.add_mutually_exclusive_group()
    edit.add_argument("--write", action="store_true", help="Check remote tags and edit only KitLib.json and both changelogs")
    edit.add_argument("--dry-run", action="store_true", help="Local preview only (default)")
    command("status", "Offline version, snapshot location and channel journals")
    command("doctor", "Local tooling, pin, changelog and credential diagnostics")
    p = command("build", "Test both profiles in isolated worktrees and freeze one release")
    p.add_argument("--jobs", type=int, choices=(1, 2), default=2)
    p.add_argument("--dry-run", action="store_true", help="Validate inputs without creating a worktree or building")
    command("verify", "Verify the complete frozen inventory and print its manifest SHA-256")
    p = command("preflight", "Read-only remote main/tag, CI and selected publisher checks")
    p.add_argument("--channels", type=channels, default=ALL)
    for name, help_text in (
        ("publish", "Plan selected channels. Requires --apply and --confirm DIGEST to publish"),
        ("resume", "Retry safe unfinished channels only. Unknown results require reconcile"),
    ):
        p = command(name, help_text, aliases=["github", "nexus", "steam", "all"] if name == "publish" else [])
        p.add_argument(
            "--channels", type=channels, help="Comma-separated channels (default original plan on resume, all on publish)"
        )
        action = p.add_mutually_exclusive_group()
        action.add_argument("--apply", action="store_true", help="Authorize remote publication")
        action.add_argument("--dry-run", action="store_true", help="Offline, no changes (default)")
        p.add_argument("--confirm", metavar="DIGEST", help="Full manifest SHA-256 from verify")
    p = command("reconcile", "Record the independently verified outcome of an uncertain attempt. Local only")
    p.add_argument("--channel", choices=ALL, required=True)
    p.add_argument("--outcome", choices=("published", "not-published"), required=True)
    p.add_argument("--confirm", required=True, metavar="DIGEST")
    return ap


def doctor(root):
    failed = False
    for name, fn in [
        ("tree", lambda: clean_head(root)),
        ("pins", lambda: release_build.verify_refs(root)),
        ("notes", lambda: release_notes.release_notes(root, release_notes.version_of(root))),
        ("dotnet", lambda: subprocess.run(["dotnet", "--version"], check=True, capture_output=True, timeout=20)),
        ("gh", lambda: require(shutil.which("gh"), "missing gh")),
        ("Nexus", publish_nexus.credential),
        ("Steam", publish_steam.uploader),
    ]:
        try:
            fn()
            print("OK", name)
        except Exception as e:
            print("CHECK", name, e if isinstance(e, ReleaseError) else type(e).__name__)
            failed = True
    print("Runner", platform.system(), platform.machine())
    return int(failed)


def run(args, root):
    verb = args.verb or "status"
    version = release_notes.version_of(root)
    sha = git(root, "rev-parse", "HEAD")
    if verb == "history":
        base = release_notes.previous(root)
        print(f"base={base} head={sha}")
        print(git(root, "log", "--oneline", base + "..HEAD"))
        print(git(root, "diff", "--stat", base + "..HEAD"))
        return 0
    directory = store(root)
    frozen = directory / "snapshots" / sha
    journal = directory / "journals" / version
    if verb == "status":
        print(f"KitLib {version}  {sha}\n{frozen}")
        manifest = frozen / "manifest.json"
        if manifest.is_file():
            token = digest(manifest)
            print("manifest", token)
            print("planned", sorted(planned(journal, token)))
            print(json.dumps({k: read(journal / (k + ".json"), token)["status"] for k in ALL}))
        else:
            print("No frozen release for this commit")
        return 0
    if verb == "prepare":
        notes = json.loads(args.notes.read_bytes()) if args.notes else None
        with locked(directory) if args.write else contextlib.nullcontext():
            new, updates = release_notes.plan(root, version=args.version, bump=args.bump, notes=notes, date=args.date)
            print("KitLib", version, "->", new, args.date)
            for path, text in updates.items():
                if path.name != "KitLib.json":
                    print(path.name, text.split("## [Unreleased]")[1].split("\n## [", 2)[1])
            if args.write:
                clean_head(root)
                remote = publish_release.gh("api", f"repos/{REPO}/tags?per_page=100", "--paginate", "--jq", ".[].name")
                if notes:
                    finals = [v for v in remote.splitlines() if re.fullmatch("v" + release_notes.VERSION, v)]
                    require(
                        finals and max(finals, key=lambda t: release_notes.parts(t[1:])) == notes["base"],
                        "Refresh history. Remote release range changed",
                    )
                for name in remote.splitlines():
                    if name.startswith("v") and re.fullmatch(release_notes.VERSION, name[1:]):
                        require(
                            release_notes.parts(name[1:]) < release_notes.parts(new), "Existing or newer remote release tag"
                        )
                require(clean_head(root) == sha, "Tree changed during preparation")
                release_notes.apply(updates)
                print("Updated three files. Review the diff before committing.")
        return 0
    targets(root)
    if verb == "doctor":
        return doctor(root)
    if verb == "build":
        if args.dry_run:
            clean_head(root)
            release_notes.release_notes(root, version)
            print(f"DRY RUN   {sha} -> {frozen}  jobs={args.jobs}")
        else:
            with locked(directory):
                release_build.freeze(root, frozen, args.jobs)
            print(frozen, digest(frozen / "manifest.json"))
        return 0
    mutating = verb == "reconcile" or getattr(args, "apply", False)
    with locked(directory) if mutating else contextlib.nullcontext():
        manifest = frozen / "manifest.json"
        require(manifest.is_file(), "Run build to freeze this commit first")
        checksum = digest(manifest)
        meta = release_build.check(root, frozen)
        require(meta["sha"] == sha and digest(manifest) == checksum, "Snapshot changed during verification")
        print(f"KitLib v{version}  {sha}\nManifest SHA-256 {checksum}")
        if verb == "verify":
            return 0
        if mutating:
            require(args.confirm == checksum, "--confirm must match the full verified manifest SHA-256")
        if verb == "reconcile":
            reconcile(journal, checksum, args.channel, args.outcome)
            return 0
        approved = planned(journal, checksum)
        if verb == "resume":
            require(approved and set(args.channels or ()) <= approved, "Resume only accepts previously planned channels")
        require(not (verb in (*ALL, "all") and args.channels), "Channel aliases cannot override --channels")
        selected = (verb,) if verb in ALL else args.channels or (sorted(approved) if verb == "resume" else ALL)
        if verb != "preflight" and not mutating:
            for channel in selected:
                print("DRY RUN", channel, meta["targets"][channel], read(journal / (channel + ".json"), checksum)["status"])
            return 0
        statuses = publish(
            root, frozen, journal, meta, checksum, selected, resume=verb == "resume", preflight=verb == "preflight"
        )
        print(json.dumps(statuses))
        if verb == "preflight":
            print("Preflight passed. No publication attempted.")
            return 0
        return 0 if all(s == "succeeded" for s in statuses.values()) else 1


def main(argv=None):
    try:
        return run(parser().parse_args(argv), ROOT)
    except ReleaseError as exc:
        print(f"Blocked: {exc}", file=sys.stderr)
    except Exception as exc:
        # Do not expose command arguments, HTTP response bodies, credentials or signed URLs.
        print(f"Blocked ({type(exc).__name__}). Check inputs, local tools, tag, CI and channel access.", file=sys.stderr)
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
