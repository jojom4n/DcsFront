import { rehover } from './../map/layers.js';
import { actionFit, BMN, map, padBox, redraw, setPad } from './../map/map.js';
import { spdOpen, tplus } from './../main.js';
import { info, screen, sname } from './menu.js';
import { ato } from './ato.js';
import { log } from './log.js';
import { fstat, me, playable } from './kit.js';
import { sqn } from './sqn.js';
import { deb } from './deb.js';
import { ev } from './ev.js';
import { frag } from './frag.js';
import { renderProfile } from './profile.js';
import { pilot } from './pilot.js';
import { sit } from './sit.js';
import { $, PAL, S, T, UP, W, WINS, day, esc, hm, iso, lay, mapEntered, now, open, own, put, ruler, saveSt, setMapEntered, st } from './../state.js';
import { sinceLastSortie } from './since.js';
import { companion } from './../mode.js';
import { sound } from './../sound.js';
// Layout: situation wall left, tasking console right, the support windows in a

let actWin = null;                                                   // the window the player last worked in: its corner frame turns gold like :focus-within
document.addEventListener('pointerdown', e => {                      // a clicked table row is not focusable, so selection alone would never light the frame
  const w = e.target.closest?.('.win');
  if (!w || w.dataset.win === actWin) return;
  actWin = w.dataset.win;
  for (const x of document.querySelectorAll('.win.act')) x.classList.remove('act');
  w.classList.add('act');
});
const THEME_IC = {   // the rail button wears the icon of the theme it is in
  night: '<path d="M13.8 10.6A5.8 5.8 0 1 1 7.4 3.2a4.6 4.6 0 0 0 6.4 7.4z"/>',   // crescent moon
  day: '<circle cx="9" cy="9" r="3.4"/><path d="M9 1.8v2M9 14.2v2M1.8 9h2M14.2 9h2M3.9 3.9l1.4 1.4M12.7 12.7l1.4 1.4M3.9 14.1l1.4-1.4M12.7 5.3l1.4-1.4"/>',   // sun
  red: '<circle cx="9" cy="9" r="5.6"/><path d="M12.9 5.1a5.6 5.6 0 0 0-7.8 7.8"/>',   // blood moon: eclipsed disc
};
const THL = { night: 'Night', day: 'Day', red: 'Red' }, THN = { night: 'Day', day: 'Red-night', red: 'Night' };
let panelsHidden = false;   // H: panels are hidden, not closed - every open window keeps its state
export function togglePanels() { panelsHidden = !panelsHidden; render(); return panelsHidden; }

