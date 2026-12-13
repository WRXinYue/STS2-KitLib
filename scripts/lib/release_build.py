"""Build isolated release variants from the same committed tree. No publishing."""

from __future__ import annotations

import json
import os
import platform
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import package_bundle as bundle
from lib.release_assets import mod_zip_name
from lib.release_notes import release_notes, version_of
from lib.release_store import REPO, clean_head, git, inventory, require, save
from lib.sts2_profiles import VARIANT_TARGETS, ref_root
from verify_sts2_refs import verify_refs

TESTS = ("SmokeMod", "ModPanel", "DevTools", "Abstractions")
ROOT = Path(__file__).resolve().parents[2]


def worker(profile: str):
    """Run inside a disposable worktree, never the operator's checkout."""
    from check_api_touchpoints import _run_profile

    require(os.environ.get("KITLIB_RELEASE_BUILD") == "1", "Use release_cli.py build")
    label = next(v for v, p in VARIANT_TARGETS if p == profile)
    verify_refs(ROOT)
    data = ref_root(ROOT, profile) / "data_sts2_windows_x86_64"
    manifest = ROOT / "eng/api_touchpoints.yaml"
    subprocess.run([sys.executable, "scripts/extract_api_touchpoints.py"], cwd=ROOT, check=True)
    require(not git(ROOT, "diff", "HEAD", "--", "eng/api_touchpoints.yaml"), "Stale API touchpoints")
    require(_run_profile(profile, data / "sts2.dll", manifest) == 0, "API verification failed")
    bundle._clear_staging()
    bundle._stage_variant(label, profile, configuration="Release")
    bundle._stage_shared_root()
    if profile == "beta":
        shutil.copy2(bundle.BUILD_DIR / "KitLib.dll", bundle.STAGING_DIR / "KitLib.dll")


def test_worker(profile):
    require(os.environ.get("KITLIB_RELEASE_BUILD") == "1", "Use release_cli.py build")
    label = next(v for v, p in VARIANT_TARGETS if p == profile)
    data = ref_root(ROOT, profile) / "data_sts2_windows_x86_64"
    bundle._assert_staging(bundle.STAGING_DIR, [(label, profile)])
    before = inventory(bundle.STAGING_DIR)
    os.environ["KITLIB_DLL"] = str(bundle.STAGING_DIR / "lib" / label / bundle.CORE_DLL)
    os.environ["KITLIB_STS2_DATA_DIR"] = str(data)
    os.environ["KITLIB_RELEASE_TEST"] = "1"
    results = {}
    for name in TESTS:
        project = f"KitLib.{name}.Tests"
        subprocess.run(
            [
                "dotnet",
                "test",
                f"tests/{project}/{project}.csproj",
                "-c",
                "Release",
                f"-p:Sts2Profile={profile}",
                "-p:DisableFrameworkModsAfterRestore=true",
                "-m:1",
                "--disable-build-servers",
                "--results-directory",
                str(ROOT / "build"),
                "--logger",
                f"trx;LogFileName={name}.trx",
            ],
            cwd=ROOT,
            check=True,
        )
        counts = ET.parse(ROOT / "build" / f"{name}.trx").find(".//{*}Counters").attrib
        require(int(counts["passed"]) > 0 and counts["passed"] == counts["total"], f"Incomplete {name} tests")
        results[name] = int(counts["passed"])
    require(inventory(bundle.STAGING_DIR) == before, "Tests changed staged bytes")
    save(ROOT / "build/tests.json", results)


