"""Shared, local release storage. Keep receipts outside build/ and across worktrees."""

from __future__ import annotations

import hashlib
import json
import os
import subprocess
import tempfile
from contextlib import contextmanager
from pathlib import Path

REPO = "WRXinYue/STS2-KitLib"


class ReleaseError(RuntimeError):
    pass


def require(ok, message):
    if not ok:
        raise ReleaseError(message)


def git(root, *args):
    return subprocess.run(
        ["git", *args],
        cwd=root,
        env={k: v for k, v in os.environ.items() if k != "NEXUS_API_KEY"},
        text=True,
        encoding="utf-8",
        capture_output=True,
        timeout=60,
        check=True,
    ).stdout.strip()


def clean_head(root):
    require(not git(root, "status", "--porcelain", "--untracked-files=normal"), "Commit changes and use a clean working tree")
    return git(root, "rev-parse", "HEAD")


def store(root):
    return (root / git(root, "rev-parse", "--git-common-dir")).resolve() / "kitlib-releases"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def inventory(folder):
    require(folder.is_dir() and not folder.is_symlink(), "Missing or linked release directory")
    files = {}
    for path in sorted(folder.rglob("*")):
        require(not path.is_symlink() and (path.is_dir() or path.is_file()), "Unexpected link or special file")
        if path.is_file():
            files[path.relative_to(folder).as_posix()] = digest(path)
    return files


def atomic_write(path: Path, data: bytes):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as f:
        tmp = Path(f.name)
        try:
            f.write(data)
            f.flush()
            os.fsync(f.fileno())
        except BaseException:
            f.close()
            tmp.unlink(missing_ok=True)
            raise
    try:
        if path.exists():
            tmp.chmod(path.stat().st_mode & 0o777)
        os.replace(tmp, path)
        if os.name == "posix":
            fd = os.open(path.parent, os.O_RDONLY)
            try:
                os.fsync(fd)
            finally:
                os.close(fd)
    finally:
        tmp.unlink(missing_ok=True)


def save(path, data):
    atomic_write(path, (json.dumps(data, ensure_ascii=False, indent=2, sort_keys=True) + "\n").encode())


@contextmanager
def locked(folder: Path):
    folder.mkdir(parents=True, exist_ok=True)
    with (folder / "release.lock").open("a+b") as f:
        try:
            if os.name == "nt":
                import msvcrt

                f.seek(0)
                msvcrt.locking(f.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl

                fcntl.flock(f.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as exc:
            raise ReleaseError("Another release operation holds the repository lock") from exc
        yield
