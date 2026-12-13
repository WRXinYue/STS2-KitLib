# KitLib

**English** | [中文](./README.zh-CN.md)

Foundation library and host for Slay the Spire 2 mods.

KitLib is for both mod authors and players. Authors can start a test run, edit cards, numbers, and enemy state from the left-hand rail, watch logs and combat info, and debug multiplayer with pseudo co-op or dual-instance LAN. Hooks and automation let you verify a mod without constantly restarting the game. Players get a clearer mod panel, progress protection, feedback ZIP export, and optional helpers.

The layout is modular: KitLib Core loads first; satellite modules can be toggled. If an optional module fails to load, it should not take down the core or block other mods that depend on KitLib.

[Docs](https://sts2-devmod.wrxinyue.org/) · [Releases](https://github.com/WRXinYue/STS2-KitLib/releases) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3747619669) / Nexus

> **Note:** From KitLib **0.44.0**, Mod Panel and Dev Tools are bundled back into KitLib. Subscribe to KitLib only; it now includes them.

## Products

One package; the satellite modules load automatically:

- **[KitLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747619669)** — host. Loads first, then exposes APIs other mods call from their initializer. Also runs settings, progress protection, theme, and hotkeys.
  - **Mod Panel** — main-menu mod list and per-mod settings, including STS2-RitsuLib pages when RitsuLib is present.
  - **HUD** — window frame, main-menu rail, notification island, first-run hint, and the in-run rail.
  - **Dev Tools** — title-screen Dev Mode, replay, cheats, and multiplayer debug.

## Mod Panel

Main-menu mod list and per-mod settings. Complements the official mod manager; it does not replace it.

- Enable / disable mods (restart to apply; read-only during a run); load status, version, Workshop vs local, install size
- Swipe a row to enable or disable it; rows mark mods that need a restart, duplicate local overrides, and Workshop updates
- Settings pages from KitLib and from any mod that registers them, plus STS2-RitsuLib pages when RitsuLib is loaded
- Open from the main-menu corner, Settings → General → KitLib, or a configurable hotkey. Controller: LB / RB switch pages
- Disable Mod Panel in the game's mod list to turn the Mods UI off completely; CJK uses the game's locale fonts (Wine / Linux included)

## Dev Tools

With the developer panel and hotkeys enabled, press `/` or `Ctrl/⌘ + K`. Search in English or Chinese, navigate with the arrows, complete with Tab, select with Enter and cancel with Esc. Type `/help` for examples.

- `F3` toggles text diagnostics. Use `Shift + F3` to switch pages, or `/debug detail` on keyboards with reserved function keys. The default toggle on macOS is `Ctrl + Shift + P`. Custom bindings stay in place.
- `/ui minimal` starts scenes with the frame, notification island, rail and combat rings hidden. Use `/ui restore` to restore them or `Ctrl+B` for a temporary toggle.
- `/replay` opens the file picker on the main menu. During playback use `/replay pause`, `/replay speed` or `/replay step`.
- `/cards` and `/intent` open the editors. Try `/add card BASH --draw --count 2 --upgrade`. Review before confirming. Use an ID or localized title. Adds default to temporary hand cards. `--deck` or `--permanent` affects the run deck. A failed batch keeps cards already added.
- The full MCP endpoint exposes `dev_command` for `/help`, `/cards`, `/intent` and `/add card`. Adds default to preview. To execute, supply the exact ID and `confirm: true`. Existing `dev_add_card` arguments and defaults are unchanged.

- **Title screen (Dev Mode)** — new test / seed / AutoSlay, load a save or a feedback ZIP (without overwriting the live slot), pseudo co-op host, unlock all progress, logs
- **Replay** — official `.mcr` and recorded full runs (`.replay`: room timeline, speed / step, keeps the newest 5)
- **In-run rail** — card, relic, enemy, power, potion, event and room browsers, plus commands, cheats, presets, enemy intents, hooks, save/load, logs, settings
- **Other** — combat stats and rings, skip animations, game speed, Harmony analysis, RitsuLib snapshot, performance overlay, MCP bridge for external agents, feedback ZIP, dual-instance LAN helpers

## Host

- Loader (`KitLib.dll` + `KitLib.Core.dll`); picks the `lib/<api>` variant for the running game
- Progress protection (keeps test edits out of live progress)
- Theme, hotkeys, KitLib settings (Mods → KitLib)
- Main-menu corner buttons (shared icon stack)
- Optional modules load independently; a load failure does not take down the host or other KitLib-dependent mods

## APIs (`KitLib.Abstractions`)

Other mods call these from their initializer; they do not require the dev rail:

- Main-menu corner buttons
- Run mutations: cards, relics, potions, powers
- Cheat / run-stat toggles (gold, HP, energy, …)
- Logging

At compile time, import `eng/KitLib.ContentMod.props` (`KitLib.Abstractions.dll`). At runtime, depend on KitLib core and whichever satellite modules you actually use. Details: [docs site](https://sts2-devmod.wrxinyue.org/).

## Install

- **[KitLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747619669)** (required — includes Mod Panel and Dev Tools) from Steam Workshop or the release zip on [GitHub Releases](https://github.com/WRXinYue/STS2-KitLib/releases) / Nexus.
- **MCP**: the in-game MCP server (Dev Tools module) speaks Streamable HTTP at `http://127.0.0.1:9877/mcp` and needs no extra binary. The `KitLib.Mcp` stdio proxy is source-only now — build it locally with `make build-tools` if a client only supports stdio.

## Maintainers

See the [release runbook](./RELEASE.md) for the dual-profile build, offline preview and recovery. Start with `python3 scripts/release_cli.py status` or run `make test-release` for a simulated three-channel release.

## Acknowledgments

- [STS2-KaylaMod](https://github.com/mugongzi520/STS2-KaylaMod)
- [RunReplays](https://github.com/boardengineer/RunReplays)

[MIT](./LICENSE)
