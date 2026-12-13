---
name: release
description: Prepare, verify and recover a KitLib release with the standard Python CLI. Keep publication separate from preparation.
---

Work at the repository root. Read `RELEASE.md` for prerequisites, channel semantics and incident handling. Use `python3 scripts/release_cli.py` for every step below. Never put secrets on the command line.

1. Run `status`, `history` and `doctor`. Identify missing tools and distinguish an expected pending changelog from a failed gate. Use the changelog skill to review the actual diff and prepare a paired JSON file outside the repository. If the manifest is already ahead, choose `--version X.Y.Z` to finish that version.
2. Preview `prepare --version X.Y.Z --notes PATH` or `prepare --bump patch --notes PATH`. For an authorized version edit, repeat with `--write` and review the three files. Follow the requested branch and PR process. Do not edit CLR versions, game pins or dependencies for a product bump.
3. On a clean final commit run `build --jobs 2`, `verify` and `publish --channels github,nexus,steam --dry-run`. Record the SHA, manifest digest and checks. Stop here for preparation tasks. Never infer authority to merge, tag, push a tag, upload or publish from a request to prepare.
4. Actual publication needs explicit channel authorization, an existing local and remote final tag on the exact main commit, and passing main push CI. Run `preflight --channels LIST`, then only when explicitly authorized `publish --channels LIST --apply --confirm DIGEST`. Check every receipt. Do not invoke adapters directly.
5. For partial results, inspect `status`. An authorized `resume --channels LIST --apply --confirm DIGEST` skips confirmed successes. Never clear the journal, expand the channel list or rebuild for a retry. Verify uncertain outcomes against the platform before using `reconcile`. Report remaining blockers and the manifest location.