/// B1: the card a new campaign opens with. The front alone told the player nothing; this gives one status
/// line, the primary action and the three steps to the first Fly. Any dismissal persists, so it never nags.
function entryCard() {
  const offers = W.Mission ? [] : (W.Proposals ?? []);
  const fly = offers.filter(p => p.El.some(playable)).length;
  const d = Math.max(1, Math.floor((now() - T(W.Start)) / 864e5) + 1);
  const status = W.Mission
    ? 'Mission in the air — the war goes on without you. End the mission to debrief it.'
    : `Day ${d} · ${offers.length} ${offers.length === 1 ? 'package' : 'packages'} offered · your wing can fly ${fly}`;
  const steps = W.Mission ? '' : '<ol class="entry-steps">'
    + '<li><b>Open the Frag order</b> — the packages your wing can fly, grouped by target.</li>'
    + '<li><b>Take a seat and plan</b> — pick a package, set its start time and loadout.</li>'
    + '<li><b>Fly</b> — generate the mission and launch into DCS.</li></ol>'
    + '<div class="btnrow"><button class="pri" data-act="entryfrag">Open Frag order</button>'
    + '<button class="entry-skip" data-act="entrycoach">Don\'t show this again</button></div>';
  return '<div class="entry-h"><span>Quick start</span><span class="grow"></span>'
    + '<button class="ib entry-x" data-act="entryclose" title="Dismiss" aria-label="Dismiss">×</button></div>'
    + `<div class="entry-status">${esc(status)}</div>` + steps;
}
export function render() {
  if (companion) return;
  if (!W) return;
  if (W.Nowar && st.screen !== 'new') st.screen = 'menu';                   // no campaign: main menu, only the wizard stays open
  else if (W.You) st.screen = 'map';                                        // player: no main menu
  const onMap = st.screen === 'map';
  if (onMap && !mapEntered) { setMapEntered(true); if (map) actionFit(); }   // entering the map frames the front, not the sea the terrain box also holds
  if (!onMap) setMapEntered(false);
  screen();
  for (const s of ['#top', '#rail', '#wins', '#tick']) $(s).style.display = onMap ? '' : 'none';
  if (onMap) { topbar(); ticker(); dock(); layers(); wins(); } else $('#layers').hidden = true;
  info();
  if (onMap) { $('#info').style.display = ''; if (panelsHidden) { $('#wins').style.display = 'none'; $('#layers').hidden = true; $('#info').style.display = 'none'; } }   // H: hidden, not closed
  $('#over').hidden = !(W.Over || W.Truce) || !onMap;
  $('#over').innerHTML = W.Over ? esc(W.Over) : W.Truce ? `${esc(W.Truce)} <button data-act="truce" data-v="1">Accept</button> <button data-act="truce" data-v="">Reject</button>` : '';
  const mapChip = $('#map-chip');
  mapChip.hidden = !(onMap && lay.altLens);
  mapChip.innerHTML = mapChip.hidden ? '' : `<span>ALT ${Math.round(lay.alt / 1000)}k AGL</span><button data-act="altlensoff" title="Hide altitude lens chip">×</button>`;
  const entryEl = $('#entry');                                          // B1: the new campaign's entry card, until dismissed
  const showEntry = onMap && mapEntered && !st.coachDone && !W.Nowar;
  entryEl.hidden = !showEntry;
  entryEl.innerHTML = showEntry ? entryCard() : '';
  const sinceEl = $('#since');                                          // B2: one summary per saved pre-sortie snapshot
  const showSince = onMap && !W.Mission && W.LastSeen && st.sinceSeen !== W.LastSeen.Time && !st.wins.deb?.open;
  sinceEl.hidden = !showSince;
  sinceEl.innerHTML = showSince ? sinceLastSortie() + '<button class="ib since-x" data-act="sinceclose" title="Dismiss this summary" aria-label="Dismiss since-last-sortie summary">×</button>' : '';
  const profile = $('#route-profile');
  if (onMap) {
    const [, pr, , pl] = padBox();
    profile.style.left = `${64 + pl + 12}px`;
    profile.style.right = `${pr + 12}px`;
    const mapBox = $('#map').getBoundingClientRect(), drawer = $('#dock-B'), drawerBox = drawer.getBoundingClientRect();
    const drawerGap = !drawer.hidden && drawerBox.height >= 40 ? mapBox.bottom - drawerBox.top : 0;
    profile.style.bottom = `${Math.max(8, drawerGap + 8)}px`;
    renderProfile();
  } else profile.hidden = true;
  setPad();                                                 // the map is centred in what the panels leave free: they change with every render
  rehover();                                                // and the row under the pointer was rebuilt with them
  redraw();
}

