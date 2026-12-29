#!/usr/bin/env node
// Downgrade Agent2API's modern CSS to Win7 Edge 109 (Chromium 109) compatible CSS.
//
// Root cause: islands/ui.css defines --ui-* theme tokens with oklch(), with no hex
// fallback. CSS custom properties are not validated at parse time, so Edge 109
// accepts the token string but rejects every `background: var(--ui-background)`
// at computed-value time -> transparent panels, missing overlays, stacked dialogs.
// In addition, ~450 color-mix() declarations are dropped wholesale by Chromium 109.
//
// This script rewrites a COPY of ui/ shipped in Win7 packages:
//   * oklch(...) literals -> #rrggbb / rgba(...)
//   * color-mix(in <space>, A p%, B [q%]) -> precomputed var(--w7-mix-N),
//     with light / dark / system prefers-color-scheme definitions appended
//   * unwraps @supports (color: color-mix(...)) blocks so Edge 109 uses the
//     enhanced soft/tint values instead of the solid-color crude fallbacks.
//
// Usage: node scripts/win7-ui-compat.mjs <ui-dir>
import fs from 'node:fs';
import path from 'node:path';

const uiDir = process.argv[2];
if (!uiDir || !fs.existsSync(path.join(uiDir, 'islands', 'ui.css'))) {
  console.error('usage: node scripts/win7-ui-compat.mjs <ui-dir>');
  process.exit(2);
}

const clamp = (x) => Math.max(0, Math.min(1, x));
const toHex = (v) => Math.round(clamp(v) * 255).toString(16).padStart(2, '0');
const fmtColor = (r, g, b, a = 1) => {
  if (a >= 0.999) return `#${toHex(r)}${toHex(g)}${toHex(b)}`;
  return `rgba(${Math.round(clamp(r) * 255)},${Math.round(clamp(g) * 255)},${Math.round(clamp(b) * 255)},${Number(a.toFixed(3))})`;
};

function oklchToRgb(L, C, Hdeg) {
  const h = (Hdeg * Math.PI) / 180;
  const a = C * Math.cos(h);
  const b = C * Math.sin(h);
  const l_ = L + 0.3963377774 * a + 0.2158037573 * b;
  const m_ = L - 0.1055613458 * a - 0.0638541728 * b;
  const s_ = L - 0.0894841775 * a - 1.291485548 * b;
  const l = l_ * l_ * l_;
  const m = m_ * m_ * m_;
  const s = s_ * s_ * s_;
  const lr = +4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
  const lg = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
  const lb = -0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s;
  const gamma = (c) => (c <= 0.0031308 ? 12.92 * c : 1.055 * Math.pow(Math.max(0, c), 1 / 2.4) - 0.055);
  return [clamp(gamma(lr)), clamp(gamma(lg)), clamp(gamma(lb))];
}

function parseNumOrPct(s) {
  s = s.trim();
  if (s.endsWith('%')) return parseFloat(s) / 100;
  return parseFloat(s);
}

// Span-based replacement (avoid recursive regex).
function convertOklch(css) {
  let out = '';
  let i = 0;
  while (i < css.length) {
    const j = css.indexOf('oklch(', i);
    if (j < 0) { out += css.slice(i); break; }
    out += css.slice(i, j);
    let p = j + 6;
    let depth = 1;
    while (p < css.length && depth > 0) {
      if (css[p] === '(') depth++;
      else if (css[p] === ')') depth--;
      if (depth > 0) p++;
    }
    const args = css.slice(j + 6, p).trim();
    const [main, alphaPart] = args.split('/');
    const nums = main.trim().split(/\s+/);
    if (nums.length >= 3) {
      const L = parseNumOrPct(nums[0]);
      const C = parseFloat(nums[1]) || 0;
      const H = parseFloat(nums[2]) || 0;
      const alpha = alphaPart !== undefined ? parseNumOrPct(alphaPart) : 1;
      const [r, g, b] = oklchToRgb(L, C, H);
      out += fmtColor(r, g, b, Number.isFinite(alpha) ? alpha : 1);
    } else {
      out += 'oklch(' + args + ')';
    }
    i = p + 1;
  }
  return out;
}

