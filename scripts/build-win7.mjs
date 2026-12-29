#!/usr/bin/env node
// Build Agent2API headless server packages for Windows 7 SP1 x86 / x64.
//
// Why this toolchain:
//   * Rust 1.78+ dropped Win7 for *-pc-windows-*; rebuild std for the Tier-3
//     win7 targets (-Z build-std) with a nightly GNU-host toolchain.
//   * MinGW-w64 msvcrt + static linking produces standalone binaries that do
//     not require UCRT or VC runtime redistributables on Win7 SP1.
//   * i686 has no native Wasmtime JIT backend; compilation.rs forces pulley32
//     and Cargo.toml selects the matching features via --features win7-compat.
//   * rquickjs-sys 0.14 has no pregenerated bindings for *-win7-* targets;
//     win7-compat enables bindgen (requires libclang.dll).
//   * Rust std imports RoOriginateErrorW from api-ms-win-core-winrt-error-
//     l1-1-0.dll (Win8+). A tiny shim DLL built from
//     packaging/windows/win7_shims/winrt_error_shim.c is bundled beside the exe.
//
// Usage:
//   node scripts/build-win7.mjs --mingw-root <dir> [--arch x86|x64|both] [--out <dir>]
//
// Prerequisites:
//   rustup toolchain install nightly-x86_64-pc-windows-gnu --profile minimal --component rust-src
//   <mingw-root>/mingw_i686/mingw32/bin/gcc.exe
//   <mingw-root>/mingw_x86_64/mingw64/bin/gcc.exe
//   python -m pip install libclang

import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO = path.resolve(__dirname, '..');
const TAURI = path.join(REPO, 'desktop-tauri', 'src-tauri');

function arg(name, fallback) {
  const eq = process.argv.find((a) => a.startsWith(`--${name}=`));
  if (eq) return eq.slice(name.length + 3);
  const idx = process.argv.indexOf(`--${name}`);
  if (idx !== -1 && process.argv[idx + 1] && !process.argv[idx + 1].startsWith('--')) {
    return process.argv[idx + 1];
  }
  return fallback;
}

const arch = arg('arch', 'both');
const mingwRoot = path.resolve(arg('mingw-root', path.join(REPO, '..', 'tools')));
const outRoot = path.resolve(arg('out', path.join(REPO, 'dist')));
const toolchain = process.env.AGENT2API_WIN7_TOOLCHAIN || 'nightly-x86_64-pc-windows-gnu';

const TARGETS = {
  x86: {
    triple: 'i686-win7-windows-gnu',
    bin: path.join(mingwRoot, 'mingw_i686', 'mingw32', 'bin'),
    packageName: 'agent2api-server-win7-x86',
    shimDir: path.join(REPO, 'packaging', 'windows', 'win7_shims', 'x86'),
  },
  x64: {
    triple: 'x86_64-win7-windows-gnu',
    bin: path.join(mingwRoot, 'mingw_x86_64', 'mingw64', 'bin'),
    packageName: 'agent2api-server-win7-x64',
    shimDir: path.join(REPO, 'packaging', 'windows', 'win7_shims', 'x64'),
  },
};

if (!['x86', 'x64', 'both'].includes(arch)) {
  console.error(`invalid --arch: ${arch}`);
  process.exit(2);
}
const selected = arch === 'both' ? ['x86', 'x64'] : [arch];
const hostBin = TARGETS.x64.bin;

for (const key of selected) {
  if (!fs.existsSync(path.join(TARGETS[key].bin, 'gcc.exe'))) {
    console.error(`missing MinGW gcc for ${key}: ${TARGETS[key].bin}`);
    process.exit(1);
  }
}

function detectLibclang() {
  if (process.env.LIBCLANG_PATH) return process.env.LIBCLANG_PATH;
  const r = spawnSync('python', ['-c', 'import clang.native,os;print(os.path.dirname(clang.native.__file__))'], { encoding: 'utf8' });
  return r.status === 0 ? r.stdout.trim() : '';
}

function detectGccInclude(binDir) {
  const base = path.join(path.resolve(binDir, '..'), 'lib', 'gcc');
  if (!fs.existsSync(base)) return '';
  for (const d1 of fs.readdirSync(base)) {
    const p1 = path.join(base, d1);
    if (!fs.statSync(p1).isDirectory()) continue;
    for (const d2 of fs.readdirSync(p1)) {
      const inc = path.join(p1, d2, 'include');
      if (fs.existsSync(path.join(inc, 'stdbool.h'))) return inc.replace(/\\/g, '/');
    }
  }
  return '';
}

function buildShim(key) {
  const { bin, shimDir } = TARGETS[key];
  const dll = path.join(shimDir, 'api-ms-win-core-winrt-error-l1-1-0.dll');
  const c = path.join(REPO, 'packaging', 'windows', 'win7_shims', 'winrt_error_shim.c');
  if (!fs.existsSync(dll)) {
    fs.mkdirSync(shimDir, { recursive: true });
    const args = ['-shared', '-O2', '-s', '-o', dll, c];
    if (key === 'x86') args.push('-Wl,--kill-at');
    const r = spawnSync(path.join(bin, 'gcc.exe'), args, { stdio: 'inherit' });
    if (r.status !== 0) throw new Error(`failed to build shim for ${key}`);
  }
  return dll;
}

const libclang = detectLibclang();
if (!libclang || !fs.existsSync(path.join(libclang, 'libclang.dll'))) {
  console.error('libclang.dll not found; run `python -m pip install libclang` or set LIBCLANG_PATH');
  process.exit(1);
}

