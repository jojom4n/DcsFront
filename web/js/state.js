import { screen } from './ui/menu.js';
import { front, objs, terr, threats, towns, units } from './map/layers.js';
import { map } from './map/map.js';
import { down, pending, segDist } from './ui/route-edit.js';
import { render, wins } from './ui/shell.js';
import { sound } from './sound.js';
'use strict';
// DcsFront - interface (design v2): full-screen map on a canvas (DCS coordinates x = north, z = east), windows float above it.
// Data from /api/state (every second).
export function $(s) { return document.querySelector(s); }
export function esc(s) { return String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c])); }
export const FT = 0.3048, KT = 0.514444, NM = 1852;
// The palette is read off the CSS tokens at boot and again on every theme switch:
// the canvas and the chrome cannot drift apart (B3).
export const tok = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
// Blue/Red/None are keyed by the Side enum.
export const PAL = {};
export const FONT = '"IBM Plex Sans Condensed", "Bahnschrift SemiCondensed", Bahnschrift, "Segoe UI", sans-serif', MONO = '"IBM Plex Mono", Consolas, monospace';
// The mission families: one hue per family (--tk-* in tokens.css) and one glyph per task.
export const FAM = { CAP: 'air', Sweep: 'air', Escort: 'air', TARCAP: 'air', SEAD: 'sup', DEAD: 'sup', Jammer: 'sup', Strike: 'atk', OCA: 'atk', BAI: 'atk', Interdiction: 'atk', CAS: 'cas', Antiship: 'ship', AWACS: 'spt', Tanker: 'spt', Recon: 'spt', CSAR: 'spt', Transport: 'spt' };   // CSAR and Transport are in tasks.txt: rescue and airlift fly as neutral support
export const TASKC = {};
export const TASKG = { CAP: '○', Sweep: '◇', Escort: '△', TARCAP: '◎', SEAD: '⊗', DEAD: '⊘', Jammer: '⊞', Strike: '■', OCA: '▣', BAI: '▽', Interdiction: '▬', CAS: '▲', Antiship: '◆', AWACS: '⊚', Tanker: '⊟', Recon: '◉', CSAR: '⊕', Transport: '↔' };
export function refreshPalette() {           // mutates in place: every importer holds the same objects
  Object.assign(PAL, { sym: tok('--sym'), text: tok('--text'), dim: tok('--dim'), faint: tok('--faint'), accent: tok('--accent'), front: tok('--front'), ok: tok('--ok'), warn: tok('--warn'), red: tok('--red'), bg: tok('--bg'), Blue: tok('--fr'), Red: tok('--ho'), None: tok('--none') });
  for (const [task, fam] of Object.entries(FAM)) TASKC[task] = tok('--tk-' + fam);
}
refreshPalette();
export const KIND = { Airbase: 'Airbase', Depot: 'Depot', Factory: 'Factory', Port: 'Port', Bridge: 'Bridge', Ewr: 'EW radar', Sam: 'SAM site', Cp: 'Command post', Tel: 'Missile launcher' };
export const UKIND = { Armor: 'Armor', Mech: 'Mech. infantry', Motor: 'Mot. infantry', Art: 'Artillery', Shorad: 'SHORAD' };
export const WPK = { start: 'Takeoff', nav: 'Waypoint', push: 'Push', ip: 'IP', target: 'Target', egress: 'Egress', orbit: 'Station', orbit2: 'Station end', land: 'Landing' };
// F-14A/B without GPS: the INS only knows the first 3 numbered waypoints + NTP DP/IP/ST/HA + home airbase
export const F14INS = ['F-14B', 'F-14A-135-GR', 'F-14A-135-GR-Early', 'F-14A-95-GR'];
export function wpk(type, k) { return (F14INS.includes(type) && { push: 'DP', ip: 'IP', target: 'ST', egress: 'HA' }[k]) || WPK[k] || k; }
export const TYP = { MOSCOW: 'Slava cruiser', REZKY: 'Krivak frigate', ALBATROS: 'Grisha corvette', TICONDEROG: 'Ticonderoga cruiser', PERRY: 'Perry frigate', MOLNIYA: 'Tarantul missile boat', 'FA-18C_hornet': 'F/A-18C', 'F-15ESE': 'F-15E', 'F-16C_50': 'F-16C', 'A-10C_2': 'A-10C II', AV8BNA: 'AV-8B', 'M-2000C': 'Mirage 2000C', 'Mirage-F1EE': 'Mirage F1EE', 'Mirage-F1CE': 'Mirage F1CE', 'Mirage-F1M-EE': 'Mirage F1M', 'MiG-21Bis': 'MiG-21bis', AJS37: 'AJS-37 Viggen',
  'F-4E-45MC': 'F-4E Phantom II', 'Ka-50_3': 'Ka-50 III', SA342M: 'Gazelle M', SA342L: 'Gazelle L', SA342Mistral: 'Gazelle Mistral', SA342Minigun: 'Gazelle Minigun', OH58D: 'OH-58D', 'CH-47Fbl1': 'CH-47F', 'F-86F Sabre': 'F-86F', 'MiG-29 Fulcrum': 'MiG-29 (FC)', 'F-14A-135-GR': 'F-14A Late', 'F-14A-135-GR-Early': 'F-14A Early', 'F-14A-95-GR': 'F-14A Export', 'F-14B': 'F-14B', 'F-14BU': 'F-14B(U)', 'MiG-29G': 'MiG-29G', 'F-5E-3': 'F-5E', 'AH-64D_BLK_II': 'AH-64D', KC135MPRS: 'KC-135 MPRS', 'KC-135': 'KC-135' };