/// The readiness bar: everything the commander checks without opening a window -
/// operation, war time, clock, phase, weather, alerts, your own flight.
export function topbar() {
  const d = Math.floor((now() - T(W.Start)) / 864e5) + 1, dn = new Date(now()).getUTCHours(), run = W.Speed || st.run;
  const p = W.pf && !/landed|lost|cancelled/.test(W.pf.Status) ? W.pf : null;
  let right = '';
  if (W.Mission) { const pf = W.pf && !/landed|lost|cancelled/.test(W.pf.Status) ? W.pf : null; let up = '';
    if (pf) { const el = Math.max(0, Math.round((now() - T(pf.Takeoff)) / 60e3)), [, , det] = fstat(pf);
      up = `<div class="pf" title="In flight · ${esc(pf.Task)}"><span class="lbl">In flight</span><b class="mono">${esc(pf.Callsign)}</b><span class="cd mono">T+${Math.floor(el / 60)}:${pad2(el % 60)} · ${esc(det)}</span></div>`; }
    right = `<div class="stat live ${W.MissionLive ? 'ok' : 'warn'}" title="${esc(W.MissionFile)}"><i></i>${W.MissionLive ? 'DCS mission running' : 'Mission ready – open in DCS'}</div>${up}<button class="danger" data-act="end" ${W.You ? 'hidden' : ''}>End mission</button>`; }
  else if (p) {
    const dt = Math.round((T(p.Takeoff) - now()) / 60e3);
    right = `<div class="pf" data-act="myflt" style="cursor:pointer" title="Open planning · Takeoff ${hm(p.Takeoff)} · TOT ${hm(p.Tot)} · ${esc(p.Task)}"><span class="lbl">Your flight</span><b class="mono">${esc(p.Callsign)}</b><span class="cd mono">${dt > 0 ? `T−${Math.floor(dt / 60)}:${pad2(dt % 60)}` : esc(p.Status)}</span></div><button class="pri" data-act="fly" ${p.Status !== 'planned' ? 'disabled' : ''} ${W.You ? 'hidden' : ''}>Fly</button>`;
  }
  const dd = spdOpen && !W.Mission ? `<div class="dd">${S.Speeds.filter(v => v).map(v => `<button data-act="setrun" data-v="${v}" class="${v === run ? 'sel' : ''}"><span class="mono">${v}×</span>${v === 1 ? '<span class="dim">real time</span>' : ''}</button>`).join('')}<span class="ddsep"></span><button data-act="plus1"><span class="mono">+1 h</span><span class="dim">skip ahead</span></button></div>` : '';

  // readiness chips: phase, weather, the alerts that mean "act now"
  const x = W.Wx, ph = W.Cmd.Set ? W.Cmd.Set : W.Cmd.Phase;
  const hold = (x.Cloud > 0.85 && x.Base < 900) || x.Vis < 5000;   // the gate of MissionPlan.Offensive - the chip must never claim a hold the engine does not apply
  const front = hold
    ? `<span class="alert" title="Rain and low cloud over the battle area: no new strike packages while it stays; CAP, tankers, AWACS and airlift keep flying and packages already in the air fly to completion.${x.FrontKmh > 0 ? ` The front moves east at ${Math.round(x.FrontKmh)} km/h and the weather clears behind it.` : ''}"><i></i>weather hold</span>`
    : x.FrontKm > 40 && x.FrontKmh ? `<span class="alert" title="Weather front ${Math.round(x.FrontKm)} km west of the battle area, moving east at ${Math.round(x.FrontKmh)} km/h: it reaches the front line in ~${Math.round(x.FrontKm / x.FrontKmh)} h and brings rain, low cloud and wind for ~${Math.round(120 / x.FrontKmh)} h until it passes"><i></i>front in ~${Math.round(x.FrontKm / x.FrontKmh)} h</span>` : '';
  const rd = `<div class="rd">
    <button class="pill" data-act="win" data-id="sit" title="Air campaign phase – Situation window"><b>${ph}</b>${esc(S.Phases[W.Cmd.Phase])}${W.Cmd.Set ? ' locked' : ''}</button>
    <span class="wx" title="cloud base · wind · pressure"><b>${Math.round(x.Cloud * 100)}%</b> cloud · <b>${String(Math.round(x.WindDir) % 360).padStart(3, '0')}°/${Math.round(x.Wind / 0.514444)} kt</b></span>
    ${W.Downed ? `<span class="alert" title="${W.Downed} pilot(s) missing - CSAR under way"><i></i>CSAR</span>` : ''}${front}
  </div>`;
  put($('#top'), `<div class="op">${esc(S.MapName)}<small>${esc(W.Player)} · fog ${W.Fog ? 'on' : 'off'}${W.Save ? ` · ${esc(sname(W.Save))}` : ''}</small></div>
    <div class="clk" title="War time (Zulu)"><b class="mono">${hm(W.Time)}<small>Z</small></b><span>${day(W.Time)} · day ${d} ${dn >= 7 && dn < 19 ? '☀' : '☾'}</span></div>
    <div class="tc" ${W.You ? 'hidden' : ''}><span class="cst ${W.Mission ? '' : W.Speed ? 'run' : 'pause'}">${W.Mission ? 'DCS' : W.Speed ? `RUN ${run}×` : 'PAUSED'}</span><button class="ib2 ${W.Speed && !W.Mission ? 'on' : ''}" data-act="play" ${W.Mission ? 'disabled' : ''} title="${W.Speed ? 'Pause' : 'Run'} clock (Space)">${W.Speed && !W.Mission ? '❚❚' : '▶'}</button><button class="spd mono" data-act="spdd" ${W.Mission ? 'disabled' : ''} title="Time compression">${W.Mission ? 'DCS' : run + '×'} <span>▾</span></button>${dd}</div>
    <span class="grow"></span>${rd}${right}<button class="ib2" data-act="pal" title="Find a window, place, ship, flight or package (Ctrl+K)">⌕</button><button class="ib2" data-act="menu" title="Main menu" ${W.You ? 'hidden' : ''}>☰</button>`);
}
export const pad2 = n => String(n).padStart(2, '0');
export const tplusTxt = () => tplus ? `+${tplus} min · ${hm(iso(now() + tplus * 60e3))}` : 'now';

