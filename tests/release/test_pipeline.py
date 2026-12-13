"""Offline end-to-end release rehearsal. No credentials, tags, game install or remote access."""

import contextlib
import io
import os
import shutil
import sys
import tempfile
import threading
import unittest
import zipfile
from pathlib import Path
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import package_bundle as bundle  # noqa: E402
import release_cli as cli  # noqa: E402
from lib import release_build as build, release_channels as channels, release_notes as notes  # noqa: E402
from lib.release_store import REPO, ReleaseError, digest, inventory, locked, save  # noqa: E402

SHA = "a" * 40
VERSION = "1.2.3"
DATE = "2026-12-13"
ZIP = "KitLib-v1.2.3.zip"


class Fixture(unittest.TestCase):
    def use(self, replacement):
        result = replacement.start()
        self.addCleanup(replacement.stop)
        return result

    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = root = Path(tmp.name)
        self.use(patch.dict(os.environ, STS2_WORKSHOP_ID="781", NEXUS_FILE_GROUP_ID="564"))
        save(root / "KitLib.json", {"id": "KitLib", "version": VERSION})
        (root / "release.env").write_text("STS2_WORKSHOP_ID=781\nNEXUS_FILE_GROUP_ID=564\n")
        for file, text in zip(notes.FILES, ("Fixed input", "修复输入")):
            (root / file).write_text(f"## [Unreleased]\n\n## [{VERSION}] - {DATE}\n\n### Fixed\n\n- {text}\n", encoding="utf-8")
        self.use(patch.object(notes, "git", return_value=SHA))
        self.use(patch.object(notes, "previous", return_value="v1.2.3"))
        self.tags = self.use(patch.object(notes, "tags", return_value=[VERSION]))
        self.store = root / "common"
        self.use(patch.object(cli, "git", return_value=SHA))
        self.use(patch.object(cli, "store", return_value=self.store))
        self.use(patch.object(cli, "ROOT", root))
        self.use(patch.object(cli, "clean_head", return_value=SHA))
        self.use(patch.object(build, "clean_head", return_value=SHA))
        self.use(patch.object(build, "git", return_value=SHA))

    def invoke(self, *args):
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            return cli.main(args)


class Notes(Fixture):
    def setUp(self):
        super().setUp()
        self.extra = {"base": "v1.2.3", "head": SHA, "entries": [{"section": "Added", "en": "Menu", "zh": "菜单"}]}

    def test_bumps_migrate_both_unreleased_and_keep_history(self):
        for lang, line in zip(notes.FILES, ("Input", "输入")):
            file = self.root / lang
            file.write_text(
                file.read_text(encoding="utf-8").replace("[Unreleased]", f"[Unreleased]\n\n### Fixed\n\n- {line}"),
                encoding="utf-8",
            )
        for bump, expected in (("major", "2.0.0"), ("minor", "1.3.0"), ("patch", "1.2.4")):
            new, edits = notes.plan(self.root, bump=bump, notes=self.extra, date=DATE)
            self.assertEqual(expected, new)
            self.assertEqual(VERSION, notes.version_of(self.root))
        notes.apply(edits)
        self.assertEqual(new, notes.version_of(self.root))
        date, en, zh = notes.release_notes(self.root, new)
        self.assertEqual(DATE, date)
        self.assertEqual(
            ["### Fixed\n\n- Input\n\n### Added\n\n- Menu", "### Fixed\n\n- 输入\n\n### Added\n\n- 菜单"], [en, zh]
        )
        self.assertIn("Fixed input", (self.root / notes.FILES[0]).read_text())

    def test_explicit_already_bumped_and_rejections(self):
        for v in (VERSION, "0.8.4", "1.02.4", "v1.3.0", "2.0.0-rc.1"):
            with self.assertRaises(ReleaseError):
                notes.plan(self.root, version=v, notes=self.extra, date=DATE)
        save(self.root / "KitLib.json", {"id": "KitLib", "version": "1.3.0"})
        self.assertEqual("1.3.0", notes.plan(self.root, version="1.3.0", notes=self.extra, date=DATE)[0])
        self.tags.return_value = ["1.3.0"]
        with self.assertRaises(ReleaseError):
            notes.plan(self.root, version="1.3.0", notes=self.extra, date=DATE)

    def test_stale_history_translation_and_duplicate(self):
        for change in (
            {"head": "a"},
            {"base": "v1.0.0"},
            {"entries": self.extra["entries"] * 2},
            {"entries": [dict(self.extra["entries"][0], en="Game v0.115.0")]},
            {"entries": [dict(self.extra["entries"][0], zh="Menu")]},
        ):
            with self.assertRaises(ReleaseError):
                notes.plan(self.root, bump="minor", notes={**self.extra, **change}, date=DATE)
        path = self.root / notes.FILES[1]
        path.write_text(path.read_text(encoding="utf-8").replace(DATE, "2026-12-10"), encoding="utf-8")
        with self.assertRaises(ReleaseError):
            notes.plan(self.root, bump="minor", notes=self.extra, date=DATE)

    def test_write_refuses_remote_tag_and_partial_edit_rolls_back(self):
        file = self.root / "notes.json"
        save(file, self.extra)
        args = ["prepare", "--bump", "patch", "--notes", str(file), "--date", DATE]
        before = inventory(self.root)
        with patch.object(cli.publish_release, "gh", return_value="v1.2.4") as remote:
            self.assertEqual(0, self.invoke(*args))
            remote.assert_not_called()
            self.assertEqual(1, self.invoke(*args, "--write"))
            remote.assert_called_once()
        for name, hashed in before.items():
            self.assertEqual(hashed, digest(self.root / name))
        _, edits = notes.plan(self.root, bump="patch", notes=self.extra, date=DATE)
        real = notes.atomic_write

        def fail_second(p, data):
            if p.name == notes.FILES[1]:
                raise OSError()
            real(p, data)

        with patch.object(notes, "atomic_write", side_effect=fail_second), self.assertRaises(OSError):
            notes.apply(edits)
        for name, hashed in before.items():
            self.assertEqual(hashed, digest(self.root / name))