export const SKILL = ['Average', 'Good', 'High', 'Excellent'];
export const ATTACK = ['Strike', 'OCA', 'DEAD', 'CAS', 'BAI', 'Interdiction'];
export const DEFTASK = { Sam: 'DEAD', Bridge: 'Interdiction', Airbase: 'OCA' };
export const WINS = { sit: ['Situation', '1', 'Sitrep', '<rect x="3" y="3.5" width="12" height="11" rx="1"/><path d="M3 7.5h12M7.5 7.5v7"/>'], ato: ['ATO', '2', 'ATO', '<circle cx="9" cy="9" r="6"/><path d="M9 5.6V9l2.3 1.9"/>'], frag: ['Frag order', '3', 'Frag', '<path d="M6.5 4.5H15M6.5 9H15M6.5 13.5H12"/><path d="M3 4.2l1.1 1.1L6.3 3M3 8.7l1.1 1.1L6.3 7.5"/>'], log: ['Logistics', '4', 'Log', '<path d="M2.5 5h8v7h-8z"/><path d="M10.5 7.5h2.6l2.4 2.5v2h-5"/><circle cx="5.6" cy="13.6" r="1.4"/><circle cx="12.4" cy="13.6" r="1.4"/>'], sqn: ['Squadrons', '5', 'Squadron', '<path d="M4.5 15.5v-12M4.5 3.5h9l-2.2 3 2.2 3h-9"/>'], ev: ['Reports', '6', 'Reports', '<path d="M9 3a4.6 4.6 0 0 1 4.6 4.6v2.9l1.4 2.4H3l1.4-2.4V7.6A4.6 4.6 0 0 1 9 3z"/><path d="M7.4 15.4a1.7 1.7 0 0 0 3.2 0"/>'], deb: ['Debriefing', '7', 'Debrief', '<path d="M3.5 14.5h11M6.2 14.5V9.2M9 14.5V5.5M11.8 14.5v-6.6"/>'], pilot: ['Pilot', '8', 'Pilot', '<circle cx="9" cy="6" r="2.7"/><path d="M3.9 15c.8-3 2.7-4.6 5.1-4.6S13.3 12 14.1 15"/>'] };   // the fourth field is the rail icon: 18x18 stroke paths, dock() wraps them
export const UP = ['airborne', 'on task', 'RTB', 'aborted'];
export const MON = ['JAN', 'FEB', 'MAR', 'APR', 'MAY', 'JUN', 'JUL', 'AUG', 'SEP', 'OCT', 'NOV', 'DEC'];
export const WDD = ['SUN', 'MON', 'TUE', 'WED', 'THU', 'FRI', 'SAT'];

