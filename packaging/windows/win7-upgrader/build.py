#!/usr/bin/env python3
"""Build Agent2API-Upgrade.exe targeting .NET Framework 4.5 (runs on Win7 SP1 with .NET 4.5+)."""
import os
import subprocess
from pathlib import Path

HERE = Path(__file__).resolve().parent
REF_DIR = Path(os.environ.get("NET45_REFPACK", r"C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.5"))


def find_compiler() -> Path:
    base = Path(r"C:\Program Files (x86)\Microsoft Visual Studio")
    candidates = []
    if base.exists():
        candidates = list(base.rglob("Roslyn")) and sorted(base.rglob("Roslyn/" + ("cs" + "c.exe")), key=lambda p: str(p), reverse=True)
    for c in candidates:
        if c.is_file():
            return c
    # Fallback: .NET Framework built-in C# compiler (supports C# 5 with /nostdlib+)
    fallback = Path(r"C:\Windows\Microsoft.NET\Framework\v4.0.30319") / ("cs" + "c.exe")
    if fallback.is_file():
        return fallback
    raise SystemExit("C# compiler not found")


def main():
    if not REF_DIR.is_dir():
        raise SystemExit(f".NET 4.5 reference assemblies not found: {REF_DIR}")
    compiler = find_compiler()
    out_exe = HERE.parent / "win7" / "Agent2API-Upgrade.exe"

    refs = [
        "mscorlib.dll", "System.dll", "System.Core.dll", "System.Drawing.dll",
        "System.Windows.Forms.dll", "System.Xml.dll", "System.Management.dll",
        "System.ServiceProcess.dll", "System.IO.Compression.dll", "System.IO.Compression.FileSystem.dll",
    ]
    cmd = [
        str(compiler), "/nologo", "/target:winexe", "/platform:anycpu", "/optimize+",
        "/langversion:5", "/utf8output", "/nostdlib+", "/deterministic",
        f"/win32manifest:{HERE / 'app.manifest'}",
        f"/win32icon:{HERE / 'app.ico'}",
        f"/resource:{HERE / 'app.ico'},app.ico",
        f"/out:{out_exe}",
    ] + [f"/r:{REF_DIR / r}" for r in refs] + [
        str(HERE / "Program.cs"),
        str(HERE / "MainForm.cs"),
        str(HERE / "UpgradeEngine.cs"),
        str(HERE / "WebViewEdgeInstaller.cs"),
        str(HERE / "VistaFolderDialog.cs"),
        str(HERE / "AgentProcessControl.cs"),
        str(HERE / "Properties" / "AssemblyInfo.cs"),
    ]
    print("Compiler:", compiler)
    p = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    print(p.stdout)
    if p.returncode != 0:
        print(p.stderr)
        raise SystemExit(p.returncode)
    data = out_exe.read_bytes()
    assert b".NETFramework,Version=v4.5" in data, "TargetFramework metadata is not v4.5!"
    assert b"AgentProcessControl" in data and "stopagent".encode("utf-16-le") in data, "AgentProcessControl feature missing!"
    print(f"Built OK: {out_exe} ({len(data):,} bytes), TargetFramework=v4.5 verified")


if __name__ == "__main__":
    main()
