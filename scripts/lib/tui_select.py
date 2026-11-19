"""Minimal, dependency-free multi-select prompt for the release CLI.

Navigating with the arrow keys and toggling with space (the ``●`` / ``○`` markers ``gh``,
``npm`` and friends show) only needs three things: a key-at-a-time terminal mode, ANSI
cursor control, and a redraw loop. POSIX uses ``termios``/``tty``, Windows uses ``msvcrt``
plus the virtual-terminal console flag.

``select_many`` returns the selected keys in option order when the user confirms, an empty
list when they cancel, and ``None`` when the terminal cannot host the prompt (not a TTY,
``TERM=dumb``, unsupported platform, or a setup error) so the caller can fall back to a
plain typed prompt.
"""

from __future__ import annotations

import os
import select
import sys
from collections.abc import Sequence

from lib import style

ARROW_UP = "up"
ARROW_DOWN = "down"

_ENTER_KEYS = frozenset({"\r", "\n"})
_CANCEL_KEYS = frozenset({"\x1b", "q", "Q", "\x03"})
_HIDE_CURSOR = "\x1b[?25l"
_SHOW_CURSOR = "\x1b[?25h"
_CLEAR_LINE = "\x1b[2K"
_POINTER = "❯"
_CHECKED = "●"
_UNCHECKED = "○"
_FOOTER = "  ↑/↓ move · space toggle · a all · enter confirm · q cancel"


class _Unavailable(RuntimeError):
    """The terminal cannot host the interactive prompt."""


def select_many(
    title: str,
    options: Sequence[tuple[str, str]],
    *,
    preselected: Sequence[str] = (),
) -> list[str] | None:
    """Let the user pick any number of ``(key, label)`` options.

    Returns the chosen keys in ``options`` order; ``[]`` when cancelled; ``None`` when the
    interactive prompt is unavailable.
    """
    entries = list(options)
    if not entries:
        return []
    if not _is_interactive():
        return None

    hidden = False
    restore = None
    try:
        restore = _enter_key_mode()
        sys.stdout.write(_HIDE_CURSOR)
        sys.stdout.flush()
        hidden = True
        return _loop(title, entries, set(preselected))
    except _Unavailable:
        return None
    except KeyboardInterrupt:
        return []
    except OSError:
        return None
    finally:
        if hidden:
            sys.stdout.write(_SHOW_CURSOR + "\n")
            sys.stdout.flush()
        if restore is not None:
            try:
                restore()
            except OSError:
                pass


def _is_interactive() -> bool:
    try:
        if not (sys.stdin.isatty() and sys.stdout.isatty()):
            return False
    except (AttributeError, ValueError):
        return False
    return os.environ.get("TERM", "").strip().lower() != "dumb"


def _enter_key_mode():
    """Switch the terminal to key-at-a-time mode and return the restore callable."""
    if os.name == "nt":
        return _enter_windows()
    return _enter_posix()


def _enter_posix():
    try:
        import termios
        import tty
    except ImportError as ex:  # pragma: no cover - non-POSIX without Windows
        raise _Unavailable(str(ex)) from ex

    try:
        fd = sys.stdin.fileno()
        attrs = termios.tcgetattr(fd)
    except (OSError, ValueError, termios.error) as ex:
        raise _Unavailable(str(ex)) from ex

    try:
        tty.setcbreak(fd)
    except termios.error as ex:
        raise _Unavailable(str(ex)) from ex

    def restore() -> None:
        termios.tcsetattr(fd, termios.TCSADRAIN, attrs)

    return restore


def _enter_windows():
    try:
        import ctypes
        import msvcrt  # noqa: F401  (imported here to fail fast off-Windows)
    except ImportError as ex:  # pragma: no cover - platform specific
        raise _Unavailable(str(ex)) from ex

    kernel32 = ctypes.windll.kernel32
    handle = kernel32.GetStdHandle(-11)  # STD_OUTPUT_HANDLE
    mode = ctypes.c_uint32()
    if not kernel32.GetConsoleMode(handle, ctypes.byref(mode)):
        raise _Unavailable("GetConsoleMode failed")
    if not kernel32.SetConsoleMode(handle, mode.value | 0x0004):  # ENABLE_VIRTUAL_TERMINAL_PROCESSING
        raise _Unavailable("SetConsoleMode failed")

    def restore() -> None:
        kernel32.SetConsoleMode(handle, mode.value)

    return restore


def _loop(title: str, entries: list[tuple[str, str]], chosen: set[str]) -> list[str]:
    keys = [key for key, _ in entries]
    cursor = 0
    drawn = False

    while True:
        _draw(_frame(title, entries, cursor, chosen), redraw=drawn)
        drawn = True

        key = _read_key()
        if key == ARROW_UP:
            cursor = (cursor - 1) % len(entries)
        elif key == ARROW_DOWN:
            cursor = (cursor + 1) % len(entries)
        elif key == " ":
            name = keys[cursor]
            if name in chosen:
                chosen.discard(name)
            else:
                chosen.add(name)
        elif key in ("a", "A"):
            chosen = set() if chosen else set(keys)
        elif key in _ENTER_KEYS:
            _draw(_frame(title, entries, cursor, chosen), redraw=True)
            return [key for key in keys if key in chosen]
        elif key in _CANCEL_KEYS or key == "eof":
            _draw(_frame(title, entries, cursor, set()), redraw=True)
            return []


def _frame(
    title: str,
    entries: list[tuple[str, str]],
    cursor: int,
    chosen: set[str],
) -> list[str]:
    lines = [f"  {style.heading(title)}"]
    for index, (key, label) in enumerate(entries):
        pointer = style.heading(_POINTER) if index == cursor else " "
        mark = style.ok(_CHECKED) if key in chosen else style.hint(_UNCHECKED)
        lines.append(f"  {pointer} {mark} {label}")
    lines.append(style.hint(_FOOTER))
    return lines


def _draw(lines: list[str], *, redraw: bool) -> None:
    out: list[str] = []
    if redraw:
        out.append(f"\x1b[{len(lines)}A")
    for line in lines:
        out.append(_CLEAR_LINE + line + "\n")
    sys.stdout.write("".join(out))
    sys.stdout.flush()


def _read_key() -> str:
    if os.name == "nt":
        return _read_key_windows()
    return _read_key_posix()


def _read_key_posix() -> str:
    fd = sys.stdin.fileno()
    try:
        data = os.read(fd, 1)
    except OSError:
        return "eof"
    if not data:
        return "eof"

    char = data.decode("utf-8", "ignore")
    if char != "\x1b":
        return char

    sequence = ""
    while len(sequence) < 2:
        ready, _, _ = select.select([fd], [], [], 0.02)
        if not ready:
            break
        sequence += os.read(fd, 1).decode("utf-8", "ignore")
        if sequence[-1:] in {"A", "B", "C", "D"}:
            break

    return {
        "\x1b[A": ARROW_UP,
        "\x1bOA": ARROW_UP,
        "\x1b[B": ARROW_DOWN,
        "\x1bOB": ARROW_DOWN,
    }.get(char + sequence, "ignore")


def _read_key_windows() -> str:  # pragma: no cover - platform specific
    import msvcrt

    char = msvcrt.getwch()
    if char in ("\x00", "\xe0"):
        code = msvcrt.getwch()
        if code == "H":
            return ARROW_UP
        if code == "P":
            return ARROW_DOWN
        return "ignore"
    return char