def variant(tree, profile, log, phase):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("KITLIB_", "STS2_", "GH_", "GITHUB_", "NEXUS_", "STEAM_"))}
    env.update(
        STS2_PROFILE=profile,
        STS2_COMPILE_PROFILE=profile,
        KITLIB_RELEASE_BUILD="1",
        DOTNET_CLI_USE_MSBUILD_SERVER="0",
        MSBUILDDISABLENODEREUSE="1",
        UseSharedCompilation="false",
        DisableFrameworkModsAfterRestore="true",
        DOTNET_ROLL_FORWARD="Major",
        DOTNET_CLI_UI_LANGUAGE="en",
        PYTHONIOENCODING="utf-8",
        NUGET_PACKAGES=str(tree / "packages"),
    )
    with log.open("w", encoding="utf-8") as f:
        result = subprocess.run(
            [sys.executable, "-m", "lib.release_build", phase, profile], cwd=tree / "scripts", env=env, stdout=f, stderr=f
        )
    text = log.read_text(encoding="utf-8", errors="replace")
    if result.returncode:
        codes = sorted(set(re.findall(r"\b(?:MSB|CS|NU|NETSDK)\d{4}\b", text)))
        require(False, f"{profile} {phase} failed. Run make check for details. Codes {codes}")
    if phase == "test":
        return json.loads((tree / "build/tests.json").read_bytes())
    match = re.search(r"Checked: (\d+), skipped: (\d+), failed: 0\b", text)
    require(match and int(match[1]) > 0, "Missing API gate result")
    skips = re.findall(r"^\[SKIP\] (.+)$", text, re.M)
    require(
        len(skips) == int(match[2]) and all(s.endswith(("(profile override)", "runtime resolved)")) for s in skips),
        "Unexpected API skips",
    )
    return {
        "api_checked": int(match[1]),
        "api_skipped": int(match[2]),
        "skip_reasons": skips,
    }


def refs(root):
    return {p: json.loads((ref_root(root, p) / "ref-manifest.json").read_bytes()) for _, p in VARIANT_TARGETS}


def assemble(root, trees, target, version, notes):
    from publish_steam import stage

    content = target / "workshop/content"
    content.mkdir(parents=True)
    for label, profile in VARIANT_TARGETS:
        source = trees[profile] / "build/KitLib-release"
        shutil.copytree(source / "lib" / label, content / "lib" / label)
    # Only the beta loader is distributed. All variants have been staged and tested separately.
    for name in bundle._ZIP_ROOT_FILES:
        shutil.copy2(trees["beta"] / "build/KitLib-release" / name, content / name)
    bundle.package_zip(content, version=version, output=target)
    en, zh = notes
    (target / "notes.md").write_text(en + "\n\n---\n\n" + zh + "\n", encoding="utf-8")
    (target / "nexus.txt").write_text(nexus_description(root, version, notes), encoding="utf-8")
    stage(root, target / "workshop", version, en, zh)


def nexus_description(root, version, notes):
    from md_to_nexus import convert_markdown

    description = "\n\n[line]\n\n".join(map(convert_markdown, notes))
    if len(description.encode("utf-16-le")) > 510:
        description = (
            f"KitLib v{version} · Stable {VARIANT_TARGETS[0][0]} / Beta {VARIANT_TARGETS[1][0]}\n"
            f"Release notes / 更新日志: https://github.com/{REPO}/blob/{git(root, 'rev-parse', 'HEAD')}/CHANGELOG.md"
        )
    return description


