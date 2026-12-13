"""Nexus v3 adapter for release_cli. Multipart URLs and credentials stay in memory."""

import json
import os
import re
from pathlib import Path
import time
import xml.etree.ElementTree as ET

from lib.dotenv import env_values
from lib.release_assets import mod_zip_name
from lib.release_http import request, get_json
from lib.release_notes import parts, VERSION
from lib.release_store import require, ReleaseError

BASE = "https://api.nexusmods.com/v3"


def credential():
    key = os.environ.get("NEXUS_API_KEY") or env_values(Path(__file__).resolve().parents[1] / ".env").get("NEXUS_API_KEY", "")
    require(key.strip(), "NEXUS_API_KEY is missing")
    return key.strip()


def api(path, body=None, *, envelope=False):
    key = credential()
    headers = {"apikey": key, "Content-Type": "application/json", "User-Agent": "KitLib release engineering"}
    if body is None:
        response = get_json(BASE + path, headers=headers, retry=True)
        return response if envelope else response["data"]
    return get_json(BASE + path, headers=headers, method="POST", data=json.dumps(body).encode())["data"]


def team_file(target):
    # A public GET on a file is not evidence of access to the owning mod.
    for page in range(1, 51):
        response = api(f"/team-mods?page={page}&page_size=20", envelope=True)
        for team in response["data"]["mods"]:
            mod = team["mod"]
            if "kitlib" not in mod["name"].casefold() or mod["game"]["name"].casefold() not in (
                "slay the spire 2",
                "slay the spire ii",
            ):
                continue
            require(
                team["affiliation"] in ("owner", "contributor") and re.fullmatch(r"[0-9a-fA-F-]+", str(mod["id"])),
                "Invalid Nexus team",
            )
            for file in api(f'/mods/{mod["id"]}/files')["mod_files"]:
                if str(file["id"]) == target:
                    return file
        stats = response["meta"]
        if stats["page"] * stats["page_size"] >= stats["total_count"]:
            break
    raise ReleaseError("Nexus account cannot confirm access to the configured KitLib file")


def preflight(meta):
    target = meta["targets"]["nexus"]
    info = team_file(target)
    versions = api(f"/mod-files/{target}/versions")["versions"]
    require(isinstance(versions, list) and len(versions) == info["versions_count"], "Incomplete Nexus version inventory")
    for item in versions:
        ver = item["version"].strip().lstrip("vV")
        if re.fullmatch(VERSION, ver):
            require(parts(ver) < parts(meta["version"]), "Same or newer Nexus version already exists")


def step2_upload_parts(path, info):
    size = int(info["part_size_bytes"])
    urls = info["part_presigned_urls"]
    require(size > 0 and (path.stat().st_size + size - 1) // size == len(urls), "Bad multipart sizing")
    xml = ET.Element("CompleteMultipartUpload")
    with path.open("rb") as stream:
        for index, url in enumerate(urls, 1):
            chunk = stream.read(size)
            _, headers = request(
                url, method="PUT", data=chunk, headers={"Content-Type": "application/octet-stream"}, retry=True, timeout=90
            )
            etag = headers.get("ETag", "").strip('"')
            require(etag, "Missing Nexus part ETag")
            part = ET.SubElement(xml, "Part")
            ET.SubElement(part, "PartNumber").text = str(index)
            ET.SubElement(part, "ETag").text = etag
    return ET.tostring(xml, encoding="utf-8")


def publish(payload, meta, committing):
    version = meta["version"]
    target = meta["targets"]["nexus"]
    path = payload / mod_zip_name(version)
    info = api("/uploads/multipart", {"filename": path.name, "size_bytes": path.stat().st_size})
    upload = str(info["id"])
    require(re.fullmatch(r"[\w-]+", upload), "Invalid upload ID")
    xml = step2_upload_parts(path, info)
    data, _ = request(
        info["complete_presigned_url"], method="POST", data=xml, headers={"Content-Type": "application/xml"}, timeout=60
    )
    require(not ET.fromstring(data).tag.endswith("Error"), "Multipart completion failed")
    api(f"/uploads/{upload}/finalise", {})
    for i in range(40):
        state = api(f"/uploads/{upload}")["state"]
        if state == "available":
            break
        require(state not in ("failed", "rejected", "quarantined"), "Nexus processing failed")
        time.sleep(min(i + 1, 8))
    else:
        raise ReleaseError("Nexus processing timeout")
    # Attaching a new version is not idempotent. A lost reply requires reconciliation.
    body = dict(
        upload_id=upload,
        name="KitLib v" + version,
        version=version,
        file_category="main",
        archive_existing_file=True,
        primary_mod_manager_download=True,
        update_mod_version=True,
        description=(payload / "nexus.txt").read_text(encoding="utf-8"),
    )
    require(len(body["description"].encode("utf-16-le")) <= 510, "Nexus description exceeds 255 characters")
    committing()
    result = api(f"/mod-files/{target}/versions", body)
    require(str(result["file"]["id"]) == target and result["version"]["id"], "Nexus returned a different file or no version ID")
    return str(result["version"]["id"])


if __name__ == "__main__":
    raise SystemExit("Use release_cli.py publish --channels nexus (dry run by default)")
