"""Steam adapter. The only writable workspace during upload is a private copy."""

import json
import os
import re
import shutil
import subprocess
import sys
import time
import tempfile
from pathlib import Path
from urllib.parse import urlencode

from lib.dotenv import env_values
from lib.mod_uploader_paths import candidate_uploaders, executable_name
from lib.steam import STS2_STEAM_APP_ID
from lib.steam_changelog import build_change_note, format_change_note
from lib.release_http import request, get_json
from lib.release_store import inventory, require, save
from lib.release_notes import VERSION, parts

ROOT = Path(__file__).resolve().parents[1]


def settings(root, version, en, zh):
    workshop = json.loads((root / "workshop.json").read_bytes())
    workshop["changeNote"] = format_change_note(build_change_note(version, en, zh))
    return workshop


def stage(root, workspace, version, en, zh):
    from lib.release_channels import targets

    save(workspace / "workshop.json", settings(root, version, en, zh))
    shutil.copy2(root / "assets/mod_image.png", workspace / "image.png")
    (workspace / "mod_id.txt").write_text(targets(root)["steam"] + "\n", encoding="ascii")


def verify_stage(workspace, target):
    require((workspace / "mod_id.txt").read_text(encoding="ascii").strip() == target, "Wrong Workshop item ID")
    settings = json.loads((workspace / "workshop.json").read_bytes())
    require(
        settings["title"] == "KitLib"
        and settings["changeNote"].strip()
        and not settings.get("minBranch")
        and not settings.get("maxBranch"),
        "Unexpected Workshop metadata",
    )
    require(
        (workspace / "image.png").is_file()
        and {p.name for p in workspace.iterdir()} == {"workshop.json", "mod_id.txt", "image.png", "content"},
        "Invalid Workshop workspace",
    )


def uploader():
    override = (os.getenv("STS2_MOD_UPLOADER") or env_values(ROOT / ".env").get("STS2_MOD_UPLOADER", "")).strip()
    if override:
        path = Path(os.path.expandvars(override)).expanduser().resolve()
        if path.is_dir():
            path = path / executable_name()
    else:
        choices = candidate_uploaders(ROOT)
        require(choices, "Install the official ModUploader with setup_steam_uploader.py")
        path = choices[0].resolve()
    require(path.is_file() and os.access(path, os.X_OK), "ModUploader missing or not executable")
    require((path.parent / "steam_appid.txt").read_text().strip() == str(STS2_STEAM_APP_ID), "Unexpected uploader app ID")
    return path


def environment():
    return {
        k: v
        for k, v in os.environ.items()
        if not k.startswith(("GH_", "GITHUB_", "NEXUS_")) and k.lower() not in ("steamappid", "steamgameid")
    }


def visible_versions(item):
    html = request(
        f"https://steamcommunity.com/sharedfiles/filedetails/changelog/{item}",
        headers={"User-Agent": "KitLib release engineering"},
        retry=True,
    )[0].decode()
    return re.findall(rf'<p id="\d+">\s*<b>\s*v({VERSION})\s*</b>', html)


def preflight(meta):
    exe = uploader()
    result = subprocess.run(
        [sys.executable, "-I", str(ROOT / "scripts/lib/steam_identity.py")],
        cwd=exe.parent,
        env=environment(),
        timeout=20,
        check=True,
        capture_output=True,
        text=True,
    )
    owner = re.search(r"^steam-user ([1-9][0-9]+)$", result.stdout, re.M)
    require(owner, "Steam client is not logged in or Steamworks is unavailable")
    item = meta["targets"]["steam"]
    query = urlencode({"itemcount": "1", "publishedfileids[0]": item}).encode()
    record = get_json(
        "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/", method="POST", data=query, retry=True
    )["response"]["publishedfiledetails"][0]
    require(
        record["result"] == 1
        and str(record["publishedfileid"]) == item
        and int(record["consumer_app_id"]) == STS2_STEAM_APP_ID
        and str(record["creator"]) == owner[1]
        and record["title"] == "KitLib",
        "Workshop ownership, game or title mismatch",
    )
    versions = visible_versions(item)
    require(
        versions and all(parts(v) < parts(meta["version"]) for v in versions),
        "Workshop already updated or version history unavailable",
    )


def publish(payload, meta, committing):
    path = uploader()
    source = payload / "workshop"
    item = meta["targets"]["steam"]
    with tempfile.TemporaryDirectory(prefix="kitlib-upload-") as tmp:
        workspace = Path(tmp) / "workspace"
        shutil.copytree(source, workspace)
        verify_stage(workspace, item)
        require(inventory(workspace) == inventory(source), "Workshop upload copy changed")
        committing()
        subprocess.run(
            [str(path), "upload", "-w", str(workspace), "--id", item],
            cwd=path.parent,
            env=environment(),
            timeout=900,
            check=True,
            capture_output=True,
        )
        require((workspace / "mod_id.txt").read_text().strip() == item, "Uploader returned a different Workshop ID")
        for delay in (0, 3, 6, 12, 24):
            time.sleep(delay)
            versions = visible_versions(item)
            if versions and versions[0] == meta["version"]:
                return item
        raise TimeoutError("Workshop update not visible")


if __name__ == "__main__":
    raise SystemExit("Use release_cli.py build for staging or publish --channels steam (dry run by default)")
