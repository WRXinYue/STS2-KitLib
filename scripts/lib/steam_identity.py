"""Read the active public Steam ID via the uploader's bundled Steamworks library.

Run in a short-lived helper process in the official install directory. No UGC calls.
"""

import ctypes
import sys
from pathlib import Path


def current_user():
    name = {"darwin": "libsteam_api.dylib", "linux": "libsteam_api.so", "win32": "steam_api64.dll"}[sys.platform]
    api = ctypes.CDLL(str(Path.cwd() / name))
    init = api.SteamAPI_InitFlat
    init.argtypes = [ctypes.c_char_p]
    init.restype = ctypes.c_int
    if init(ctypes.create_string_buffer(1024)) != 0:
        return 0
    try:
        getter = api.SteamAPI_SteamUser_v023
        getter.restype = ctypes.c_void_p
        user = getter()
        online = api.SteamAPI_ISteamUser_BLoggedOn
        online.argtypes = [ctypes.c_void_p]
        online.restype = ctypes.c_bool
        if not user or not online(user):
            return 0
        identity = api.SteamAPI_ISteamUser_GetSteamID
        identity.argtypes = [ctypes.c_void_p]
        identity.restype = ctypes.c_uint64
        return identity(user)
    finally:
        api.SteamAPI_Shutdown()


if __name__ == "__main__":
    print("steam-user", current_user())
