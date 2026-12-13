"""Repository-specific publishers with one durable journal per channel and version."""

from __future__ import annotations

import concurrent.futures
import datetime as dt
import json
import os
import re
import shutil
import tempfile
from pathlib import Path

import publish_nexus
import publish_release
import publish_steam
from lib.release_store import REPO, digest, inventory, require, save, ReleaseError

CHANNELS = {"github": publish_release, "nexus": publish_nexus, "steam": publish_steam}


def targets(root):
    result = {"github": REPO}
    for k, v in (("steam", "STS2_WORKSHOP_ID"), ("nexus", "NEXUS_FILE_GROUP_ID")):
        matches = re.findall(rf"^{v}=([1-9][0-9]*)\s*$", (root / "release.env").read_text(encoding="utf-8"), re.M)
        require(
            len(matches) == 1 and os.environ.get(v, matches[0]) == matches[0], f"Expected the committed {v} without overrides"
        )
        result[k] = matches[0]
    return result


def read(path, checksum):
    if not path.exists():
        return {"manifest": checksum, "status": "pending", "events": []}
    data = json.loads(path.read_bytes())
    require(data["manifest"] == checksum, "This version already has a different release journal")
    require(data["events"] and data["events"][-1]["status"] == data["status"], "Inconsistent journal")
    return data


def record(path, checksum, status, **details):
    data = read(path, checksum)
    data["status"] = status
    data["events"].append(dict(time=dt.datetime.now(dt.timezone.utc).isoformat(), status=status, **details))
    save(path, data)


def planned(folder, checksum):
    path = folder / "plan.json"
    if not path.exists():
        require(not any(folder.glob("*.json")), "Missing channel plan. Inspect the release journal")
        return set()
    plan = json.loads(path.read_bytes())
    require(plan["manifest"] == checksum, "Version already bound to another manifest")
    names = set(plan["channels"])
    require(names and names <= set(CHANNELS), "Invalid release plan")
    return names


def reconcile(folder, checksum, channel, outcome):
    require(channel in planned(folder, checksum), "Channel not planned")
    path = folder / (channel + ".json")
    require(read(path, checksum)["status"] in ("committing", "unknown"), "Only uncertain attempts need reconciliation")
    record(path, checksum, "succeeded" if outcome == "published" else "failed", operator_verified=outcome)


def send(channel, adapter, meta, frozen, folder, checksum, run_id):
    path = folder / (channel + ".json")
    uncertain = False

    def committing():
        nonlocal uncertain
        record(path, checksum, "committing")
        uncertain = True

    record(path, checksum, "started", ci_run=run_id)
    try:
        with tempfile.TemporaryDirectory(prefix="kitlib-channel-") as temp:
            copy = Path(temp)
            shutil.copy2(frozen / "manifest.json", copy / "manifest.json")
            shutil.copytree(frozen / "payload", copy / "payload")
            require(
                digest(copy / "manifest.json") == checksum and inventory(copy / "payload") == meta["files"], "Snapshot changed"
            )
            receipt = adapter.publish(copy / "payload", meta, committing)
            require(uncertain and re.fullmatch(r"[0-9A-Za-z_-]{1,90}", receipt), "Missing publication receipt")
            record(path, checksum, "succeeded", receipt=receipt)
    except Exception as exc:
        if read(path, checksum)["status"] != "succeeded":
            record(path, checksum, "unknown" if uncertain else "failed", error=type(exc).__name__)


def publish(root, frozen, folder, meta, checksum, selected, *, resume=False, preflight=False):
    """Caller holds the repository lock for the complete operation."""
    approved = planned(folder, checksum)
    require(not resume or set(selected) <= approved, "Resume cannot add channels. Check the original plan")
    pending = []
    for name in selected:
        status = read(folder / (name + ".json"), checksum)["status"]
        if status == "succeeded":
            continue
        require(
            status in ("pending", "started", "failed"), f"{name} has an uncertain outcome. Verify remotely and reconcile first"
        )
        require(resume or preflight or name not in approved, f"Use resume to retry {name}")
        pending.append(name)
    if pending:
        run_id = publish_release.gate(root, meta, write="github" in pending)
        for name in pending:
            try:
                CHANNELS[name].preflight(meta)
            except ReleaseError:
                raise
            except Exception as exc:
                raise ReleaseError(f"{name} preflight failed ({type(exc).__name__})") from None
        if not preflight:
            # Presence in the durable plan with no attempt yet means queued.
            # Bind the entire version before the first public or private upload.
            approved.update(pending)
            save(folder / "plan.json", {"manifest": checksum, "channels": sorted(approved)})
            with concurrent.futures.ThreadPoolExecutor(max_workers=len(pending)) as executor:
                tasks = [executor.submit(send, c, CHANNELS[c], meta, frozen, folder, checksum, run_id) for c in pending]
                for job in tasks:
                    job.result()
    result = {c: read(folder / (c + ".json"), checksum)["status"] for c in sorted(approved | set(selected))}
    return result
