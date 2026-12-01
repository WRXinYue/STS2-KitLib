# Contributing to KitLib

### Collaboration

- Use **Conventional Commits** for PR titles and commit messages (`feat:`, `fix:`, `chore:`, `refactor:`, `docs:`, …).
- Keep changes **scoped** to the feature or fix; avoid drive-by reformatting or unrelated file churn.
- Run **`make init`** once per clone — generates `local.props`, `.vscode`, and installs pre-commit hooks via [uv](https://docs.astral.sh/uv/) (`make hooks-install` if hooks are missing).
- Before opening a PR: **`dotnet build KitLib.sln`** (or `make build`), then **`make check`** (`format-check` + `lint-scripts`). If you changed C# formatting, run **`make format`** first. With hooks installed, staged commits run the same checks automatically.
- **CI (GitHub):** push/PR to `main` runs [`.github/workflows/ci.yml`](.github/workflows/ci.yml) (`format-check`, `lint-scripts`). Full mod `dotnet build` is not run in CI (requires a local game `sts2.dll`).
- Do **not** commit `.env`, `local.props`, `build/`, or other generated artifacts listed in [`.gitignore`](.gitignore).

### Code style (C#)

- Formatting: [`.editorconfig`](.editorconfig) (K&R braces, file-scoped namespaces, 4-space indent). Run **`make format`** before PRs; CI runs **`format-check`**.
- Match patterns in `src/` and `tools/` (C# 12, nullable). Fix analyzer warnings; no blanket `#pragma` disables.

### ModPanel live preview

1. Run `make sync-launch` once to install the Debug bundle and start STS2. Open ModPanel and keep it open.
2. Run `make watch-modpanel` in a separate terminal. Edit [style.json](samples/ModPanelPreview/style.json) to change the selected sidebar row's accent and background. Use `#RRGGBB` or `#RRGGBBAA` colors. Omit a key to use the default color.
3. Edit [SidebarBehavior.cs](samples/ModPanelPreview/SidebarBehavior.cs) to change the next row selected by the controller. The sample wraps around the list. Change the method to `return Math.Clamp(current + delta, 0, count - 1);` and press up or down at either end to try the new behavior.

`make reload-modpanel` publishes once. The Debug module reads the preview from `~/.kitlib-dev/modpanel-preview` while the panel is open. Failed builds and invalid style edits retain the active preview. Stop the watcher and run `make clear-modpanel-preview` to restore defaults in the open panel. Edits to the host module and layout builders still require rebuilding the bundle and restarting STS2.

### Python (`scripts/`)

- Utility scripts should keep working with system **`python` / `python3`** on `PATH`; prefer the standard library.
- Editor formatting: **Black** (see [`.vscode/settings.json`](.vscode/settings.json)). Optional lint: **`flake8 scripts`** when flake8 is installed ([`setup.cfg`](setup.cfg)).
- Repo dev tooling (pre-commit) is managed in [`pyproject.toml`](pyproject.toml) with **`uv sync`**.

### Localization

- New user-visible strings: add keys to [`src/KitLib/Core/Localization/eng.json`](src/KitLib/Core/Localization/eng.json) and [`src/KitLib/Core/Localization/zhs.json`](src/KitLib/Core/Localization/zhs.json).
