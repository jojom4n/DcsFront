import { INFO, flyDlg, getSaves, saves, screen, sname } from './ui/menu.js';
import { applyTheme, basemap, center, draw, fit, focus, gridReady, initMap, inv, map, redraw, restoreCam } from './map/map.js';
import { hovPts, resetTerritory } from './map/layers.js';
import { editWp, sendRoute, totIso } from './ui/route-edit.js';
import { $, FT, KT, S, W, WINS, api, assess, deckShip, deckable, dlg, dlgClose, esc, form, getStatic, hm, index, item, join, kprof, lay, load, loading, mapEl, open, pad, put, refreshPalette, rt, ruler, run, saveSel, saveSt, sel, setAssess, setKprof, setSaveSel, setSel, st, store, toast, typ, up } from './state.js';
import { altToggle, checkDlg, crew, invite, noteToggle, ofAdvToggle, ofClear, ofSet, optsToggle, ofToggle } from './ui/frag.js';
import { me } from './ui/kit.js';
import { debAct } from './ui/deb.js';
import { openWin, render, topbar, tplusTxt, togglePanels, wins } from './ui/shell.js';
import { palKey, palOpen } from './ui/palette.js';
import { companion } from './mode.js';
import { renderCompanion } from './ui/companion.js';
import { sound } from './sound.js';
// ---------- Interface state (written by the actions here) ----------
export let evKind = '', tplus = 0, spdOpen = false, atoPlay = true, repOpen = false;
export let newc = { step: 0, set: 'caucasus', side: 'Blue', fog: true, seed: '' };   // the new-campaign wizard

/// A fatal error stays visible (a black screen with no message would be worse): uncaught exceptions + rejections
addEventListener('error', e => { if (e.error) toast('Error: ' + e.error.message + (e.error.stack ? ' · ' + e.error.stack.split('\n')[1].replace(/^\s*at\s+/, '') : ''), false, true); });
addEventListener('unhandledrejection', e => { const r = e.reason, s = r?.stack?.split('\n')[1]?.replace(/^\s*at\s+/, ''); toast('Error: ' + (r?.message || r) + (s ? ' · ' + s : ''), false, true); });

// ---------- Aktionen ----------

export async function flt(x) { setAssess({ id: W.pf.Id, key: '', lines: await api('flight', { Flight: W.pf.Id, ...x }), busy: false }); }

export const setSpeed = v => run(() => api('speed', { Speed: v }));

/// the ship of the start dialog: the one whose deck takes the squadrons the campaign embarks (the Harriers and helicopters go to the Tarawa, the Tomcats to the catapult ship)
function shipFor(id) { return deckShip(S.Setups.find(x => x.Id === id)?.Air) || (S.Supercarrier ? 'CVN_75' : 'Stennis'); }   // '' when the campaign fields nothing for a deck: the usual ship
// The map screen of a page that booted without a campaign: /api/static then carries an empty height-grid frame, so
// boot skips initMap(). If a war appears while that page stays open - started in another tab, or resumed by an
// instance the page did not start - Continue switches to a map screen that was never built: a black page. So build
// the map on the way in, and send a reason back to the menu when none can be built (an older instance upstairs).
async function enterMap() {
  await getStatic();                                                     // the frame of the war that appeared since boot
  if (typeof S.Map !== 'object') return healFail('An older DcsFront instance is still serving this page – close its console window and start DcsFront again');
  if (!gridReady()) return healFail('No campaign on this instance – start a new one or load a save');
  await initMap();                                                       // a throw here is caught by run(): the menu stays, the reason shows
  st.wins = {}; st.screen = 'map'; saveSt(); render();                                 // entering the campaign: every panel starts closed, the rail picks what you need
}
function healFail(msg) { st.screen = 'menu'; saveSt(); getSaves(); toast(msg, false, true); }