let failed = false;
for (const key of selected) {
  const { triple, bin, packageName } = TARGETS[key];
  const env = {
    ...process.env,
    // Host x64 bin first: rustc resolves bare `dlltool.exe` from PATH for host
    // build scripts; the x64 dlltool supports both i386 and i386:x86-64 BFD.
    PATH: `${hostBin}${path.delimiter}${bin}${path.delimiter}${path.join(process.env.USERPROFILE || process.env.HOME || '', '.cargo', 'bin')}${path.delimiter}${process.env.PATH || ''}`,
    CC: path.join(hostBin, 'gcc.exe'),
    AR: path.join(hostBin, 'ar.exe'),
    CARGO_TARGET_DIR: path.join(REPO, 'target', 'win7'),
    CARGO_TARGET_I686_WIN7_WINDOWS_GNU_LINKER: path.join(TARGETS.x86.bin, 'gcc.exe'),
    CARGO_TARGET_X86_64_WIN7_WINDOWS_GNU_LINKER: path.join(TARGETS.x64.bin, 'gcc.exe'),
    TARGET_CC: path.join(bin, 'gcc.exe'),
    TARGET_AR: path.join(bin, 'ar.exe'),
    RUSTFLAGS: `-C dlltool=${path.join(hostBin, 'dlltool.exe')}`,
    CARGO_TARGET_I686_WIN7_WINDOWS_GNU_RUSTFLAGS: `-C target-feature=+crt-static -C link-arg=-static -C dlltool=${path.join(hostBin, 'dlltool.exe')}`,
    CARGO_TARGET_X86_64_WIN7_WINDOWS_GNU_RUSTFLAGS: `-C target-feature=+crt-static -C link-arg=-static -C dlltool=${path.join(hostBin, 'dlltool.exe')}`,
    LIBCLANG_PATH: libclang,
    BINDGEN_EXTRA_CLANG_ARGS: `-I${detectGccInclude(bin)}`,
  };
  console.log(`  LIBCLANG_PATH=${libclang}`);
  console.log(`  BINDGEN_EXTRA_CLANG_ARGS=${env.BINDGEN_EXTRA_CLANG_ARGS}`);

  console.log(`\n=== Building ${triple} -> ${packageName} ===`);
  const result = spawnSync('cargo', [
    `+${toolchain}`, 'build',
    '-Z', 'build-std=std,panic_abort',
    '--features', 'win7-compat',
    '--target', triple,
    '--release',
    '-p', 'agent2api-server',
  ], { cwd: TAURI, env, stdio: 'inherit', shell: process.platform === 'win32' });
  if (result.status !== 0) {
    console.error(`build failed for ${triple}`);
    failed = true;
    continue;
  }

  const shim = buildShim(key);
  const packageDir = path.join(outRoot, packageName);
  // Rename existing package dir aside instead of bulk-deleting (sandbox-friendly).
  if (fs.existsSync(packageDir)) {
    fs.renameSync(packageDir, `${packageDir}.old-${Date.now()}`);
  }
  fs.mkdirSync(packageDir, { recursive: true });
  const exe = path.join(REPO, 'target', 'win7', triple, 'release', 'agent2api-server.exe');
  fs.copyFileSync(exe, path.join(packageDir, 'agent2api-server.exe'));
  // Embed official app icon into agent2api-server.exe (target binary + package copy stay byte-identical).
  const iconScript = path.join(REPO, 'scripts', 'set_pe_icon.py');
  const iconIco = path.join(REPO, 'packaging', 'windows', 'win7-upgrader', 'app.ico');
  if (fs.existsSync(iconScript) && fs.existsSync(iconIco)) {
    const iconRes = spawnSync('python', [iconScript, exe, iconIco], { encoding: 'utf8' });
    if (iconRes.status === 0) {
      fs.copyFileSync(exe, path.join(packageDir, 'agent2api-server.exe'));
    } else {
      console.warn('warning: icon embedding skipped:', iconRes.stderr || iconRes.stdout);
    }
  }
  fs.copyFileSync(shim, path.join(packageDir, path.basename(shim)));
  fs.cpSync(path.join(REPO, 'desktop-tauri', 'ui'), path.join(packageDir, 'ui'), { recursive: true });
  // Downgrade oklch()/color-mix() to Win7 Edge 109 (Chromium 109) compatible CSS.
  const compat = spawnSync(process.execPath, [
    path.join(__dirname, 'win7-ui-compat.mjs'),
    path.join(packageDir, 'ui'),
  ], { stdio: 'inherit' });
  if (compat.status !== 0) throw new Error(`win7 ui compat failed for ${key}`);
  fs.copyFileSync(
    path.join(REPO, 'packaging', 'windows', 'install-service.ps1'),
    path.join(packageDir, 'install-service.ps1'),
  );
  // End-user launchers and Chinese quick-start guide (UTF-8 BOM for Win7 Notepad).
  const win7Assets = path.join(REPO, 'packaging', 'windows', 'win7');
  for (const name of fs.readdirSync(win7Assets)) {
    const src = path.join(win7Assets, name);
    if (!fs.statSync(src).isFile()) continue;
    fs.copyFileSync(src, path.join(packageDir, name));
  }
  // Native WebView2 desktop launcher (Agent2API.exe) + matching WebView2Loader.dll.
  for (const name of ['Agent2API.exe', 'WebView2Loader.dll']) {
    const src = path.join(REPO, 'packaging', 'windows', 'win7-launcher', 'dist', key, name);
    if (fs.existsSync(src)) fs.copyFileSync(src, path.join(packageDir, name));
  }
  console.log(`package ready: ${packageDir}`);
}

if (failed) process.exit(1);
console.log('\nAll Win7 packages built successfully.');