function parseColor(s, tokens, allowCurrentColor = false, depthSeen = 0) {
  s = s.trim();
  if (depthSeen > 20) return null;
  if (s.startsWith('var(') && s.endsWith(')')) {
    const inner = s.slice(4, -1);
    let d = 0, comma = -1;
    for (let i = 0; i < inner.length; i++) {
      const ch = inner[i];
      if (ch === '(') d++;
      else if (ch === ')') d--;
      else if (ch === ',' && d === 0) { comma = i; break; }
    }
    const name = (comma >= 0 ? inner.slice(0, comma) : inner).trim();
    const fallback = comma >= 0 ? inner.slice(comma + 1).trim() : null;
    if (tokens[name] !== undefined) return parseColor(tokens[name], tokens, allowCurrentColor, depthSeen + 1);
    if (fallback) return parseColor(fallback, tokens, allowCurrentColor, depthSeen + 1);
    return null;
  }
  if (s === 'transparent') return [0, 0, 0, 0];
  if (s === 'white' || s === '#fff') return [1, 1, 1, 1];
  if (s === 'black' || s === '#000') return [0, 0, 0, 1];
  if (s === 'red') return [1, 0, 0, 1];
  if (s === 'currentColor') {
    if (allowCurrentColor) return 'currentColor';
    return null;
  }
  if (s.startsWith('#')) {
    let h = s.slice(1);
    if (h.length === 3 || h.length === 4) h = [...h].map((c) => c + c).join('');
    if (h.length === 6 || h.length === 8) {
      const r = parseInt(h.slice(0, 2), 16) / 255;
      const g = parseInt(h.slice(2, 4), 16) / 255;
      const b = parseInt(h.slice(4, 6), 16) / 255;
      const a = h.length === 8 ? parseInt(h.slice(6, 8), 16) / 255 : 1;
      return [r, g, b, a];
    }
  }
  const m = /^rgba?\(\s*([^)]+)\)$/.exec(s);
  if (m) {
    const p = m[1].split(/[,\s/]+/).filter(Boolean);
    if (p.length >= 3) {
      const f = (x) => (x.endsWith('%') ? parseFloat(x) / 100 : parseFloat(x) / 255);
      return [clamp(f(p[0])), clamp(f(p[1])), clamp(f(p[2])), p[3] !== undefined ? parseNumOrPct(p[3]) : 1];
    }
  }
  const o = /^oklch\(/.exec(s);
  if (o) {
    const inner = s.slice(6, -1).trim();
    const [main, ap] = inner.split('/');
    const n = main.trim().split(/\s+/);
    if (n.length >= 3) {
      const [r, g, b] = oklchToRgb(parseNumOrPct(n[0]), parseFloat(n[1]) || 0, parseFloat(n[2]) || 0);
      return [r, g, b, ap !== undefined ? parseNumOrPct(ap) : 1];
    }
  }
  return null;
}

// Split top-level comma-separated arguments respecting parens.
function splitArgs(s) {
  const args = [];
  let depth = 0, cur = '';
  for (const ch of s) {
    if (ch === '(') depth++;
    else if (ch === ')') depth--;
    if (ch === ',' && depth === 0) { args.push(cur.trim()); cur = ''; }
    else cur += ch;
  }
  if (cur.trim()) args.push(cur.trim());
  return args;
}

function resolveColorMix(expr, tokens) {
  const args = splitArgs(expr.slice('color-mix('.length, -1));
  if (args.length < 3) return null;
  const space = args[0].trim(); // in srgb / in oklab / in lab ...
  const aRaw = args[1], bRaw = args[2];
  const pctA = /^(.+?)\s+(\d+(?:\.\d+)?)%$/.exec(aRaw);
  const pctB = /^(.+?)\s+(\d+(?:\.\d+)?)%$/.exec(bRaw);
  const aTok = pctA ? pctA[1].trim() : aRaw.trim();
  const bTok = pctB ? pctB[1].trim() : bRaw.trim();
  let wa = pctA ? parseFloat(pctA[2]) : (pctB ? 100 - parseFloat(pctB[2]) : 50);
  let wb = pctB ? parseFloat(pctB[2]) : (pctA ? 100 - parseFloat(pctA[2]) : 50);
  if (wa + wb <= 0) return null;
  const norm = wa + wb;
  wa /= norm; wb /= norm;
  const A = parseColor(aTok, tokens, true);
  const B = parseColor(bTok, tokens, true);
  if (!A || !B) return null;
  if (A === 'currentColor' || B === 'currentColor') {
    const other = A === 'currentColor' ? B : A;
    const p = A === 'currentColor' ? wa : wb;
    return { currentAlpha: Number((other[3] * p).toFixed(3)) };
  }
  // Premultiplied-alpha channel mixing (CSS color-mix semantics: transparent must
  // reduce alpha without pulling RGB toward black).
  const mix = (k) => {
    const pa = A[k] * A[3], pb = B[k] * B[3];
    const pm = space === 'in oklab' || space === 'in lab'
      ? Math.pow(wa * Math.pow(pa, 2.2) + wb * Math.pow(pb, 2.2), 1 / 2.2)
      : wa * pa + wb * pb;
    return pm;
  };
  const a = wa * A[3] + wb * B[3];
  if (a <= 0) return { color: 'rgba(0,0,0,0)' };
  const r = mix(0) / a, g = mix(1) / a, b = mix(2) / a;
  return { color: fmtColor(r, g, b, a) };
}