// ---------- Helpers ----------

export function T(s) { return s ? Date.parse(String(s).slice(0, 19) + 'Z') : 0; }          // campaign time, treated as UTC
export function hm(s) { return s ? String(s).slice(11, 16) : '–'; }
export function iso(ms) { return new Date(ms).toISOString().slice(0, 19); }
// war time interpolated smoothly between fetches: seconds into the running minute (Acc) + real time elapsed since then x tempo
export function now() { return T(W.Time) + ((W.Acc || 0) + Math.min((performance.now() - W.at) / 1000, Math.max(1.5, 65 / (W.Rate || 1))) * (W.Rate || 0)) * 1000; }
export function pad(n) { return String(n).padStart(2, '0'); }
export function day(s) { const d = new Date(T(s)); return `${WDD[d.getUTCDay()]} ${pad(d.getUTCDate())} ${MON[d.getUTCMonth()]}`; }   // SAT 20 DEC - never DD/MM, which reads as MM/DD across the Atlantic
export function dtg(s) { const d = new Date(T(s)); return `${pad(d.getUTCDate())}${pad(d.getUTCHours())}${pad(d.getUTCMinutes())}Z ${MON[d.getUTCMonth()]} ${String(d.getUTCFullYear()).slice(2)}`; }
export function ago(s) { const m = Math.max(0, Math.round((now() - T(s)) / 60000)); return m < 90 ? `${m} min ago` : `${Math.round(m / 60)} h ago`; }
export function pct(v) { return v < 0 ? '?' : Math.round(v * 100) + ' %'; }
export function bar(v, w) { return v < 0 ? '<span class="dim">?</span>' : `<span class="bar" title="${pct(v)}"${w ? ` style="width:${w}px"` : ''}><i style="width:${Math.max(0, Math.min(100, v * 100))}%;background:${v < 0.35 ? 'var(--red)' : v < 0.7 ? 'var(--warn)' : 'var(--ok)'}"></i></span>`; }
export function chip(t) { return `<span class="chip"><i style="color:${TASKC[t] || 'var(--dim)'}">${TASKG[t] || '□'}</i>${esc(t)}</span>`; }
export function kv(rows) { return `<div class="kv">${rows.filter(Boolean).map(([a, b]) => `<span>${a}</span><span>${b}</span>`).join('')}</div>`; }
export function typ(t) { return TYP[t] || t; }
export function deckable(t, ship) { return ((S.Types.find(x => x.Type === t)?.Decks || {})[ship] === true); }   // can this type fly from the chosen carrier's deck
export function deckShip(rows) {                                    // the ship whose deck takes the most of the embarked squadrons: the Harriers and the helicopters go to the Tarawa
  const on = (rows || []).filter(q => q.Carrier);
  if (!on.length) return '';
  return ['CVN_75', 'Stennis', 'Tarawa'].sort((a, b) => on.filter(q => deckable(q.Type, b)).length - on.filter(q => deckable(q.Type, a)).length)[0];
}
export function own(x) { return x.Side === W.Player; }
export function up(f) { return UP.includes(f.Status) || !!f.Src; }
export function fname(p) { return String(p || '').split(/[\\/]/).pop(); }
export function sideName(s) { return s === 'Blue' ? 'Blue' : s === 'Red' ? 'Red' : 'neutral'; }
/// The airfield a squadron sits on: the scenario's own base table, because an airfield in the rear of the
/// front is not an objective and is therefore not in W.ob - the squadrons there would lose their routes.
export const baseOf = q => S.Bases?.find(b => b.Id === q?.Base) ?? W.ob.get(q?.Base);
export function baseName(q) { return baseOf(q)?.Name ?? '?'; }
export function editable(f) { return !!f && own(f) && f.Status === 'planned' && !W.Mission && (!W.You || f.Owner === W.You); }
export function hostOnly() { return W.Mission || W.You ? 'disabled' : ''; }                     // loadouts per type are set by the host
export function rt(f) { return pending && pending.id === f.Id ? pending.r : f.Route; }
export function store(k, v) { try { localStorage.setItem('dcsfront.' + k, JSON.stringify(v)); } catch { } }
export function recall(k) { try { return JSON.parse(localStorage.getItem('dcsfront.' + k)); } catch { return null; } }   // a hoisted declaration: the window modules read it while state.js is still evaluating (the import graph is cyclic)

