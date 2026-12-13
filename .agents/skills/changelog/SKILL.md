---
name: changelog
description: Draft paired, evidence-based English and Chinese player notes for KitLib and its bundled modules.
---

Run `python3 scripts/release_cli.py history` from the repository root. Use the printed base tag and full HEAD. Inspect `git diff BASE..HEAD -- PATHS`, relevant tests and existing Unreleased entries in both root changelogs. Resolve stale or incomplete history before writing.

- Include only observable player or mod-user outcomes supported by the changes. Avoid implementation trivia, CI, speculation, duplicate bullets and generic filler. Keep one line per change. Use matching versions and scope in both languages. Verify translations yourself.
- For a notes-only task edit matching `## [Unreleased]` sections in `CHANGELOG.md` and `CHANGELOG.zh-CN.md`. Use the same English section headings and item order. Never commit, bump, tag or publish as part of this skill.
- For release preparation provide only additional items in a UTF-8 JSON file outside the worktree. Follow the `RELEASE.md` schema with `base`, `head` and paired `entries`. Run `python3 scripts/release_cli.py prepare --version X.Y.Z --notes PATH` to preview migration. If all items already exist in Unreleased, omit `--notes`. If there is no verified player-facing change, report that and leave the release pending.
- Do not rewrite historical sections unless specifically asked to correct them. Hand release edits to the release procedure. No external text generation service is required.