export const ACT = {
  play: () => setSpeed(W.Speed ? 0 : st.run),
  spdd: () => { spdOpen = !spdOpen; topbar(); },
  setrun: d => { st.run = +d.v; saveSt(); spdOpen = false; if (W.Speed) setSpeed(st.run); else render(); },
  plus1: () => { spdOpen = false; run(() => api('advance', { Minutes: 60 })); },
  menu: () => { st.screen = 'menu'; saveSt(); spdOpen = false; getSaves(); if (W.Speed && !W.Mission) setSpeed(0); else render(); },
  cont: () => {                                       // war only on the board (no auto-load at startup): load first, then the map
    if (!W.Nowar) { if (map) { st.wins = {}; st.screen = 'map'; saveSt(); render(); } else run(enterMap); return; }   // no map yet: build it (boot had no war to build one from)
    run(async () => { await api('load', { File: W.Save }); st.wins = {}; st.screen = 'map'; saveSt(); location.reload(); });
  },
  save: d => { setSaveSel(+d.i); render(); },
  loadsel: () => dlg(`<div class="card-h">Load campaign?</div><div class="nc-b"><p><b>${esc(sname(saves[saveSel].File))}</b><br><span class="dim">${esc(saves[saveSel].Setup)} · day ${saves[saveSel].Day}</span></p><p>Each campaign has its own save file; the war in memory keeps its own and is not overwritten.</p></div><div class="nc-f"><span class="grow"></span><button data-act="dlgclose">Cancel</button><button class="go" data-act="loadok">Load</button></div>`),
  loadok: () => run(async () => { await api('load', { File: saves[saveSel].File }); st.wins = {}; st.screen = 'map'; saveSt(); location.reload(); }),   // the theatre can change: road net and map reloaded
  delsave: d => {
    const cur = d.cur === '1';
    if (!confirm(cur ? 'Delete the current war? This cannot be undone – no campaign will be running afterwards. You can start a new campaign or load a saved one.' : `Delete ${d.file}? The current war is not affected.`)) return;
    run(async () => { await api('delete', { File: d.file }); if (cur) location.reload(); else getSaves(); });
  },
  rename: () => dlg(`<div class="card-h">Name this campaign?</div><div class="nc-b"><p><input data-cname value="${esc(sname(W.Save))}" style="width:260px"></p><p class="dim">The save file follows the name: <span class="mono">saves\\name.json</span>. Letters, digits and dashes.</p></div><div class="nc-f"><span class="grow"></span><button data-act="dlgclose">Cancel</button><button class="go" data-act="saveas">Name</button></div>`),
  saveas: () => run(async () => { await api('saveas', { Name: $('[data-cname]').value.trim() }); dlgClose(); getSaves(); }),   // a refused name (taken, empty) leaves the dialog open for another try
  newc: () => { newc = { step: 0, set: S.Scen, side: 'Blue', fog: true, seed: '', start: '10:00', cv: shipFor(S.Scen), Air: 100, Ground: 100, Sam: 100, Skill: 0, Supply: 100 }; st.screen = 'new'; render(); },
  ncv: d => { newc.cv = d.v; (newc.sq || []).forEach(q => { if (q.Carrier && !deckable(q.Type, d.v)) q.Carrier = false; }); render(); },   // another ship, another deck: the Harriers stay on the LHA
  nset: d => { newc.set = d.v; newc.sq = null; newc.cv = shipFor(d.v); render(); },
  nsqa: d => { const t = S.Types.find(x => x.Fly).Type; newc.sq.push({ Side: d.v, Type: t, Name: `${typ(t)} Squadron`, N: 8, Base: '', Carrier: false }); render(); },
  nsqc: d => { const q = newc.sq[+d.i]; q.N = Math.min(24, Math.max(1, q.N + +d.v)); render(); },
  nsqd: d => { const q = newc.sq[+d.i]; q.Carrier = !q.Carrier; if (q.Carrier) q.Base = ''; render(); },
  nsqx: d => { newc.sq.splice(+d.i, 1); render(); },
  nside: d => { newc.side = d.v; render(); },
  nfog: () => { newc.fog = !newc.fog; render(); },
  nroll: () => { newc.seed = String(Math.floor(Math.random() * 65535)); render(); },
  nnext: () => { newc.step++; render(); },
  nback: () => { newc.step--; render(); },
  ncancel: () => { st.screen = 'menu'; render(); },
  ngo: () => run(async () => {
    const set = S.Setups.find(x => x.Id === newc.set);
    await api('new', { Setup: newc.set, Side: newc.side, Fog: newc.fog, Seed: newc.seed === '' ? null : +newc.seed, Start: newc.start, Carrier: set?.Cv ? newc.cv : '', Air: newc.Air, Ground: newc.Ground, Sam: newc.Sam, Skill: newc.Skill, Supply: newc.Supply, Sqns: newc.sq });
    st.wins = {}; st.screen = 'map'; saveSt(); location.reload();
  }),
  win: d => openWin(d.id, !st.wins[d.id]?.open),
  reports: () => openWin('ev', true),
  wclose: d => openWin(d.id, false),
  wmin: d => { const w = st.wins[d.id]; w.min = !w.min; saveSt(); render(); },
  layt: () => { st.layOpen = !st.layOpen; saveSt(); render(); },
  entryfrag: () => { st.coachDone = true; saveSt(); openWin('frag', true); render(); },
  entryclose: () => { st.coachDone = true; saveSt(); render(); },
  entrycoach: () => { st.coachDone = true; saveSt(); render(); },
  sinceclose: () => { st.sinceSeen = W.LastSeen?.Time || ''; saveSt(); render(); },
  theme: () => setTheme({ night: 'day', day: 'red', red: 'night' }[document.documentElement.dataset.theme || 'night']),   // the rail button cycles Night → Day → Red-night
  hidepanels: () => { const hidden = togglePanels(); toast(hidden ? 'Panels hidden – press H or the rail button to bring them back' : 'Panels back'); },
  pal: () => palOpen(true),
  ruler: () => { ruler.on = !ruler.on; ruler.a = ruler.b = ruler.h = null; if (map) { if (ruler.on) map.dragPan.disable(); else map.dragPan.enable(); }   // measure mode is click-only: a pan-drag must never eat or reset the measurement
    mapEl.classList.toggle('ruler-on', ruler.on); render(); },
  take: d => { let id = 0; return run(async () => { await api('take', { Flight: +d.id }); id = +d.id; setSel({ t: 'f', id }); st.cur = id; st.ftab = 'plan'; openWin('frag'); }).then(() => { if (id) focus(hovPts('f' + id), true); }); },
  cur: d => { st.cur = +d.id; setSel({ t: 'f', id: +d.id }); index(); st.ftab = 'plan'; openWin('frag'); focus(hovPts('f' + d.id), true); },
  drop: d => run(() => api('drop', { Flight: +d.id })),
  takepkg: d => run(() => api('takepkg', { Pkg: +d.id })),
  tacview: () => run(() => api('tacview', {})),
  invite: () => run(() => api('invite', {})),
  joinok: () => { store('who', { name: $('[data-jn]').value.trim(), code: $('[data-jc]').value.trim() }); location.reload(); },
  dcur: d => { st.dtab = d.id; saveSt(); render(); },
  atozoom: d => { st.atoZoom = Math.max(.5, Math.min(4, (st.atoZoom || 1) + (+d.v || 0) * .25)); saveSt(); render(); },
  tlplay: () => debAct('tlplay'),
  tlall: () => debAct('tlall'),
  ftab: d => { st.ftab = d.v; openWin('frag'); },
  popts: optsToggle,
  palt: d => altToggle(d.v),
  altlens: () => {
    const f = sel?.t === 'f' ? W.fl.get(sel.id) : W.pf, r = f ? rt(f) : [], p = r.find(p => p.Kind === 'target' || p.Kind === 'orbit') || r[Math.floor(r.length / 2)];
    if (!p) return;
    lay.alt = Math.max(0, Math.round((p.Alt - (p.Gnd ?? 0)) / FT / 1000) * 1000); lay.altLens = true; store('lay', lay); render(); redraw();
  },
  altlensoff: () => { lay.altLens = false; store('lay', lay); render(); redraw(); },
  assess: d => dlg(checkDlg(W.pf, +d.i)),
  oclear: ofClear,
  offam: d => ofToggle('fam', d.v),
  ofadv: ofAdvToggle,
  fnote: noteToggle,
  crew: d => run(() => { const f = W.pf, c = [...crew(f)]; c[+d.i] = c[+d.i] === 'P' ? 'K' : 'P'; return api('flight', { Flight: f.Id, Crew: c.join('') }); }),
  crewn: d => run(() => api('flight', { Flight: W.pf.Id, N: W.pf.N + +d.v })),
  mp: d => run(() => api('mp', { Mp: d.v === '1', Flight: W.pf?.Id })),
  perf: d => run(() => api('perf', { Perf: +d.v })),
  offer: d => { let id = 0; return run(async () => { const o = W.Offers[+d.i], r = await api('offer', { Task: o.Task, Kind: o.Kind, Target: o.Id, Sqn: +d.s, Elem: d.e, Core: o.Sqn }); id = r.Id; setSel({ t: 'f', id }); st.cur = id; st.ftab = 'plan'; openWin('frag'); }).then(() => { if (id) focus(hovPts('f' + id), true); }); },
  kitv: d => run(() => api('kit', { Type: W.pf.Type, [d.k]: d.k === 'Ripple' ? d.v === '1' : +d.v })),
  commx: d => run(() => api('kit', { Type: W.pf.Type, Comm: { [d.c]: null } })),
  kitreset: () => run(() => api('kit', { Type: W.pf.Type, Reset: true })),
  ksave: () => run(() => api('kit', { Type: W.pf.Type, Save: $('[data-kname]').value.trim() })),
  kload: () => run(() => api('kit', { Type: W.pf.Type, Load: kprof })),
  kdrop: () => run(() => api('kit', { Type: W.pf.Type, Drop: kprof })),
  fly: () => run(async () => flyDlg(await api('fly', {}))),
  end: () => dlg(`<div class="card-h">End mission?</div><div class="nc-b"><p>${W.MissionLive ? 'Everything DCS has reported so far is applied; the rest is simulated by the campaign again.' : 'The mission has not been started in DCS yet. Your flight will be cancelled.'}</p></div><div class="nc-f"><span class="grow"></span><button data-act="dlgclose">Cancel</button><button class="stop" data-act="endok">End mission</button></div>`),
  endok: () => run(async () => { await api('end', {}); dlgClose(); openWin('deb'); }),
  dlgclose: dlgClose,
  sel: d => { setSel({ t: d.t, id: +d.id }); form.task = ''; form.sqn = ''; const o = item(sel); if (d.t === 'f') focus(hovPts('f' + d.id), true); else if (o) center(o); render(); },
  foc: d => { setSel({ t: 'f', id: +d.id }); focus(hovPts('f' + d.id), true); render(); },   // a frag-order element: the map shows and frames that whole route
  pk: d => {                                                                     // a package in the frag order: open it, and keep its routes in view
    const k = 'p' + d.id; open.has(k) ? open.delete(k) : open.add(k);
    setSel({ t: 'p', id: +d.id }); focus(hovPts(k)); render();
  },
  pq: d => {                                                                     // an offered package: open it, show its target, put its routes in view
    const k = 'q' + d.id; open.has(k) ? open.delete(k) : open.add(k);
    const p = (W.Proposals ?? [])[+d.id];
    if (p && (p.Kind === 'obj' || p.Kind === 'unit')) setSel({ t: p.Kind === 'obj' ? 'o' : 'u', id: p.Id });
    focus(hovPts(k)); render();
  },
  unsel: () => { setSel(null); render(); },
  goto: d => { if (+d.x || +d.z) center({ X: +d.x, Z: +d.z }); },
  zin: () => map?.zoomIn(),
  zout: () => map?.zoomOut(),
  zfit: () => map && fit(),
  pkg: d => run(async () => {
    const r = await api('package', { Kind: d.kind, Target: +d.id, Task: form.task || d.task, Sqn: form.sqn ? +form.sqn : null });
    toast(`Package ${r.Id} created – see ATO`, true);
    openWin('ato');
  }),
  pilots: d => { const id = +d.id; open.has(id) ? open.delete(id) : open.add(id); render(); },
  wpdel: d => { const f = W.pf, r = structuredClone(rt(f)); r.splice(+d.i, 1); sendRoute(f, r); },
  wpadd: d => {                                               // new waypoint mid-leg; altitude/speed taken from the neighbour (not from start or landing)
    const f = W.pf, r = structuredClone(rt(f)), i = +d.i, a = r[i], b = r[i + 1], src = i > 0 ? a : b;
    r.splice(i + 1, 0, { Name: '', Kind: 'nav', X: (a.X + b.X) / 2, Z: (a.Z + b.Z) / 2, Alt: src.Alt, Spd: src.Spd });
    sendRoute(f, r);
  },
  fstart: d => run(() => flt({ Start: d.v })),
  fpart: d => run(() => flt({ Part: +d.v })),
  mvar: d => run(() => flt({ Type: d.v })),
  phase: d => run(() => api('phase', { Phase: +d.v })),
  truce: d => run(() => api('truce', { Accept: !!d.v })),
  newpilot: () => confirm('Retire your pilot? The next DCS sortie starts a new logbook.') && run(() => api('newpilot', {})),
  prio: d => run(() => api('prio', { Task: d.t, V: +d.v })),
  focus: d => run(() => api('prio', { Focus: +d.v })),
  evk: d => { evKind = d.v; render(); },
};