export const ov = $('#ov'), ctx = ov.getContext('2d'), mapEl = $('#map');

// ---------- State: the single mutable store (every other module reads it, only these files write it) ----------
export let W = null, S = null, loading = null;                       // W: /api/state (the campaign), S: /api/static (the catalogue), loading: the running fetch
export let sel = null;                                               // selected object on the map: { t, id }
export let assess = { id: 0, key: '', lines: [], busy: false };       // flight assessment in the Plan tab
export let saveSel = 0, kprof = '';                                  // marked row of the save list, loadout profile of the Weapons tab
export let ruler = { on: false, a: null, b: null, h: null };           // ruler: two clicks mark the measured line ends, h = live hover end
export const replay = { on: false, t0: 0, t1: 0, t: 0, sel: -1 };         // debrief replay: while the Debrief timeline scrubs, the map shows the sortie events up to t only
export let mapEntered = false;                                       // map was entered this page load: entry centers on the action, once
// the selection and the assessment are written from the map clicks and from the window actions alike
export function setSel(v) { sel = v; }
export function setAssess(v) { assess = v; }
export function setSaveSel(v) { saveSel = v; }
export function setKprof(v) { kprof = v; }
export function setMapEntered(v) { mapEntered = v; }             // imported bindings are read-only: the window modules set the flag through here
/// The catalogue, retried while the app is still starting (or just reloading).
export async function getStatic() {
  for (;;) {
    try { S = await api('static'); return; }
    catch { if (!$('#dlg [data-jn]')) toast('No connection – is DcsFront.exe running?'); await new Promise(ok => setTimeout(ok, 1500)); }
  }
}
export const open = new Set(), form = { task: '', sqn: '' };
export const st = Object.assign({ screen: 'menu', layOpen: false, run: 16, wins: {} }, recall('st') || {});
export const lay = Object.assign({ terr: true, borders: true, country: true, towns: true, rail: true, units: true, objs: true, conv: true, air: true, threats: true, alt: 20000, altLens: false, hoverFrames: false }, recall('lay') || {});
export function saveSt() { store('st', st); }

export function who() { return recall('who') || {}; }
export async function api(p, body) {
  const h = { 'X-Who': encodeURIComponent(who().name || ''), 'X-Code': who().code || '' };      // players on the network; the host does not need this
  const r = await fetch('/api/' + p, body === undefined ? { headers: h } : { method: 'POST', body: JSON.stringify(body), headers: h });
  const t = await r.text();
  if (r.status === 403) join();
  if (!r.ok) throw new Error(t || 'Error ' + r.status);
  return t ? JSON.parse(t) : null;
}
export async function run(f) { try { await f(); } catch (e) { toast(e.message); } await load(); }

export function toast(m, ok, sticky) { const t = $('#toast'); t.textContent = m; t.className = ok ? 'ok' : ''; t.hidden = false; clearTimeout(toast.h); if (!sticky) toast.h = setTimeout(() => t.hidden = true, ok ? 3500 : 7000); }