/// The despatch ticker: the last reports scroll under the bar - the war writes itself.
function ticker() {
  const el = $('#tick');
  const ev = (W.Events || []).slice(-7).reverse();
  const news = (W.News || []).slice(-2).map(l => l.split('|')).map(n => `FLD ${hm(n[0])} ${n[1]}`);
  const line = [...news, ...ev.map(e => `${hm(e.T)} ${esc(e.Text)}`)].map(s => `<b>◈</b>${s}`).join('<span style="opacity:.4"> ◆ </span>');
  if (!line) { el.hidden = true; el._h = ''; return; }
  el.hidden = false;
  put(el, `<div class="mq" style="animation-duration:${Math.max(18, line.length * .42)}s"><span>${line}</span><span>${line}</span></div>`);
}

export function dock() {
  const p = W.pf, dot = { frag: p && p.Status === 'planned', deb: W.Debrief.length && !st.wins.deb?.open };
  const th = document.documentElement.dataset.theme || 'night';
  put($('#rail'), Object.entries(WINS).map(([id, [t, k, s, ic]]) => `<button data-act="win" data-id="${id}" class="${st.wins[id]?.open ? 'on' : ''}" title="${t} (key ${k})"><svg class="ic" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ic}</svg><span class="t">${s}</span><span class="k">${k}</span>${dot[id] ? '<i class="dot"></i>' : ''}</button>`).join('')
    + `<span class="grow"></span><button data-act="layt" class="${st.layOpen ? 'on' : ''}" title="Layers (key E)"><svg class="ic" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9 2.8l6.2 3.4L9 9.6 2.8 6.2z"/><path d="M2.8 9.2L9 12.6l6.2-3.4"/></svg><span class="t">Layers</span><span class="k">E</span></button>`
    + `<span class="rsep"></span><button data-act="hidepanels" class="z${panelsHidden ? ' on' : ''}" title="${panelsHidden ? 'Show all panels' : 'Hide all panels'} (key H)"><svg width="14" height="14" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round" style="display:block" aria-hidden="true">${panelsHidden ? '<rect x="3" y="4" width="12" height="10" rx="1"/><path d="M3 8h12M3 3l12 12"/>' : '<rect x="3" y="4" width="12" height="10" rx="1"/><path d="M3 8h12"/>'}</svg><span class="k">H</span></button>`
    + `<button data-act="ruler" class="z${ruler.on ? ' on' : ''}" title="Ruler (key R, or middle click) – click two points: bearing (°) and nautical miles"><svg width="14" height="14" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" aria-hidden="true" style="display:block"><path d="M2.5 15.5 L15.5 2.5 M6.5 11.5 l2 2 M9.5 8.5 l2 2 M12.5 5.5 l2 2"/></svg><span class="k">R</span></button>`
    + `<button data-act="theme" class="z" title="Theme: ${THL[th]} – click for ${THN[th]}"><svg width="14" height="14" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round" style="display:block" aria-hidden="true">${THEME_IC[th]}</svg></button><button data-act="zin" title="Zoom in" class="z">+</button><button data-act="zout" title="Zoom out" class="z">−</button><button data-act="zfit" title="Whole front" class="z">⌂</button>`);
}

