"""GitHub Release adapter. Only release_cli may authorize publishing."""

import json
import os
import re
import subprocess

from lib.release_assets import mod_zip_name
from lib.release_store import REPO, git, require, digest, ReleaseError
from lib.release_notes import parts, VERSION


def gh(*args, timeout=60):
    env = {k: v for k, v in os.environ.items() if k not in ("NEXUS_API_KEY", "GH_REPO", "GH_HOST")}
    env.update(GH_HOST="github.com", GH_PROMPT_DISABLED="1")
    return subprocess.run(
        ["gh", *args], text=True, encoding="utf-8", check=True, capture_output=True, timeout=timeout, env=env
    ).stdout.strip()


def api(path):
    return json.loads(gh("api", "repos/" + REPO + ("/" + path if path else "")))


def gate(root, meta, *, write):
    tag, sha = meta["tag"], meta["sha"]
    try:
        local = git(root, "rev-parse", f"refs/tags/{tag}^{{commit}}")
    except subprocess.CalledProcessError:
        raise ReleaseError("Missing local release tag. Preflight never creates tags") from None
    require(local == sha, "Local release tag does not point at HEAD")
    tags = gh("api", f"repos/{REPO}/tags?per_page=100", "--paginate", "--jq", ".[].name").splitlines()
    require(
        tag in tags and all(parts(v[1:]) <= parts(meta["version"]) for v in tags if re.fullmatch("v" + VERSION, v)),
        "Missing target or newer remote tag",
    )
    repository = api("")
    require(repository["full_name"].lower() == REPO.lower() and not repository["archived"], "Wrong or archived repository")
    require(not write or repository["permissions"].get("push"), "GitHub release write permission required")
    require(api("branches/main")["commit"]["sha"] == sha, "Remote main differs from frozen SHA")
    obj = api(f"git/ref/tags/{tag}")["object"]
    if obj["type"] == "tag":
        obj = api(f'git/tags/{obj["sha"]}')["object"]
    require(obj["type"] == "commit" and obj["sha"] == sha, "Remote tag differs from frozen SHA")
    runs = api(f"actions/workflows/ci.yml/runs?branch=main&event=push&head_sha={sha}&per_page=1")["workflow_runs"]
    require(
        runs and runs[0]["head_sha"] == sha and runs[0]["conclusion"] == "success",
        "Latest main push CI has not passed for this SHA",
    )
    jobs = api(f'actions/runs/{runs[0]["id"]}/jobs?filter=latest&per_page=100')["jobs"]
    completed = {j["name"] for j in jobs if j["conclusion"] == "success"}
    require(
        {"check", "Build and test (stable)", "Build and test (beta)"} <= completed, "Main CI did not complete all required jobs"
    )
    if not write and tag in release_tags():
        release = api(f"releases/tags/{tag}")
        name = mod_zip_name(meta["version"])
        hashes = {a["name"]: a.get("digest") for a in release["assets"]}
        require(
            not release["draft"] and hashes.get(name) == "sha256:" + meta["files"][name],
            "Published GitHub ZIP conflicts with frozen payload",
        )
    return str(runs[0]["id"])


def release_tags():
    return gh("api", f"repos/{REPO}/releases?per_page=100", "--paginate", "--jq", ".[].tag_name").splitlines()


def preflight(meta):
    require(meta["tag"] not in release_tags(), "GitHub release or draft already exists")


def publish(payload, meta, committing):
    tag = meta["tag"]
    name = mod_zip_name(meta["version"])
    committing()
    gh(
        "release",
        "create",
        tag,
        str(payload / name),
        str(payload.parent / "manifest.json"),
        "--verify-tag",
        "--repo",
        REPO,
        "--title",
        tag,
        "--notes-file",
        str(payload / "notes.md"),
        timeout=600,
    )
    release = api(f"releases/tags/{tag}")
    assets = {a["name"]: a for a in release["assets"]}
    require(
        not release["draft"]
        and release["tag_name"] == tag
        and assets["manifest.json"].get("digest") == "sha256:" + digest(payload.parent / "manifest.json")
        and assets[name].get("digest") == "sha256:" + meta["files"][name],
        "GitHub asset verification failed",
    )
    return str(release["id"])


if __name__ == "__main__":
    raise SystemExit("Use release_cli.py publish --channels github (dry run by default)")