def check(root, folder):
    """Compare against both the frozen inventory and the current commit's declared contract."""
    from publish_steam import verify_stage, settings
    from lib.release_channels import targets

    manifest = folder / "manifest.json"
    require(manifest.is_file() and not manifest.is_symlink(), "No frozen release for this commit. Run build")
    meta = json.loads(manifest.read_bytes())
    version = version_of(root)
    date, en, zh = release_notes(root, version)
    require(meta["schema"] == 1 and meta["product"] == "KitLib" and meta["repository"] == REPO, "Wrong release identity")
    require(
        meta["version"] == version
        and meta["tag"] == "v" + version
        and meta["date"] == date
        and meta["sha"] == clean_head(root),
        "Release commit or version mismatch",
    )
    require(meta["games"] == refs(root) and meta["targets"] == targets(root), "Release pins or targets changed")
    for _, profile in VARIANT_TARGETS:
        row = meta["checks"][profile]
        require(len(row["skip_reasons"]) == row["api_skipped"], "Incomplete API coverage report")
        require(row["api_checked"] > 0 and all(row["tests"][s] > 0 for s in TESTS), "Missing test results")
    payload = folder / "payload"
    require(meta["files"] == inventory(payload), "Frozen artifact hash or file list mismatch")
    require(
        {p.name for p in payload.iterdir()} == {"notes.md", "nexus.txt", mod_zip_name(version), "workshop"},
        "Unexpected distribution files",
    )
    workshop = payload / "workshop"
    verify_stage(workshop, meta["targets"]["steam"])
    require(json.loads((workshop / "workshop.json").read_bytes()) == settings(root, version, en, zh), "Wrong Workshop metadata")
    require(
        (payload / "nexus.txt").read_text(encoding="utf-8") == nexus_description(root, version, (en, zh)), "Wrong Nexus notes"
    )
    require(
        (root / "assets/mod_image.png").read_bytes()
        == (workshop / "image.png").read_bytes()
        == (workshop / "content/mod_image.png").read_bytes(),
        "Wrong release artwork",
    )
    content = payload / "workshop/content"
    bundle.verify_zip(payload / mod_zip_name(version), content)
    require((payload / "notes.md").read_text(encoding="utf-8") == en + "\n\n---\n\n" + zh + "\n", "Wrong release notes")
    for dll in content.rglob("Kit*.dll"):
        require((version + "+" + meta["sha"]).encode() in dll.read_bytes(), f"Wrong informational version or SHA in {dll.name}")
    return meta


def freeze(root: Path, folder: Path, jobs: int):
    from lib.release_channels import targets

    version = version_of(root)
    sha = clean_head(root)
    require(folder.name == sha, "Commit changed before snapshot")
    date, en, zh = release_notes(root, version)
    destinations = targets(root)
    if folder.exists():
        return check(root, folder)
    verify_refs(root)
    sdk = subprocess.check_output(["dotnet", "--version"], cwd=root, text=True).strip()
    folder.parent.mkdir(parents=True, exist_ok=True)
    with (
        tempfile.TemporaryDirectory(dir=folder.parent, prefix=".freeze-") as scratch,
        tempfile.TemporaryDirectory(prefix="kitlib-") as temp,
    ):
        staging = Path(scratch)
        trees = {}
        try:
            for _, profile in VARIANT_TARGETS:
                tree = Path(temp) / profile
                git(root, "worktree", "add", "--detach", str(tree), sha)
                trees[profile] = tree
            with ThreadPoolExecutor(max_workers=jobs) as pool:

                def run_phase(phase):
                    futures = {p: pool.submit(variant, tree, p, Path(temp) / (p + ".log"), phase) for p, tree in trees.items()}
                    return {p: job.result() for p, job in futures.items()}

                checks = run_phase("build")
                loader = "build/KitLib-release/KitLib.dll"
                shutil.copy2(trees["beta"] / loader, trees["stable"] / loader)
                for profile, results in run_phase("test").items():
                    checks[profile]["tests"] = results
            payload = staging / "payload"
            assemble(root, trees, payload, version, (en, zh))
            meta = dict(
                schema=1,
                product="KitLib",
                repository=REPO,
                version=version,
                tag="v" + version,
                sha=sha,
                date=date,
                games=refs(root),
                targets=destinations,
                files=inventory(payload),
                checks=checks,
                host=dict(dotnet=sdk, system=platform.system(), arch=platform.machine(), python=platform.python_version()),
            )
            save(staging / "manifest.json", meta)
            check(root, staging)
        finally:
            for tree in trees.values():
                git(root, "worktree", "remove", "--force", str(tree))
        require(clean_head(root) == sha, "Source changed while building")
        staging.rename(folder)
    return meta


if __name__ == "__main__":
    {"build": worker, "test": test_worker}[sys.argv[1]](sys.argv[2])