export function layers() {
  const el = $('#layers');
  el.hidden = !st.layOpen;
  if (!st.layOpen) return;
  const cb = (k, t, tip = '') => `<label title="${tip}"><input type="checkbox" data-lay="${k}" ${lay[k] ? 'checked' : ''}> ${t}</label>`;
  const sw = s => `<svg width="18" height="14" viewBox="0 0 18 14">${s}</svg>`;
  put(el, `<div class="lh"><span>Layers</span><span class="grow"></span><button class="ib" data-act="layt" title="Close">×</button></div><div class="lb">
    <h4>Chart</h4><label title="Interface theme: Night, Day or Red-night - the canvas palette follows the tokens">Theme <select data-chg="theme">${[['night', 'Night'], ['day', 'Day'], ['red', 'Red-night']].map(([v, n]) => `<option value="${v}"${(document.documentElement.dataset.theme || 'night') === v ? ' selected' : ''}>${n}</option>`).join('')}</select></label><label title="Satellite uses Esri tiles online; DCS and Relief are rendered locally from the height grid">Basemap <select data-bm>${Object.entries(BMN).filter(([v]) => S.Tiles.img || v !== 'game').map(([v, n]) => `<option value="${v}"${lay.bm === v ? ' selected' : ''}>${n}</option>`).join('')}</select></label>${cb('terr', 'Territory and front')}${cb('borders', 'Borders', 'Internationally recognized country borders (Natural Earth)')}${cb('country', 'Country names', 'Name of every state (Natural Earth)')}${cb('towns', 'Towns')}${cb('roads', 'Roads and passes')}${cb('rail', 'Railways')}
    ${cb('hoverFrames', 'Hover frames route', 'Moving the pointer over a flight frames its whole route on the map; off, hovering only highlights it and the camera stays put')}
    <h4>Interface</h4><label title="Optional action clicks and critical alarm tones; off by default"><input type="checkbox" data-sound ${sound.enabled ? 'checked' : ''}> Sound cues</label>
    <h4>Contacts</h4>${cb('units', 'Ground units')}${cb('objs', 'Targets')}${cb('conv', 'Convoys, trains, freighters')}${cb('supply', 'Supply lines', 'Unit → depot (colour = supply level), convoy routes')}${cb('air', 'Flights')}
    <label title="Own flights as planned at now + x">Plan peek <input type="range" data-rng="tplus" min="0" max="240" step="5" value="${tplus}"><span class="v">${tplusTxt()}</span></label>
    <h4>Air defence</h4>${cb('threats', 'SAM engagement rings')}${cb('radar', 'Radar cover', 'EW radars out to the radar horizon, altitude AGL')}
    <label>Fly altitude AGL <input type="range" data-rng="alt" min="0" max="40000" step="1000" value="${lay.alt}"><span class="v">${Math.round(lay.alt / 1000)}k ft</span></label>
    <div class="legend">
      ${sw(`<rect x="1" y="2" width="16" height="10" fill="${PAL.Blue}" stroke="${PAL.sym}"/>`)}<span>friendly unit</span>
      ${sw(`<path d="M9,1L16,7L9,13L2,7Z" fill="${PAL.Red}" stroke="${PAL.sym}"/>`)}<span>enemy</span>
      ${sw(`<circle cx="9" cy="7" r="5" fill="${PAL.None}" stroke="${PAL.sym}"/>`)}<span>airbase</span>
      ${sw(`<path d="M9,2L15,12H3Z" fill="${PAL.None}" stroke="${PAL.sym}"/>`)}<span>SAM site</span>
      ${sw(`<rect x="4" y="2" width="10" height="10" fill="${PAL.None}" stroke="${PAL.sym}"/>`)}<span>depot</span>
      ${sw(`<rect x="2" y="5" width="14" height="4" fill="${PAL.None}" stroke="${PAL.sym}"/>`)}<span>bridge</span>
      ${sw(`<rect x="0" y="4" width="18" height="6" fill="${PAL.None}" stroke="${PAL.sym}"/><path d="M6,4V10M12,4V10" stroke="${PAL.sym}"/>`)}<span>freight train</span>
      ${sw(`<path d="M0,6H18L15,12H3Z" fill="${PAL.None}" stroke="${PAL.sym}"/>`)}<span>freighter</span>
      ${sw(`<path d="M1,7H17" stroke="${PAL.front}" stroke-width="2.5"/>`)}<span>front line</span>
      ${sw(`<path d="M4,2L14,12M14,2L4,12" stroke="${PAL.front}" stroke-width="2.5"/>`)}<span>hot spot</span>
    </div>
    <p class="note">Wheel = zoom · drag = pan · click = select. Own planned flight: drag waypoints, Alt+click on the route = insert, right-click = delete.</p></div>`);
}

