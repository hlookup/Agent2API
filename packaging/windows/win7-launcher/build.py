# -*- coding: utf-8 -*-
"""Build native x86/x64 Agent2API.exe (WebView2 desktop launcher, no .NET required)."""
import os
from pathlib import Path
import shutil
import subprocess

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
WORKSPACE = REPO.parent
SDK_INC = Path(r"C:\Users\Administrator\.nuget\packages\microsoft.web.webview2\1.0.2903.40\build\native\include")
SRC = HERE / "Agent2API-Desktop.cpp"
LOADER_ROOT = REPO / "packaging" / "windows" / "webview2_loader"
OUT_ROOT = HERE / "dist"

TARGETS = {
    "x86": WORKSPACE / "tools" / "mingw_i686" / "mingw32" / "bin" / "g++.exe",
    "x64": WORKSPACE / "tools" / "mingw_x86_64" / "mingw64" / "bin" / "g++.exe",
}

for arch, gxx in TARGETS.items():
    assert gxx.is_file(), f"missing compiler: {gxx}"
    windres = gxx.parent / "windres.exe"
    assert windres.is_file(), f"missing windres: {windres}"
    out_dir = OUT_ROOT / arch
    out_dir.mkdir(parents=True, exist_ok=True)
    obj_dir = HERE / "build"
    obj_dir.mkdir(parents=True, exist_ok=True)
    res_obj = obj_dir / f"app-{arch}.o"
    subprocess.run(
        [str(windres), "--input-format=rc", "--output-format=coff", "-I", str(HERE), str(HERE / "app.rc"), "-o", str(res_obj)],
        cwd=str(HERE),
        check=True,
    )
    out_exe = out_dir / "Agent2API.exe"
    cmd = [
        str(gxx),
        "-std=c++17",
        "-O2",
        "-s",
        "-static",
        "-finput-charset=UTF-8",
        f"-I{SDK_INC}",
        str(SRC),
        str(res_obj),
        "-o",
        str(out_exe),
        "-mwindows",
        "-lole32",
        "-loleaut32",
        "-lshell32",
        "-lshlwapi",
        "-luser32",
        "-lgdi32",
        "-luuid",
        "-lws2_32",
    ]
    print("compiling", arch, "...")
    subprocess.run(cmd, check=True)
    shutil.copy2(LOADER_ROOT / arch / "WebView2Loader.dll", out_dir / "WebView2Loader.dll")
    print("OK:", out_exe, out_exe.stat().st_size, "bytes")