export function setTheme(v) {                                                // Night / Day / Red-night: the tokens drive chrome and canvas
  if (v === 'night') delete document.documentElement.dataset.theme; else document.documentElement.dataset.theme = v;
  store('theme', v);
  refreshPalette(); resetTerritory(); applyTheme(); render();
}

export const CHG = {
  me: v => run(() => api('me', { Name: v })),
  kprof: v => { setKprof(v); },
  of: (v, d, t) => ofSet(d.k, t?.multiple ? [...t.selectedOptions].map(o => o.value) : v),
  theme: v => setTheme(v),
  load: v => run(() => flt({ Load: v })),
  pyl: (v, d) => run(() => flt({ Pyl: { [d.n]: v } })),
  kit: (v, d) => run(() => api('kit', { Type: W.pf.Type, [d.k]: d.s ? v : +v })),
  cmd: (v, d) => { const a = [...W.Plan.Cmds[d.p]]; a[+d.i] = +v; run(() => api('kit', { Type: W.pf.Type, Cmds: { [d.p]: a } })); },
  comm: (v, d) => { const [r, i] = d.c.split('-').map(Number), c = W.Plan.Comm[r - 1][i - 1], x = { F: c.F, N: c.N }; x[d.f] = d.f === 'F' ? +v : v; run(() => api('kit', { Type: W.pf.Type, Comm: { [d.c]: x } })); },
  tot: (v, d, t) => {                                                     // the custom HH:MM field: the engine takes Zulu; an invalid entry snaps back to the current TOT
    const m = /^(\d{1,2}):([0-5]\d)$/.exec(v ?? '');
    if (!m || +m[1] > 23) { toast(`TOT: use HH:MM in Zulu - now ${hm(W.pf?.Tot)}`); if (t) t.value = hm(W.pf?.Tot); return; }
    run(() => flt({ Tot: totIso(v) }));
  },
  wpalt: (v, d) => editWp(+d.i, p => p.Alt = +v * FT + (d.alt === 'msl' ? 0 : p.Gnd ?? 0)),   // the field follows the AGL/MSL toggle; stored as MSL above the ground
  wpspd: (v, d) => editWp(+d.i, p => p.Spd = +v * KT),
  ptask: v => { form.task = v; form.sqn = ''; put($('#info'), '<button class="ib" data-act="unsel" title="Clear selection (Esc)">✕</button>' + INFO[sel.t](item(sel)), true); },
  psqn: v => { form.sqn = v; },
  atoplay: (v, d, t) => { atoPlay = t.checked; render(); },
  nseed: v => { newc.seed = v; },
  nstart: v => { newc.start = v || '10:00'; },
  nsqb: (v, d) => { newc.sq[+d.i].Base = v; render(); },        // another airfield of the map: '' = the opening position looks for one
  nsqt: (v, d) => { const q = newc.sq[+d.i]; if (!q.Name || q.Name === `${typ(q.Type)} Squadron`) q.Name = `${typ(v)} Squadron`; if (q.Carrier && !deckable(v, newc.cv)) q.Carrier = false; q.Type = v; render(); },
  nsqn: (v, d) => { newc.sq[+d.i].Name = v; },
  ndiff: (v, d) => { newc[d.k] = +v; render(); },
};