class Pipeline(Fixture):
    def setUp(self):
        super().setUp()
        root = self.root
        self.frozen = self.store / "snapshots" / SHA
        self.folder = self.store / "journals" / VERSION
        self.payload = self.frozen / "payload"
        self.use(patch.object(bundle, "MANIFEST_SRC", root / "KitLib.json"))
        self.use(patch.object(build, "refs", return_value={"stable": "older", "beta": "newer"}))
        save(root / "workshop.json", {"title": "KitLib"})
        (root / "assets").mkdir()
        (root / "assets/mod_image.png").write_bytes(b"preview")
        trees = {}
        checks = {}
        for label, profile in build.VARIANT_TARGETS:
            trees[profile] = root / profile
            stage = trees[profile] / "build/KitLib-release"
            variant = stage / "lib" / label
            (variant / "modules").mkdir(parents=True)
            (variant / bundle.COMPAT_MARKER).write_text(label)
            for file in [
                stage / "KitLib.dll",
                variant / bundle.CORE_DLL,
                variant / bundle.FACADE_DLL,
                variant / "Semver.dll",
                variant / "Microsoft.Extensions.Primitives.dll",
                *(variant / "modules" / (name + ".dll") for name in bundle.PRODUCTS["KitLib"].satellite_dlls),
            ]:
                file.write_bytes(f"MZ KitLib.Sts2/{label} {VERSION}+{SHA}".encode())
            shutil.copyfile(root / "assets/mod_image.png", stage / "mod_image.png")
            shutil.copyfile(root / "KitLib.json", stage / "mod_manifest.json")
            checks[profile] = dict(tests=dict.fromkeys(build.TESTS, 1), api_checked=3, api_skipped=0, skip_reasons=[])
        with contextlib.redirect_stdout(io.StringIO()):
            build.assemble(root, trees, self.payload, VERSION, notes.release_notes(root, VERSION)[1:])
        self.meta = dict(
            schema=1,
            repository=REPO,
            product="KitLib",
            date=DATE,
            version=VERSION,
            sha=SHA,
            tag="v" + VERSION,
            games=build.refs(root),
            targets=channels.targets(root),
            checks=checks,
            files=inventory(self.payload),
        )
        self.manifest = self.frozen / "manifest.json"
        save(self.manifest, self.meta)
        self.token = digest(self.manifest)
        self.gate = self.use(patch.object(cli.publish_release, "gate", return_value="99"))
        self.fakes = {c: Mock() for c in cli.ALL}
        self.use(patch.dict(channels.CHANNELS, self.fakes))
        for name, fake in self.fakes.items():
            fake.publish.side_effect = self.success

    def success(self, payload, meta, committing):
        self.assertEqual(self.meta["files"], inventory(payload))
        self.assertNotEqual(payload, self.payload)
        committing()
        return "verified"

    def apply(self, verb="publish", *args):
        return self.invoke(verb, *args, "--apply", "--confirm", self.token)

    def test_dry_run_default_preview_and_missing_confirmation(self):
        old = inventory(self.root)
        for args in (["publish", "--dry-run"], ["github"], ["publish"], ["verify"], ["build", "--dry-run"]):
            self.assertEqual(0, self.invoke(*args))
        self.assertEqual(old, inventory(self.root))
        self.assertEqual(1, self.invoke("publish", "--apply"))
        self.assertEqual(1, self.invoke("publish", "--apply", "--confirm", "bad"))
        with self.assertRaises(SystemExit):
            self.invoke("publish", "--apply", "--dry-run")
        self.assertFalse(self.folder.exists())
        self.gate.assert_not_called()

    def test_hash_extra_file_wrong_target_and_mixed_zip_block_before_network(self):
        path = self.payload / ZIP
        original = path.read_bytes()
        path.write_bytes(b"bad")
        self.assertEqual(1, self.apply())
        path.write_bytes(original)
        (self.payload / "extra").touch()
        self.assertEqual(1, self.apply())
        (self.payload / "extra").unlink()
        with patch.dict(os.environ, STS2_WORKSHOP_ID="333"):
            self.assertEqual(1, self.apply())
        with zipfile.ZipFile(path, "a") as archive:
            archive.writestr("KitLib/lib/evil.dll", b"bad")
        self.meta["files"] = inventory(self.payload)
        save(self.manifest, self.meta)
        with self.assertRaises(SystemExit):
            build.check(self.root, self.frozen)
        self.gate.assert_not_called()

    def test_reuse_never_rebuilds_or_modifies_frozen_bytes(self):
        old = inventory(self.frozen)
        with patch.object(build, "variant") as worker:
            self.assertEqual(0, self.invoke("build"))
            worker.assert_not_called()
        self.assertEqual(old, inventory(self.frozen))

    def test_concurrent_channels_partial_failure_resume_and_idempotence(self):
        barrier = threading.Barrier(3, timeout=5)
        old = inventory(self.frozen)

        def send(*args):
            barrier.wait()
            return self.success(*args)

        def failed(*args):
            barrier.wait()
            raise TimeoutError("simulated-private-value")

        self.fakes["steam"].publish.side_effect = self.fakes["github"].publish.side_effect = send
        nexus = self.fakes["nexus"]
        nexus.publish.side_effect = failed
        self.assertEqual(1, self.apply())
        self.assertEqual("failed", channels.read(self.folder / "nexus.json", self.token)["status"])
        self.assertNotIn("simulated-private-value", (self.folder / "nexus.json").read_text())
        self.assertEqual(1, self.apply("publish", "--channels", "github"))
        nexus.publish.side_effect = self.success
        self.assertEqual(0, self.apply("resume"))
        self.assertEqual(0, self.apply())
        self.assertEqual([1, 2, 1], [p.publish.call_count for p in self.fakes.values()])
        self.assertEqual([1, 2, 1], [p.preflight.call_count for p in self.fakes.values()])
        self.assertEqual(old, inventory(self.frozen))

    def test_reconcile_required_after_uncertain_commit(self):
        def lost_reply(payload, meta, committing):
            committing()
            raise TimeoutError()

        self.fakes["nexus"].publish.side_effect = lost_reply
        self.assertEqual(1, self.apply("nexus"))
        self.assertEqual(1, self.apply("resume"))
        self.fakes["nexus"].publish.assert_called_once()
        self.assertEqual(0, self.invoke("reconcile", "--channel", "nexus", "--outcome", "published", "--confirm", self.token))
        self.assertEqual(0, self.apply("resume"))
        self.fakes["nexus"].publish.assert_called_once()

    def test_interruption_queued_and_committing(self):
        save(self.folder / "plan.json", {"manifest": self.token, "channels": ["github", "nexus"]})
        channels.record(self.folder / "github.json", self.token, "started")
        channels.record(self.folder / "github.json", self.token, "committing")
        self.assertEqual(1, self.apply("resume"))
        self.assertEqual(
            0, self.invoke("reconcile", "--channel", "github", "--outcome", "not-published", "--confirm", self.token)
        )
        self.assertEqual(0, self.apply("resume"))
        self.fakes["steam"].publish.assert_not_called()

    def test_resume_never_expands_plan_or_accepts_different_snapshot(self):
        self.assertEqual(1, self.apply("resume"))
        self.assertEqual(0, self.apply("github"))
        self.assertEqual(1, self.apply("resume", "--channels", "github,steam"))
        self.meta["host"] = {"arch": "other"}
        save(self.manifest, self.meta)
        self.token = digest(self.manifest)
        self.assertEqual(1, self.apply("steam"))
        self.fakes["steam"].publish.assert_not_called()

    def test_lock_and_preflight_failure_prevent_any_worker(self):
        with locked(self.store):
            self.assertEqual(1, self.apply())
        self.gate.assert_not_called()
        self.assertEqual(0, self.invoke("preflight"))
        self.fakes["steam"].preflight.side_effect = RuntimeError()
        self.assertEqual(1, self.apply())
        for p in self.fakes.values():
            p.publish.assert_not_called()
        self.assertFalse(self.folder.exists())