// ---------- Windows: wall left, console right, drawer below ----------
export const DOCK = { sit: 'L', ev: 'L', frag: 'R' };
export const RENDER = { sit, ev, ato, log, sqn, frag, deb, pilot };
export const BTM = ['ato', 'log', 'sqn', 'deb', 'pilot'];                 // the tabbed drawer along the bottom edge
export const winState = id => st.wins[id] || (st.wins[id] = { open: false });
export function openWin(id, on = true) {
  const w = winState(id); w.open = on; if (on) w.min = false;
  if (on && BTM.includes(id)) st.dtab = id;                               // the drawer shows the window you asked for
  saveSt(); render();
}

let drawerResize = null;
const drawerMax = () => Math.max(160, Math.min(520, innerHeight * .6));
function syncDrawerDb() {
  const b = $('#dock-B');
  if (b && !b.hidden) document.documentElement.style.setProperty('--db', (b.getBoundingClientRect().height + 8) + 'px');
}
document.addEventListener('pointerdown', e => {
  const h = e.target.closest?.('.dresize');
  if (!h) return;
  const b = $('#dock-B'), body = b?.querySelector('.dbody');
  if (!b || b.hidden || !body) return;
  e.preventDefault(); e.stopPropagation();
  drawerResize = { id: st.dtab, y: e.clientY, height: body.getBoundingClientRect().height };
  h.setPointerCapture?.(e.pointerId);
});
addEventListener('pointermove', e => {
  if (!drawerResize) return;
  const b = $('#dock-B'), body = b?.querySelector('.dbody');
  if (!b || b.hidden || !body || st.dtab !== drawerResize.id) { drawerResize = null; return; }
  const max = drawerMax(), height = Math.max(80, Math.min(max, drawerResize.height + drawerResize.y - e.clientY));
  drawerResize.height = height;
  body.style.setProperty('--h', height + 'px');
  body.style.setProperty('--max-h', max + 'px');
  syncDrawerDb(); setPad();
});
function endDrawerResize() {
  if (!drawerResize) return;
  const { id, height } = drawerResize; drawerResize = null;
  winState(id).h = Math.round(height);
  saveSt(); render();
}
addEventListener('pointerup', endDrawerResize);
addEventListener('pointercancel', endDrawerResize);