// Collect CSS files
const cssFiles = [];
function walk(dir) {
  for (const name of fs.readdirSync(dir)) {
    const p = path.join(dir, name);
    if (fs.statSync(p).isDirectory()) walk(p);
    else if (name.endsWith('.css')) cssFiles.push(p);
  }
}
walk(uiDir);

// Step 1: oklch -> hex/rgba across all CSS files
let oklchCount = 0;
for (const p of cssFiles) {
  const s = fs.readFileSync(p, 'utf8');
  const out = convertOklch(s);
  if (out !== s) {
    oklchCount += (s.match(/oklch\(/g) || []).length;
    fs.writeFileSync(p, out);
  }
}

// Step 1b: Unwrap `@supports (color: color-mix(...)) { ... }` blocks.
// Original fallback values outside these blocks are crude (`--ui-primary-soft:
// var(--ui-primary)` -> solid blue bg with dark blue text, `--ui-destructive-soft:
// var(--ui-destructive)` -> solid red bg with red text). Since we precompute all
// color-mix() values to hex/rgba anyway, Edge 109 must apply the enhanced inner
// rules directly rather than falling back to those crude values.
function unwrapColorMixSupports(src) {
  let s = src;
  for (let pass = 0; pass < 200; pass++) {
    let changed = false;
    let search = 0;
    let out = '';
    while (search < s.length) {
      const at = s.indexOf('@supports', search);
      if (at < 0) { out += s.slice(search); break; }
      const brace = s.indexOf('{', at);
      if (brace < 0) { out += s.slice(search); break; }
      const prelude = s.slice(at, brace).trim();
      out += s.slice(search, at);
      if (!/^@supports\s*\(\s*color\s*:\s*color-mix\(/.test(prelude)) {
        out += s.slice(at, brace + 1);
        search = brace + 1;
        continue;
      }
      let depth = 1, p = brace + 1;
      while (p < s.length && depth > 0) {
        if (s[p] === '{') depth++;
        else if (s[p] === '}') depth--;
        p++;
      }
      out += s.slice(brace + 1, p - 1); // inner content without @supports wrapper
      search = p;
      changed = true;
    }
    s = out;
    if (!changed) break;
  }
  return s;
}

for (const p of cssFiles) {
  const src = fs.readFileSync(p, 'utf8');
  if (src.includes('@supports')) {
    const out = unwrapColorMixSupports(src);
    if (out !== src) fs.writeFileSync(p, out);
  }
}

// Step 2: build light/dark token maps from the converted CSS
function extractTokens(source, selectorNeedle) {
  const tokens = {};
  let i = 0;
  while (i < source.length) {
    const s = source.indexOf('{', i);
    if (s < 0) break;
    const b = Math.max(source.lastIndexOf('}', s), source.lastIndexOf(';', s));
    const pre = source.slice(b + 1, s).trim();
    let d = 1, e = s + 1;
    while (e < source.length && d > 0) {
      if (source[e] === '{') d++;
      else if (source[e] === '}') d--;
      if (d > 0) e++;
    }
    const body = source.slice(s + 1, e);
    if (selectorNeedle(pre) && !pre.startsWith('@')) {
      for (const m of body.matchAll(/(--[a-zA-Z0-9_-]+)\s*:\s*([^;}]+)/g)) {
        tokens[m[1]] = m[2].trim();
      }
    }
    i = s + 1; // also scan nested blocks (e.g. @media -> :root[data-theme=system])
  }
  return tokens;
}
const uiCssPath = path.join(uiDir, 'islands', 'ui.css');
const uiCss = fs.readFileSync(uiCssPath, 'utf8');
const lightTokens = extractTokens(uiCss, (pre) => /(^|,)\s*:root\s*$/.test(pre) || pre === ':root' || pre.includes(':root,') || pre.includes(',:root'));
const darkTokens = { ...lightTokens, ...extractTokens(uiCss, (pre) => pre.includes(':root[data-theme=dark]') || pre.includes(':root[data-theme=system]')) };

// Fallback neutral text color for currentColor mixes
const mixDefs = new Map(); // expr -> index
const indices = [];
function transformDeclarationValue(value) {
  let out = '';
  let i = 0;
  while (i < value.length) {
    const j = value.indexOf('color-mix(', i);
    if (j < 0) { out += value.slice(i); break; }
    out += value.slice(i, j);
    let p = j + 10, d = 1;
    while (p < value.length && d > 0) {
      if (value[p] === '(') d++;
      else if (value[p] === ')') d--;
      if (d > 0) p++;
    }
    const expr = value.slice(j, p + 1);
    // Leave @supports feature-query condition untouched
    if (/@supports\s*\([^;{}]*$/.test(value.slice(Math.max(0, j - 60), j))) {
      out += expr;
      i = p + 1;
      continue;
    }
    if (!mixDefs.has(expr)) {
      mixDefs.set(expr, indices.length);
      indices.push(expr);
    }
    out += `var(--w7-mix-${mixDefs.get(expr)})`;
    i = p + 1;
  }
  return out.replace(/light-dark\(\s*([^,()]+)\s*,[^)]*\)/g, '$1');
}

// Step 3: transform declarations (not @supports conditions) in every CSS file
function transformCss(src) {
  let out = "";
  let i = 0;
  while (i < src.length) {
    let p = i, depth = 0, quote = "";
    while (p < src.length) {
      const ch = src[p];
      if (quote) {
        if (ch === quote && src[p - 1] !== "\\") quote = "";
      } else if (ch === "\"" || ch === "\x27") quote = ch;
      else if (ch === "(") depth++;
      else if (ch === ")") depth = Math.max(0, depth - 1);
      else if (depth === 0 && (ch === ";" || ch === "{" || ch === "}")) break;
      p++;
    }
    const chunk = src.slice(i, p);
    const term = src[p] || "";
    const emit = (text, suffix) => {
      const colon = text.indexOf(":");
      if (colon > 0 && !text.trim().startsWith("@")) {
        const prop = text.slice(0, colon), val = text.slice(colon + 1);
        const nv = transformDeclarationValue(val);
        if (nv !== val) mixCount++;
        out += prop + ":" + nv + suffix;
      } else {
        out += text + suffix;
      }
    };
    if (term === "{") {
      out += chunk + "{"; // selector / at-rule prelude: keep verbatim
    } else if (term === "}") {
      // A block's final declaration often has no trailing ';'; split before its '{'
      const lb = chunk.lastIndexOf("{");
      if (lb >= 0) {
        out += chunk.slice(0, lb + 1);
        emit(chunk.slice(lb + 1), "");
      } else {
        emit(chunk, "");
      }
      out += "}";
    } else if (term === ";") {
      emit(chunk, ";");
    } else {
      out += chunk;
    }
    i = p + (term ? 1 : 0);
  }
  return out;
}

let mixCount = 0;
for (const p of cssFiles) {
  const src = fs.readFileSync(p, "utf8");
  const out = transformCss(src);
  if (out !== src) fs.writeFileSync(p, out);
}

// Step 4: append precomputed --w7-mix-* custom properties for light/dark/system
const lightDefs = [], darkDefs = [], systemDefs = [];
for (let idx = 0; idx < indices.length; idx++) {
  const expr = indices[idx];
  const name = `--w7-mix-${idx}`;
  const l = resolveColorMix(expr, lightTokens);
  const d = resolveColorMix(expr, darkTokens);
  const pick = (r, alpha) => r ? r.color : `rgba(${alpha ? '255,255,255' : '0,0,0'},${r && r.currentAlpha !== undefined ? r.currentAlpha : (alpha ? 0.08 : 0.08)})`;
  const lv = l ? (l.color || pick(l, false)) : '#808080';
  const dv = d ? (d.color || pick(d, true)) : '#c0c0c0';
  lightDefs.push(`${name}:${lv}`);
  darkDefs.push(`${name}:${dv}`);
  systemDefs.push(`${name}:${dv}`);
}
const fallbackCss = `\n/* Win7 Edge 109 compatibility: precomputed color-mix() tokens */\n:root{${lightDefs.join(';')}}\n:root[data-theme=dark]{${darkDefs.join(';')}}\n@media(prefers-color-scheme:dark){:root[data-theme=system]{${systemDefs.join(';')}}}\n`;
fs.appendFileSync(uiCssPath, fallbackCss);
console.log(`win7-ui-compat: converted ${oklchCount} oklch() literals, ${indices.length} unique color-mix() expressions (${mixCount} declarations)`);
