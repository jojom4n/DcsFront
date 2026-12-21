// Colour-vision-deficiency check for the mission-family palette (B3 acceptance):
// deuteranopia and protanopia simulated with the Machado et al. (2009) severity-1.0
// matrices on linear RGB; pairwise ΔE76 in Lab between the simulated family colours.
//   node web/dev/colourblind.mjs
// Every theme block in web/css/tokens.css is tested (:root = Night, plus Day and
// Red-night when present). A pair under ΔE 20 is flagged: at map scale the glyph
// (TASKG) is the back-up channel, the hue must not be the only one.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';

const css = readFileSync(fileURLToPath(new URL('../css/tokens.css', import.meta.url)), 'utf8');

// ---------- tokens.css: :root plus [data-theme="..."] override blocks ----------
const blocks = [];
for (const m of css.matchAll(/(?::root(?:\[data-theme="([a-z-]+)"\])?)\s*\{([^}]*)\}/g)) blocks.push([m[1] || 'night', m[2]]);
const themes = new Map();
for (const [name, body] of blocks) {
  const toks = themes.get(name) || new Map();
  for (const t of body.matchAll(/(--[\w-]+)\s*:\s*([^;]+);/g)) toks.set(t[1], t[2].trim());
  themes.set(name, toks);
}

// ---------- colour science ----------
const hex2rgb = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16) / 255);
const lin = c => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);
const delin = c => (c <= 0.0031308 ? 12.92 * c : 1.055 * c ** (1 / 2.4) - 0.055);
const toLin = h => hex2rgb(h).map(lin);
const toHex = v => '#' + v.map(c => Math.round(Math.max(0, Math.min(1, delin(c))) * 255).toString(16).padStart(2, '0')).join('');

// Machado et al. 2009, severity 1.0 (full deficiency), linear RGB
const MAT = {
  protanopia: [[0.152286, 1.052583, -0.204868], [0.114503, 0.786281, 0.099216], [-0.003882, -0.048116, 1.051998]],
  deuteranopia: [[0.367322, 0.860646, -0.227968], [0.280085, 0.672501, 0.047413], [-0.011820, 0.042940, 0.968881]],
};
const sim = (rgb, m) => m.map(row => row[0] * rgb[0] + row[1] * rgb[1] + row[2] * rgb[2]);

// linear RGB -> XYZ (D65) -> Lab
const lab = rgb => {
  const [r, g, b] = rgb;
  const x = (r * 0.4124564 + g * 0.3575761 + b * 0.1804375) / 0.95047;
  const y = r * 0.2126729 + g * 0.7151522 + b * 0.0721750;
  const z = (r * 0.0193339 + g * 0.1191920 + b * 0.9503041) / 1.08883;
  const f = t => (t > 0.008856 ? Math.cbrt(t) : 7.787 * t + 16 / 116);
  const [fx, fy, fz] = [f(x), f(y), f(z)];
  return [116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)];
};
const dE = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);

// ---------- run ----------
let bad = 0;
for (const [theme, toks] of themes) {
  const fams = [...toks.keys()].filter(k => /^--tk-/.test(k)).sort();
  if (!fams.length) continue;
  console.log(`\n== ${theme} ==`);
  for (const cond of ['protanopia', 'deuteranopia']) {
    const sims = fams.map(k => lab(sim(toLin(toks.get(k)), MAT[cond])));
    const pairs = [];
    for (let i = 0; i < fams.length; i++) for (let j = i + 1; j < fams.length; j++)
      pairs.push([dE(sims[i], sims[j]), fams[i], fams[j]]);
    pairs.sort((a, b) => a[0] - b[0]);
    const flagged = pairs.filter(p => p[0] < 20);
    console.log(` ${cond}: closest ${pairs[0][1]}↔${pairs[0][2]} ΔE ${pairs[0][0].toFixed(1)}` +
      (flagged.length ? `  FLAG ${flagged.map(p => `${p[1]}↔${p[2]} ${p[0].toFixed(1)}`).join(', ')}` : '  ok'));
    if (flagged.length) bad += flagged.length;
  }
  // the simulated colours, for a visual spot check
  for (const cond of ['protanopia', 'deuteranopia']) {
    const row = fams.map(k => `${k.replace('--tk-', '')}=${toHex(sim(toLin(toks.get(k)), MAT[cond]))}`).join(' ');
    console.log(` ${cond} simulated: ${row}`);
  }
}
console.log(bad ? `\n${bad} confusable pair(s) under ΔE 20` : '\nall family pairs above ΔE 20 in both conditions');
process.exitCode = bad ? 1 : 0;