document.addEventListener('click', e => {
  if (spdOpen && !e.target.closest('.tc')) { spdOpen = false; topbar(); }
  const b = e.target.closest('[data-act]');
  if (b && !b.disabled) { sound.click(); e.stopPropagation(); ACT[b.dataset.act]?.(b.dataset, b); }
});
document.addEventListener('change', e => {
  const t = e.target, c = t.closest('[data-chg]');
  if ('sound' in t.dataset) sound.setEnabled(t.checked);
  if (c) {                                                     // a select keeps focus after picking: drop it, otherwise put() refuses the rebuild (state.js) and the filter lands only on the next click
    if (t.tagName === 'SELECT' || (t.tagName === 'INPUT' && t.type !== 'checkbox')) t.blur();
    CHG[c.dataset.chg]?.(t.value, c.dataset, t); return;
  }
  if (t.dataset.lay) {
    lay[t.dataset.lay] = t.checked; store('lay', lay);
    if (t.dataset.lay === 'terr' && map) map.setLayoutProperty('terr-fill', 'visibility', t.checked ? 'visible' : 'none');
    if (t.dataset.lay === 'borders' && map) for (const id of ['borders-case', 'borders']) if (map.getLayer(id)) map.setLayoutProperty(id, 'visibility', t.checked ? 'visible' : 'none');
    redraw();
  }
  if ('bm' in t.dataset) { lay.bm = t.value; store('lay', lay); basemap(); }
});
document.addEventListener('keydown', e => {                             // the HH:MM field: the arrows adjust the minutes and commit like a change - the native time spinner follows the OS locale
  if ((e.key !== 'ArrowUp' && e.key !== 'ArrowDown') || !e.target.matches?.('input.hm') || !W.pf) return;
  e.preventDefault();
  const m = /^(\d{1,2}):(\d{2})$/.exec(e.target.value);
  const [h, mm] = m ? [+m[1], +m[2]] : W.pf.Tot.slice(11, 16).split(':').map(Number);
  const v = (h * 60 + mm + (e.key === 'ArrowUp' ? 1 : -1) * (e.shiftKey ? 1 : 5) + 1440) % 1440;
  e.target.value = `${pad(Math.floor(v / 60))}:${pad(v % 60)}`;
  CHG.tot(e.target.value, {}, e.target);
});
document.addEventListener('input', e => {
  if (e.target.dataset.k === 'q' && e.target.dataset.chg === 'of') {        // live search: hide rows, the list is rebuilt when the dialog closes
    const q = e.target.value.toLowerCase();
    for (const tr of e.target.closest('.row').nextElementSibling?.querySelectorAll('tr[data-q]') ?? []) tr.hidden = !tr.dataset.q.includes(q);
    return;
  }
  const r = e.target.dataset.rng;
  if (!r) return;
  if (r === 'alt') { lay.alt = +e.target.value; lay.altLens = false; store('lay', lay); $('#map-chip').hidden = true; } else tplus = +e.target.value;
  const v = e.target.nextElementSibling;
  if (v) v.textContent = r === 'alt' ? Math.round(lay.alt / 1000) + 'k ft' : tplusTxt();
  redraw();
});
document.addEventListener('toggle', e => { if (e.target.dataset?.tog === 'rep') repOpen = e.target.open; }, true);
addEventListener('keydown', e => {
  const a = document.activeElement;
  if (a && (/SELECT|TEXTAREA/.test(a.tagName) || (a.tagName === 'INPUT' && !['checkbox', 'range'].includes(a.type)))) return;
  if (palKey(e)) return;
  if (e.key === 'Escape') { if (!$('#dlg').hidden) dlgClose(); else { if (ruler.on && (ruler.a || ruler.b)) { ruler.a = ruler.b = ruler.h = null; redraw(); return; } restoreCam(); setSel(null); render(); } return; }
  if (st.screen !== 'map' || !W) return;
  const w = Object.entries(WINS).find(([, [, k]]) => k === e.key);
  if (w) { openWin(w[0], !st.wins[w[0]]?.open); return; }
  if (e.key === ' ' && !W.Mission && !W.You) { e.preventDefault(); ACT.play(); }
  if (e.key === 'e' || e.key === 'E') ACT.layt();
  if (e.key === 'r' || e.key === 'R') ACT.ruler();
  if (e.key === 'h' || e.key === 'H') ACT.hidepanels();
});

