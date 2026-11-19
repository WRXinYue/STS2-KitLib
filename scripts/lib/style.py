"""Tiny ANSI styling helper shared by the release scripts.

Colors stay off unless the output is a terminal: `NO_COLOR` / `TERM=dumb` and piped
output keep every line plain, so logs, CI output and `| grep` are unaffected. Call
`configure()` once at startup (the release CLI wires its `--color` flag to it); the
helpers below then degrade to the unstyled text on their own.
"""

from __future__ import annotations

import os
import sys

_RESET = "\x1b[0m"
_CODES = {
    "red": "31",
    "green": "32",
    "yellow": "33",
    "blue": "34",
    "magenta": "35",
    "cyan": "36",
    "dim": "2",
    "bold": "1",
}
_enabled = False


def configure(mode: str = "auto") -> bool:
    """Resolve the color mode (`auto` / `always` / `never`) and remember the result."""
    global _enabled
    _enabled = _resolve(mode)
    if _enabled and os.name == "nt":
        _enable_windows_ansi()
    return _enabled


def enabled() -> bool:
    return _enabled


def _resolve(mode: str) -> bool:
    if mode == "never":
        return False
    if mode == "always":  # explicit user request wins over NO_COLOR, like git --color=always
        return True
    if os.environ.get("NO_COLOR", "").strip():
        return False
    if os.environ.get("FORCE_COLOR", "").strip():
        return True
    if not _stream_is_tty(sys.stdout):
        return False
    return os.environ.get("TERM", "").strip().lower() not in ("", "dumb")


def _stream_is_tty(stream) -> bool:
    try:
        return bool(stream.isatty())
    except (AttributeError, ValueError):
        return False


def _enable_windows_ansi() -> None:
    try:
        import ctypes

        kernel32 = ctypes.windll.kernel32
        handle = kernel32.GetStdHandle(-11)  # STD_OUTPUT_HANDLE
        mode = ctypes.c_uint32()
        if kernel32.GetConsoleMode(handle, ctypes.byref(mode)):
            kernel32.SetConsoleMode(handle, mode.value | 0x0004)  # ENABLE_VIRTUAL_TERMINAL_PROCESSING
    except (AttributeError, OSError):
        pass


def paint(text: str, *styles: str) -> str:
    if not _enabled or not styles:
        return text
    codes = ";".join(_CODES[style] for style in styles if style in _CODES)
    if not codes:
        return text
    return f"\x1b[{codes}m{text}{_RESET}"


def ok(text: str) -> str:
    return paint(text, "green")


def warn(text: str) -> str:
    return paint(text, "yellow")


def fail(text: str) -> str:
    return paint(text, "red", "bold")


def heading(text: str) -> str:
    return paint(text, "cyan", "bold")


def command(text: str) -> str:
    return paint(text, "cyan")


def hint(text: str) -> str:
    return paint(text, "dim")
