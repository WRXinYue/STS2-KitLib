"""Version and paired Keep a Changelog edits. No network or text generation."""

from __future__ import annotations

import datetime as dt
import json
import re
from pathlib import Path

from lib.release_store import atomic_write, git, require

FILES = ("CHANGELOG.md", "CHANGELOG.zh-CN.md")
SECTIONS = ("Added", "Changed", "Fixed", "Removed", "Deprecated", "Security")
NUMBER = r"(?:0|[1-9][0-9]*)"
VERSION = rf"{NUMBER}\.{NUMBER}\.{NUMBER}"
HEADER = re.compile(rf"^## \[({VERSION})\] - (\d{{4}}-\d{{2}}-\d{{2}})$", re.M)


def parts(version: str) -> tuple[int, ...]:
    require(re.fullmatch(VERSION, version), "Expected a final SemVer X.Y.Z without prefix or leading zeroes")
    return tuple(map(int, version.split(".")))


def version_of(root: Path) -> str:
    product = json.loads((root / "KitLib.json").read_text(encoding="utf-8"))
    require(product["id"] == "KitLib", "Unexpected product")
    parts(product["version"])
    return product["version"]


def tags(root: Path) -> list[str]:
    return [s[1:] for s in git(root, "tag", "--list", "v*").splitlines() if re.fullmatch("v" + VERSION, s)]


def previous(root: Path) -> str:
    found = [s[1:] for s in git(root, "tag", "--merged", "HEAD").splitlines() if re.fullmatch("v" + VERSION, s)]
    require(found, "No reachable final tag. Fetch complete history and tags first")
    return "v" + max(found, key=parts)


def split(text: str):
    positions = list(HEADER.finditer(text))
    require(positions and text.count("## [Unreleased]") == 1, "Expected one Unreleased section followed by dated releases")
    intro, current = text[: positions[0].start()].split("## [Unreleased]")
    require(not re.search(r"^## ", intro + current, re.M), "Malformed release header")
    history = [(m[1], m[2]) for m in positions]
    require(len(set(v for v, _ in history)) == len(history), "Duplicate release version in changelog")
    require(len(history) == len(re.findall(r"^## ", text, re.M)) - 1, "Malformed release history")
    return intro, current.strip(), history, text[positions[0].start() :]


def entries(body: str) -> dict[str, list[str]]:
    result = {}
    seen = set()
    for raw in body.splitlines():
        line = raw.strip()
        if not line:
            continue
        if line.startswith("### "):
            section = line[4:]
            require(section in SECTIONS and section not in result, "Unknown or repeated changelog section")
            result[section] = []
        else:
            require(result and line.startswith("- ") and line[2:].strip(), "Use one nonempty line per changelog bullet")
            item = line[2:].strip()
            require(item.casefold() not in seen, "Duplicate changelog bullet")
            seen.add(item.casefold())
            result[next(reversed(result))].append(item)
    require(all(result.values()), "Empty changelog section")
    return result


def validate_pair(en: str, zh: str, *, allow_empty=False):
    left, right = entries(en), entries(zh)
    require(allow_empty or left, "Missing player-facing release notes")
    require(list(left) == list(right), "Bilingual headings differ")
    for key, items in left.items():
        require(len(items) == len(right[key]), "Bilingual bullet counts differ")
        for a, b in zip(items, right[key]):
            require(
                re.search(r"[a-zA-Z]", a) and re.search(r"[\u3400-\u9fff]", b) and a != b,
                "Supply distinct English and Chinese bullets",
            )
            require(re.findall(VERSION, a) == re.findall(VERSION, b), "Version references differ between translations")
    return left, right


def read_pair(root: Path):
    pair = [split((root / f).read_text(encoding="utf-8")) for f in FILES]
    require(pair[0][2] == pair[1][2], "Changelog versions or dates differ")
    return pair


def release_notes(root: Path, version: str):
    pair = read_pair(root)
    newest, date = pair[0][2][0]
    require(
        newest == version and all(not p[1] for p in pair), "Run prepare and commit matching changelogs with empty Unreleased"
    )
    require(all(parts(newest) > parts(v) and date >= d for v, d in pair[0][2][1:]), "Release history is ahead of this version")
    dt.date.fromisoformat(date)
    bodies = [re.split("^## ", p[3], flags=re.M)[1].partition("\n")[2].strip() for p in pair]
    validate_pair(*bodies)
    return date, *bodies


def plan(root: Path, *, version=None, bump=None, notes=None, date=None) -> tuple[str, dict]:
    current = version_of(root)
    pair = read_pair(root)
    last, released = pair[0][2][0]
    require(parts(current) >= parts(last), "Manifest is behind changelogs")
    require(bool(version) != bool(bump), "Choose either --version or --bump")
    if bump:
        i = ("major", "minor", "patch").index(bump)
        nums = list(parts(current))
        nums[i] += 1
        version = ".".join(map(str, nums[: i + 1] + [0] * (2 - i)))
    require(
        parts(version) >= parts(current) and parts(version) > max(parts(v) for v, _ in pair[0][2]), "Duplicate or older version"
    )
    require(all(parts(version) > parts(v) for v in tags(root)), "Existing or newer local release tag")
    date = date or dt.date.today().isoformat()
    require(dt.date.fromisoformat(date).isoformat() == date and date >= released, "Invalid or regressing release date")
    texts = validate_pair(pair[0][1], pair[1][1], allow_empty=True)
    if notes is not None:
        require(
            set(notes) == {"base", "head", "entries"}
            and notes["base"] == previous(root)
            and notes["head"] == git(root, "rev-parse", "HEAD"),
            "Stale notes range. Refresh history and review the actual diff",
        )
        require(isinstance(notes["entries"], list), "Expected paired entries")
        for item in notes["entries"]:
            require(set(item) == {"section", "en", "zh"} and item["section"] in SECTIONS, "Expected section, en and zh")
            for language, group in zip(("en", "zh"), texts):
                line = item[language].strip()
                require(line and len(line.splitlines()) == 1, "One line per entry")
                group.setdefault(item["section"], []).append(line)
    bodies = [
        "\n\n".join("### " + k + "\n\n" + "\n".join("- " + b for b in values) for k, values in group.items()) for group in texts
    ]
    validate_pair(*bodies)
    result = {
        root / f: f"{p[0]}## [Unreleased]\n\n## [{version}] - {date}\n\n{body}\n\n{p[3]}"
        for f, p, body in zip(FILES, pair, bodies)
    }
    manifest = root / "KitLib.json"
    result[manifest], n = re.subn(
        r'("version"\s*:\s*")[^"]+(")', lambda m: m[1] + version + m[2], manifest.read_text(encoding="utf-8")
    )
    require(n == 1, "Ambiguous product version")
    return version, result


def apply(changes: dict):
    old = {path: path.read_bytes() for path in changes}
    written = []
    try:
        for path, text in changes.items():
            atomic_write(path, text.encode())
            written.append(path)
    except BaseException:
        for path in reversed(written):
            atomic_write(path, old[path])
        raise
