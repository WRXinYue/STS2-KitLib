"""Exercise the wire contracts without a client, gh account, key or remote write."""

import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import publish_nexus as nexus  # noqa: E402
import publish_release as github  # noqa: E402
import publish_steam as steam  # noqa: E402
from lib import release_http as http  # noqa: E402
from lib.release_store import REPO, ReleaseError, save, digest, inventory  # noqa: E402

SHA = "1" * 40
ZIP = "KitLib-v1.2.3.zip"
TAG = "v1.2.3"


class Adapters(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.payload = self.root / "payload"
        self.payload.mkdir()
        (self.payload / ZIP).write_bytes(b"frozen")
        (self.payload / "nexus.txt").write_text("notes")
        self.meta = dict(
            tag=TAG, sha=SHA, version=TAG[1:], targets={"steam": "781", "nexus": "567"}, files=inventory(self.payload)
        )
        save(self.root / "manifest.json", self.meta)

    @patch.object(github, "git", return_value=SHA)
    @patch.object(github, "gh", return_value=TAG)
    @patch.object(github, "api")
    def test_main_annotated_tag_ci_and_cross_channel_digest(self, api, gh, git):
        repository = dict(full_name=REPO, archived=False, permissions=dict(push=True))
        jobs = [dict(name=name, conclusion="success") for name in ("check", "Build and test (stable)", "Build and test (beta)")]
        ci = dict(head_sha=SHA, conclusion="success", id=12)
        asset = dict(name=ZIP, digest="sha256:" + self.meta["files"][ZIP])
        good = [
            repository,
            dict(commit=dict(sha=SHA)),
            dict(object=dict(type="tag", sha="other")),
            dict(object=dict(type="commit", sha=SHA)),
            dict(workflow_runs=[ci]),
            dict(jobs=jobs),
            dict(draft=False, assets=[asset]),
        ]
        api.side_effect = good
        self.assertEqual("12", github.gate(self.root, self.meta, write=False))
        for index, value in [
            (1, dict(commit=dict(sha="moved"))),
            (3, dict(object=dict(type="commit", sha="moved"))),
            (4, dict(workflow_runs=[dict(ci, conclusion="failure")])),
            (5, dict(jobs=jobs[:-1])),
            (6, dict(draft=False, assets=[dict(asset, digest="wrong")])),
        ]:
            api.side_effect = good[:index] + [value]
            with self.assertRaises(ReleaseError):
                github.gate(self.root, self.meta, write=False)
        api.side_effect = [dict(repository, permissions=dict(push=False))]
        with self.assertRaises(ReleaseError):
            github.gate(self.root, self.meta, write=True)
        with self.assertRaises(ReleaseError):
            github.preflight(self.meta)
        git.side_effect = subprocess.CalledProcessError(1, ["git"])
        with self.assertRaisesRegex(ReleaseError, "Missing local"):
            github.gate(self.root, self.meta, write=True)

    @patch.object(github, "gh")
    @patch.object(github, "api")
    def test_github_receipt_checks_both_digests(self, api, gh):
        assets = [
            dict(name=ZIP, digest="sha256:" + self.meta["files"][ZIP]),
            dict(name="manifest.json", digest="sha256:" + digest(self.root / "manifest.json")),
        ]
        api.return_value = dict(draft=False, tag_name=TAG, id=12, assets=assets)
        self.assertEqual("12", github.publish(self.payload, self.meta, Mock()))
        self.assertIn("--verify-tag", gh.call_args.args)
        assets[1]["digest"] = "wrong"
        with self.assertRaises(ReleaseError):
            github.publish(self.payload, self.meta, Mock())

    @patch.object(nexus, "api")
    def test_nexus_team_file_and_duplicate(self, api):
        team = dict(affiliation="owner", mod=dict(id="78", name="KitLib", game=dict(name="Slay the Spire 2")))
        page = dict(data=dict(mods=[team]), meta=dict(page=1, page_size=20, total_count=1))
        files = dict(mod_files=[dict(id="567", versions_count=1)])
        api.side_effect = [page, files, dict(versions=[dict(version="1.1.0")])]
        nexus.preflight(self.meta)
        team["mod"]["game"]["name"] = "Slay The Spire II"
        api.side_effect = [page, files, dict(versions=[dict(version="1.1.0")])]
        nexus.preflight(self.meta)
        team["mod"]["game"]["name"] = "Slay the Spire"
        api.side_effect = [page]
        with self.assertRaises(ReleaseError):
            nexus.preflight(self.meta)
        team["mod"]["game"]["name"] = "Slay The Spire II"
        api.side_effect = [page, files, dict(versions=[dict(version=TAG)])]
        with self.assertRaises(ReleaseError):
            nexus.preflight(self.meta)
        api.side_effect = [page, dict(mod_files=[])]
        with self.assertRaises(ReleaseError):
            nexus.preflight(self.meta)

    @patch.object(nexus, "api")
    @patch.object(nexus, "request")
    def test_nexus_multipart_exact_bytes_and_commit_boundary(self, request, api):
        api.side_effect = [
            dict(id="up", part_size_bytes=4, part_presigned_urls=["u1", "u2"], complete_presigned_url="end"),
            {},
            dict(state="available"),
            dict(file=dict(id="567"), version=dict(id="9")),
        ]
        request.side_effect = [(b"", dict(ETag='"one"')), (b"", dict(ETag='"two"')), (b"<CompleteMultipartUploadResult/>", {})]
        callback = Mock()
        self.assertEqual("9", nexus.publish(self.payload, self.meta, callback))
        callback.assert_called_once()
        self.assertEqual([b"froz", b"en"], [call.kwargs["data"] for call in request.call_args_list[:2]])
        self.assertEqual(6, api.call_args_list[0].args[1]["size_bytes"])
        self.assertEqual("/mod-files/567/versions", api.call_args.args[0])
        self.assertEqual("1.2.3", api.call_args.args[1]["version"])

    @patch.object(steam, "uploader")
    @patch.object(steam, "get_json")
    @patch.object(steam, "request")
    @patch.object(steam.subprocess, "run")
    def test_steam_requires_owner_and_previous_version(self, run, request, fetch, uploader):
        uploader.return_value = self.root / "ModUploader"
        run.return_value.stdout = "steam-user 456\n"
        request.return_value = (b'<p id="24"><b> v1.2.1 </b>', {})
        row = dict(result=1, publishedfileid="781", consumer_app_id=steam.STS2_STEAM_APP_ID, creator="456", title="KitLib")
        fetch.return_value = dict(response=dict(publishedfiledetails=[row]))
        steam.preflight(self.meta)
        request.assert_called_with(
            "https://steamcommunity.com/sharedfiles/filedetails/changelog/781",
            headers={"User-Agent": "KitLib release engineering"},
            retry=True,
        )
        row["creator"] = "111"
        with self.assertRaises(ReleaseError):
            steam.preflight(self.meta)
        row["creator"] = "456"
        request.return_value = (b'<p id="24"><b> v1.2.3 </b>', {})
        with self.assertRaises(ReleaseError):
            steam.preflight(self.meta)

    @patch.object(steam, "uploader")
    @patch.object(steam, "visible_versions")
    @patch.object(steam.time, "sleep")
    @patch.object(steam.subprocess, "run")
    def test_steam_private_workspace_and_no_false_success(self, run, sleep, versions, uploader):
        uploader.return_value = self.root / "ModUploader"
        folder = self.payload / "workshop"
        (folder / "content").mkdir(parents=True)
        (folder / "image.png").write_bytes(b"image")
        (folder / "mod_id.txt").write_text("781")
        save(folder / "workshop.json", dict(title="KitLib", changeNote="v1.2.3"))
        before = inventory(self.payload)

        def upload(cmd, **kwargs):
            self.assertNotIn("NEXUS_API_KEY", kwargs["env"])
            self.assertEqual("781", cmd[cmd.index("--id") + 1])
            copy = Path(cmd[cmd.index("-w") + 1])
            self.assertEqual(inventory(folder), inventory(copy))
            (copy / "image.png").unlink()

        run.side_effect = upload
        versions.return_value = ["1.2.1"]
        with self.assertRaises(TimeoutError):
            steam.publish(self.payload, self.meta, Mock())
        versions.return_value = ["1.2.3"]
        self.assertEqual("781", steam.publish(self.payload, self.meta, Mock()))
        self.assertEqual(before, inventory(self.payload))

    @patch.object(http.time, "sleep")
    @patch.object(http.urllib.request, "build_opener")
    def test_timeout_retry_only_for_safe_operations_and_redaction(self, opener, sleep):
        opener.return_value.open.side_effect = TimeoutError("sensitive")
        url = "https://example.invalid/test?signature=private"
        for method, retry, attempts in [("PUT", True, 3), ("GET", True, 3), ("POST", False, 1)]:
            opener.reset_mock()
            with self.assertRaises(ReleaseError) as exc:
                http.request(url, method=method, retry=retry)
            self.assertNotIn("sensitive", str(exc.exception))
            self.assertNotIn("private", str(exc.exception))
            self.assertEqual(attempts, opener.return_value.open.call_count)

    @patch.object(http.time, "sleep")
    @patch.object(http.urllib.request, "build_opener")
    def test_steam_history_self_redirect_only_retries_the_original_read(self, opener, sleep):
        url = "https://steamcommunity.com/sharedfiles/filedetails/changelog/781"
        cases = [
            ("GET", url, {"User-Agent": "KitLib release engineering"}, 3),
            ("GET", url, {"Authorization": "Bearer secret"}, 1),
            ("POST", url, None, 1),
            ("GET", url + "?other", None, 1),
        ]
        for method, target, headers, count in cases:
            opener.reset_mock()
            opener.return_value.open.side_effect = http.urllib.error.HTTPError(url, 302, "", {"Location": target}, None)
            with self.assertRaises(ReleaseError):
                http.request(url, method=method, headers=headers, retry=True)
            self.assertEqual(count, opener.return_value.open.call_count)

    @patch.object(nexus, "env_values", return_value={"NEXUS_API_KEY": "sample-only"})
    def test_nexus_secret_not_exported(self, values):
        with patch.dict(os.environ, clear=True):
            self.assertEqual("sample-only", nexus.credential())
            self.assertNotIn("NEXUS_API_KEY", os.environ)
