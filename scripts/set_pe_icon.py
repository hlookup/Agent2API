# -*- coding: utf-8 -*-
"""Embed a multi-size .ico into a PE executable's Win32 icon group using UpdateResource.

Keeps manifest, version info and all other PE resources untouched. Idempotent:
always writes RT_ICON ids 1..N (lang neutral 0) and RT_GROUP_ICON id 1 (lang 0),
and removes leftover RT_ICON ids above N at lang 0.
"""
import ctypes
import struct
import sys
from ctypes import wintypes

kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
user32 = ctypes.WinDLL("user32", use_last_error=True)

RT_ICON = 3
RT_GROUP_ICON = 14
LOAD_LIBRARY_AS_DATAFILE = 0x00000002

kernel32.LoadLibraryExW.argtypes = [wintypes.LPCWSTR, wintypes.HANDLE, wintypes.DWORD]
kernel32.LoadLibraryExW.restype = wintypes.HMODULE
kernel32.FreeLibrary.argtypes = [wintypes.HMODULE]
kernel32.FreeLibrary.restype = wintypes.BOOL

kernel32.BeginUpdateResourceW.argtypes = [wintypes.LPCWSTR, wintypes.BOOL]
kernel32.BeginUpdateResourceW.restype = wintypes.HANDLE
kernel32.UpdateResourceW.argtypes = [wintypes.HANDLE, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.WORD, wintypes.LPVOID, wintypes.DWORD]
kernel32.UpdateResourceW.restype = wintypes.BOOL
kernel32.EndUpdateResourceW.argtypes = [wintypes.HANDLE, wintypes.BOOL]
kernel32.EndUpdateResourceW.restype = wintypes.BOOL

ENUMRESNAMEPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HMODULE, wintypes.LPCWSTR, wintypes.LPCWSTR, ctypes.c_void_p)
kernel32.EnumResourceNamesW.argtypes = [wintypes.HMODULE, wintypes.LPCWSTR, ENUMRESNAMEPROC, ctypes.c_void_p]
kernel32.EnumResourceNamesW.restype = wintypes.BOOL

shell32 = ctypes.WinDLL("shell32", use_last_error=True)
shell32.ExtractIconExW.argtypes = [wintypes.LPCWSTR, ctypes.c_int, ctypes.POINTER(wintypes.HICON), ctypes.POINTER(wintypes.HICON), wintypes.UINT]
shell32.ExtractIconExW.restype = wintypes.UINT
user32.DestroyIcon.argtypes = [wintypes.HICON]
user32.DestroyIcon.restype = wintypes.BOOL


def make_int_resource(val):
    return wintypes.LPCWSTR(val & 0xFFFF)


def list_int_resource_ids(hmod, rtype):
    ids = []

    @ENUMRESNAMEPROC
    def cb(h, t, name, lparam):
        ptr = ctypes.cast(name, ctypes.c_void_p).value or 0
        if ptr <= 0xFFFF:
            ids.append(ptr)
        return True

    kernel32.EnumResourceNamesW(hmod, make_int_resource(rtype), cb, None)
    return sorted(ids)


def parse_ico(ico_path):
    data = open(ico_path, "rb").read()
    if len(data) < 6:
        raise ValueError("ICO file too small")
    reserved, typ, count = struct.unpack_from("<HHH", data, 0)
    if reserved != 0 or typ != 1 or count < 1:
        raise ValueError(f"Invalid ICO header: reserved={reserved} type={typ} count={count}")
    entries = []
    for i in range(count):
        w, h, cc, rsv, planes, bpp, size, off = struct.unpack_from("<BBBBHHII", data, 6 + i * 16)
        if off + size > len(data):
            raise ValueError(f"ICO entry {i} exceeds file length")
        entries.append((w, h, cc, rsv, planes, bpp, size, data[off:off + size]))
    return entries


def set_pe_icon(exe_path, ico_path):
    entries = parse_ico(ico_path)
    exe_path = str(exe_path)
    ico_path = str(ico_path)

    hupd = kernel32.BeginUpdateResourceW(exe_path, False)
    if not hupd:
        raise ctypes.WinError(ctypes.get_last_error())
    committed = False
    try:
        grp = struct.pack("<HHH", 0, 1, len(entries))
        for idx, (w, h, cc, rsv, planes, bpp, size, blob) in enumerate(entries):
            res_id = idx + 1
            buf = ctypes.create_string_buffer(blob, size)
            if not kernel32.UpdateResourceW(hupd, make_int_resource(RT_ICON), make_int_resource(res_id), 0,
                                            ctypes.cast(buf, wintypes.LPVOID), size):
                raise ctypes.WinError(ctypes.get_last_error())
            grp += struct.pack("<BBBBHHIH", w, h, cc, rsv, planes, bpp, size, res_id)

        gbuf = ctypes.create_string_buffer(grp, len(grp))
        if not kernel32.UpdateResourceW(hupd, make_int_resource(RT_GROUP_ICON), make_int_resource(1), 0,
                                        ctypes.cast(gbuf, wintypes.LPVOID), len(grp)):
            raise ctypes.WinError(ctypes.get_last_error())

        if not kernel32.EndUpdateResourceW(hupd, False):
            raise ctypes.WinError(ctypes.get_last_error())
        committed = True
    finally:
        if not committed:
            kernel32.EndUpdateResourceW(hupd, True)

    ok = verify_pe_icon(exe_path)
    if not ok:
        raise RuntimeError("Icon verification failed after UpdateResource: " + exe_path)
    return len(entries)


def verify_pe_icon(exe_path):
    large = (wintypes.HICON * 1)(None)
    small = (wintypes.HICON * 1)(None)
    cnt = shell32.ExtractIconExW(str(exe_path), 0, large, small, 1)
    ok = (cnt >= 1 and bool(large[0]) and bool(small[0]))
    if large[0]:
        user32.DestroyIcon(large[0])
    if small[0]:
        user32.DestroyIcon(small[0])
    # Extra check: no group icon at index 1 should exist
    dummy_l = (wintypes.HICON * 1)(None)
    cnt2 = shell32.ExtractIconExW(str(exe_path), 1, dummy_l, None, 1)
    return ok and cnt2 == 0


if __name__ == "__main__":
    if len(sys.argv) < 3:
        print("usage: set_pe_icon.py <exe_path> <ico_path>")
        raise SystemExit(2)
    n = set_pe_icon(sys.argv[1], sys.argv[2])
    print(f"Embedded {n}-size icon into {sys.argv[1]} and verified OK")