const eventKey = e => JSON.stringify([e.T, e.Side, e.Kind, e.Text, e.X, e.Z]);
function freshEvents(prev, next) {
  const old = new Map();
  for (const e of prev.Events || []) { const k = eventKey(e); old.set(k, (old.get(k) || 0) + 1); }
  const fresh = [];
  for (const e of next.Events || []) {
    const k = eventKey(e), n = old.get(k) || 0;
    if (n) old.set(k, n - 1); else fresh.push(e);
  }
  return fresh;
}
function onRoute(f, o) {
  const r = rt(f), radius = (o.Range || 0) + 10000;
  if (!r?.length || radius <= 10000) return false;
  if (r.length === 1) return Math.hypot(r[0].X - o.X, r[0].Z - o.Z) < radius;
  for (let i = 1; i < r.length; i++) {
    const a = r[i - 1], b = r[i];
    if (segDist(o.X, o.Z, a.X, a.Z, b.X, b.Z) < radius) return true;
  }
  return false;
}

function criticalAlerts(prev, next) {
  if (!prev || prev.Save !== next.Save || prev.Start !== next.Start || next.Nowar || T(next.Time) < T(prev.Time)) return [];
  const alerts = freshEvents(prev, next)
    .filter(e => (e.Kind === 'loss' && /loses an aircraft|taken prisoner|KIA/i.test(e.Text)) || /CSAR/i.test(e.Text))
    .map(e => `${hm(e.T)} ${e.Text}`);
  const oldFlights = new Map((prev.Flights || []).map(f => [f.Id, f]));
  for (const f of next.Flights || []) {
    const old = oldFlights.get(f.Id);
    if (old && f.Side === next.Player && f.Status === 'lost' && old.Status !== 'lost' && !alerts.some(a => a.includes(f.Callsign)))
      alerts.push(`${hm(f.Land || next.Time)} ${f.Callsign} lost`);
  }
  if (next.Downed > (prev.Downed || 0) && !alerts.some(a => /CSAR/i.test(a)))
    alerts.push(`CSAR under way: ${next.Downed} pilot(s) missing`);
  const oldObjects = new Set((prev.Objs || []).map(o => o.Id));
  const routes = (next.Flights || []).filter(f => f.Side === next.Player && f.Route?.length && !/landed|lost|cancelled/.test(f.Status));
  for (const o of next.Objs || []) {
    if (o.Kind !== 'Sam' || o.Side === next.Player || oldObjects.has(o.Id) || o.Health <= 0.3 || o.Range <= 0) continue;
    const f = routes.find(f => onRoute(f, o));
    if (f) alerts.push(`New SAM on route: ${o.Name} – ${f.Callsign}`);
  }
  return alerts;
}

let dlgReturn = null;
export function dlg(h) {
  const d = $('#dlg');
  d.innerHTML = `<div class="card">${h}</div>`;
  d.hidden = false;
  dlgReturn ??= document.activeElement;
  const f = d.querySelector('input, button, select, textarea, [tabindex]:not([tabindex="-1"])');
  (f ?? d).focus?.();
}
export function dlgClose() { $('#dlg').hidden = true; dlgReturn?.focus?.(); dlgReturn = null; }
$('#dlg').addEventListener('keydown', e => {                       // the dialog is modal: Tab stays inside it
  if (e.key !== 'Tab') return;
  const f = [...$('#dlg').querySelectorAll('button, input, select, textarea, [tabindex]:not([tabindex="-1"])')].filter(x => !x.disabled && x.offsetParent);
  if (!f.length) return;
  const first = f[0], last = f[f.length - 1];
  if (e.shiftKey && document.activeElement === first) { last.focus(); e.preventDefault(); }
  else if (!e.shiftKey && document.activeElement === last) { first.focus(); e.preventDefault(); }
});
/// Players: name + code of the host (it stands in the invite link)
export function join() {
  if ($('#dlg [data-jn]')) return;
  const w = who(), code = new URLSearchParams(location.search).get('code') || w.code || '';
  dlg(`<div class="card-h">Join the campaign</div><div class="nc-b"><p>The host runs the war – you claim and plan your own flights.</p><div class="form"><span>Your name</span><span><input data-jn maxlength="16" value="${esc(w.name || '')}" placeholder="callsign"></span><span>Code</span><span><input data-jc maxlength="6" value="${esc(code)}"></span></div></div><div class="nc-f"><span class="grow"></span><button class="go" data-act="joinok">Join</button></div>`);
}