export function wins() {
  const box = $('#wins');
  if (!box.children.length) box.innerHTML = '<div class="dock" id="dock-L" role="complementary" aria-label="Situation and reports"></div><div class="dock" id="dock-R" role="complementary" aria-label="Tasking console"></div><div id="dock-B" role="region" aria-label="Support windows" hidden><div class="dtabs" role="tablist" aria-label="Support windows"></div><div class="dbody" role="tabpanel"></div><div class="dresize" role="separator" aria-label="Resize drawer" title="Drag to resize drawer"></div></div>';
  for (const [id, [t, key]] of Object.entries(WINS)) {
    if (BTM.includes(id)) continue;
    const w = winState(id);
    let el = document.getElementById('w-' + id);
    if (!w.open) { el?.remove(); continue; }
    if (!el) {
      el = document.createElement('section'); el.id = 'w-' + id; el.className = 'win'; el.dataset.win = id;
      el.setAttribute('role', 'region'); el.setAttribute('aria-label', t);
      el.innerHTML = `<header class="win-h"><b class="ttl">${t}</b><span class="sub"></span><span class="grow"></span><button type="button" class="ib" data-act="wmin" data-id="${id}" title="Collapse" aria-label="Collapse ${t}">–</button><button type="button" class="ib" data-act="wclose" data-id="${id}" title="Close (key ${key})" aria-label="Close ${t}">×</button></header><div class="win-b"></div>`;
      $('#dock-' + (DOCK[id] || 'L')).append(el);
    }
  el.classList.toggle('min', !!w.min);
  el.classList.toggle('act', actWin === id);
    put(el.querySelector('.sub'), SUB[id]());
    if (!w.min) put(el.querySelector('.win-b'), RENDER[id]());
  }
  // the drawer: tabs for every open support window, one body
  const b = $('#dock-B'), openB = BTM.filter(id => winState(id).open);
  if (!openB.length) { b.hidden = true; b._h = ''; drawerResize = null; document.documentElement.style.setProperty('--db', '0px'); return; }
  b.hidden = false;
  if (!openB.includes(st.dtab)) st.dtab = openB[0];
  const cur = st.dtab, [t, key] = WINS[cur];
  put(b.querySelector('.dtabs'), openB.map(id => `<span class="dtabg"><button type="button" role="tab" class="dtab ${id === cur ? 'on' : ''}" data-act="dcur" data-id="${id}" id="dtab-${id}" aria-selected="${id === cur}" aria-controls="drawer-body"><span class="k">${WINS[id][1]}</span>${WINS[id][2]}</button><button type="button" class="ib" data-act="wclose" data-id="${id}" title="Close (key ${WINS[id][1]})" aria-label="Close ${WINS[id][0]}">×</button></span>`).join('')
    + `<span class="sub">${SUB[cur]()}</span><span class="grow"></span><span class="dhint">key ${key} · ${esc(t)}</span>`);
  const body = b.querySelector('.dbody'), same = body.dataset.win === cur;
  body.id = 'drawer-body';
  body.setAttribute('aria-labelledby', 'dtab-' + cur);
  const oldRoll = same ? body.querySelector('.asroll') : null, sx = oldRoll?.scrollLeft || 0, sy = same ? body.scrollTop : 0;
  body.dataset.win = cur;
  put(body, RENDER[cur]());
  const roll = body.querySelector('.asroll');
  if (roll && same) roll.scrollLeft = sx;
  if (same) body.scrollTop = sy;
  const max = drawerMax(), manual = Number(winState(cur).h) || 0;
  body.style.setProperty('--h', manual ? Math.max(80, Math.min(max, manual)) + 'px' : 'auto');
  body.style.setProperty('--max-h', max + 'px');
  syncDrawerDb();
}

export const SUB = {
  sit: () => `Phase ${W.Cmd.Phase} · ${esc(S.Phases[W.Cmd.Phase])}`,
  ato: () => `${W.Flights.filter(f => own(f) && f.Status === 'planned').length} planned · ${W.Flights.filter(f => own(f) && UP.includes(f.Status)).length} airborne`,
  frag: () => { const n = W.Pkgs.filter(p => T(p.Tot) > now() && W.Flights.some(f => f.Pkg === p.Id && !/landed|lost|cancelled/.test(f.Status))).length; return `${n} packages ordered · ${(W.Proposals ?? []).length} packages offered`; },
  log: () => `${W.Convoys.filter(own).length} transports en route`,
  sqn: () => `${W.Sqns.filter(own).reduce((a, q) => a + q.Ac, 0)} aircraft ready`,
  ev: () => `${W.Events.length} reports`,
  deb: () => W.Debrief.length ? 'last DCS mission' : 'no mission yet',
  pilot: () => { const c = me(); return c ? `${esc(c.Rank)} ${esc(c.Name)} · ${esc(c.Status)}` : 'no pilot yet'; },
};