mapEl.addEventListener('mousedown', e => {   // middle click: open/start, fix the end, close once the measurement is complete
  if (e.button !== 1) return;
  e.preventDefault();
  if (!map) return;
  const b = mapEl.getBoundingClientRect(), p = inv(e.clientX - b.left, e.clientY - b.top);
  if (!ruler.on) {                              // open and start from this point
    ACT.ruler();
    ruler.a = p; ruler.b = null; ruler.h = p;
    render();
    return;
  }
  if (!ruler.a) {                               // opened with R: the first middle click starts the line
    ruler.a = p; ruler.b = null; ruler.h = p;
    render();
    return;
  }
  if (!ruler.b) {                               // second middle click fixes the end; the measurement stays visible
    ruler.b = p; ruler.h = p;
    redraw();
    return;
  }
  ACT.ruler();                                  // a further middle click closes a complete measurement
});

// ---------- Boot ----------
// The catalogue comes first: without S there is no height-grid frame, and MapLibre would crash on degenerate bounds.
async function init() {
  if (companion) document.body.classList.add('companion');
  lay.bm = 'sat';                                            // the map opens on Satellite by default; a switch is a session choice, not a remembered one
  localStorage.removeItem('dcsfront.of');                                     // the tasking filters went session-only: an old key must not resurrect them
  const webgl2 = !!document.createElement('canvas').getContext('webgl2');
  if (!webgl2) toast('WebGL2 not available – the basemap will not display', false, true);
  await getStatic();
  $('#toast').hidden = true;
  if (companion) {
    const refresh = async () => { await load(); renderCompanion(); };
    await refresh();
    setInterval(() => loading || document.hidden || refresh(), 1000);
    return;
  }
  const oldServer = typeof S.Map !== 'object';                       // older instance (before MapLibre): no TM parameters
  if (oldServer) toast('An older DcsFront instance is still running and serves this page – close its console window and start DcsFront again', false, true);
  const theater = !oldServer && gridReady();                                               // without a campaign /api/static returns an empty height-grid frame: MapLibre would crash on degenerate bounds in the camera matrix - no war, no map, the menu fills the screen
  if (webgl2 && theater) await initMap();
  if (st.screen === 'map' && !map) { st.screen = 'menu'; saveSt(); }                      // restored onto a map screen this instance cannot show: the menu holds the Continue that builds it
  await load();
  if (st.screen === 'menu') getSaves();
  setInterval(() => loading || document.hidden || load(), 1000);
  (function tick(ts) { if (W?.Rate && !document.hidden && ts - (tick.t || 0) > 33) { tick.t = ts; draw(); } requestAnimationFrame(tick); })(0);   // clock running: map at ~30 fps
}
init();