// swap HTML only when it has changed and nobody is clicking or typing right now (otherwise clicks get lost)
export function put(el, h, force) {
  if (!el || el._h === h) return;
  const a = document.activeElement;
  if (!force && (down || (a && el.contains(a) && /INPUT|SELECT|TEXTAREA/.test(a.tagName)))) return;
  el._h = h; el.innerHTML = h;
}

export function load() {
  if (loading) return loading.then(load);                  // already running: fetch fresh afterwards
  loading = (async () => {
    const previous = W;
    try { W = await api('state'); }
    catch { if (!$('#dlg [data-jn]')) toast('No connection – is DcsFront.exe running?'); return; }
    try {
      W.at = performance.now(); if (!W.Nowar) index();
      const alerts = criticalAlerts(previous, W);
      if (alerts.length) { toast(alerts.join(' · '), false); sound.alarm(); }
      const ended = previous?.Mission && !W.Mission;                   // B3: DCS ended the mission without the browser's End button
      if (ended) { st.wins.deb = { ...(st.wins.deb || {}), open: true, min: false }; st.dtab = 'deb'; saveSt(); }
      render();
    }
    catch (e) { console.error(e); toast('Display error: ' + e.message); }    // do not disguise it as "No connection"
  })().finally(() => loading = null);
  return loading;
}

export function index() {
  W.fl = new Map(W.Flights.map(f => [f.Id, f]));
  W.un = new Map(W.Units.map(u => [u.Id, u]));
  W.ob = new Map(W.Objs.map(o => [o.Id, o]));
  W.sq = new Map(W.Sqns.map(q => [q.Id, q]));
  W.pk = new Map(W.Pkgs.map(p => [p.Id, p]));
  W.mine = W.Flights.filter(f => f.Player && own(f) && (!W.You || f.Owner === W.You));                       // multiplayer: all flights of the next mission
  W.pf = W.mine.find(f => f.Id === st.cur && !/landed|lost|cancelled/.test(f.Status)) || W.mine.find(f => !/landed|lost|cancelled/.test(f.Status)) || W.mine[0] || null;
  W.Plan = W.pf && W.Plans[W.pf.Id];
}

export function item(s) {
  if (!s || !W) return null;
  return s.t === 'f' ? W.fl.get(s.id) : s.t === 'u' ? W.un.get(s.id) : s.t === 'o' ? W.ob.get(s.id) : s.t === 'c' ? W.Convoys.find(c => c.Id === s.id) : s.t === 'n' ? S.Nodes[s.id] : null;
}

// Green -> amber -> red for lethality-km route exposure. The palette is refreshed in place on theme changes.
const rgb = c => {
  const m = /^#([\da-f]{6})$/i.exec(c);
  return m ? [parseInt(m[1].slice(0, 2), 16), parseInt(m[1].slice(2, 4), 16), parseInt(m[1].slice(4, 6), 16)] : null;
};
export function riskColor(v) {
  const t = Math.max(0, Math.min(1, v / 20)), a = rgb(PAL.ok), b = rgb(PAL.warn), c = rgb(PAL.red);
  if (!a || !b || !c) return t < .5 ? PAL.ok : PAL.red;
  const [x, y, k] = t < .5 ? [a, b, t * 2] : [b, c, (t - .5) * 2];
  return `rgb(${x.map((n, i) => Math.round(n + (y[i] - n) * k)).join(',')})`;
}

// One in-flight assessment request at a time. The Plan tab and the map/profile both use this entry point,
// so selecting an AI flight gets the same route exposure as the editable player flight.
export function checkFlight(f) {
  if (!f || !W) return;
  const k = f.Id + JSON.stringify(f.Route.map(p => [p.X, p.Z, p.Alt, p.Spd])) + f.Load + W.Time.slice(0, 16);
  if (assess.key === k || assess.busy) return;
  assess.busy = true;
  api('assess?id=' + f.Id).then(l => {
    setAssess({ id: f.Id, key: k, lines: l, busy: false });
    render();
  }).catch(() => { assess.busy = false; });
}
