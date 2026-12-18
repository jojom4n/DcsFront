import { info, screen } from './forms.js';
import { flights, rehover } from './../map/layers.js';
import { atoPlay, evKind, spdOpen, tplus } from './../main.js';
import { actionFit, BMN, map, redraw, setPad } from './../map/map.js';
import { $, C, COL, FT, KIND, KT, S, SKILL, T, TASKC, UP, W, WINS, ago, api, assess, bar, baseName, chip, day, dtg, editable, esc, fname, hm, hostOnly, iso, join, kprof, kv, lay, mapEntered, now, open, own, pad, pct, put, ruler, rt, saveSt, sel, setAssess, setKprof, setMapEntered, st, typ, wpk } from './../state.js';
// ---------- Top bar, rail, layers ----------

export function render() {
  if (!W) return;
  if (W.Nowar && st.screen !== 'new') st.screen = 'menu';                   // no campaign: main menu, only the wizard stays open
  else if (W.You) st.screen = 'map';                                        // player: no main menu
  const onMap = st.screen === 'map';
  if (onMap && !mapEntered) { setMapEntered(true); if (map) actionFit(); }   // entering the map frames the front, not the sea the terrain box also holds
  if (!onMap) setMapEntered(false);
  screen();
  for (const s of ['#top', '#rail', '#wins']) $(s).style.display = onMap ? '' : 'none';
  if (onMap) { topbar(); dock(); layers(); wins(); } else $('#layers').hidden = true;
  info();
  $('#over').hidden = !(W.Over || W.Truce) || !onMap;
  $('#over').innerHTML = W.Over ? esc(W.Over) : W.Truce ? `${esc(W.Truce)} <button data-act="truce" data-v="1">Accept</button> <button data-act="truce" data-v="">Reject</button>` : '';
  setPad();                                                 // the map is centred in what the panels leave free: they change with every render
  rehover();                                                // and the row under the pointer was rebuilt with them
  redraw();
}

export function topbar() {
  const d = Math.floor((now() - T(W.Start)) / 864e5) + 1, dn = new Date(now()).getUTCHours(), run = W.Speed || st.run;
  const p = W.pf && !/landed|lost|cancelled/.test(W.pf.Status) ? W.pf : null;
  let right = '';
  if (W.Mission) right = `<div class="stat ${W.MissionLive ? 'ok' : 'warn'}" title="${esc(W.MissionFile)}"><i></i>${W.MissionLive ? 'DCS mission running' : 'Mission ready – open in DCS'}</div><button class="danger" data-act="end" ${W.You ? 'hidden' : ''}>End mission</button>`;
  else if (p) {
    const dt = Math.round((T(p.Takeoff) - now()) / 60e3);
    right = `<div class="pf" data-act="myflt" style="cursor:pointer" title="Open planning · Takeoff ${hm(p.Takeoff)} · TOT ${hm(p.Tot)} · ${esc(p.Task)}"><span class="lbl">Your flight</span><b class="mono">${esc(p.Callsign)}</b><span class="cd mono">${dt > 0 ? `T−${Math.floor(dt / 60)}:${pad(dt % 60)}` : esc(p.Status)}</span></div><button class="pri" data-act="fly" ${p.Status !== 'planned' ? 'disabled' : ''} ${W.You ? 'hidden' : ''}>Fly</button>`;
  }
  const dd = spdOpen && !W.Mission ? `<div class="dd">${S.Speeds.filter(v => v).map(v => `<button data-act="setrun" data-v="${v}" class="${v === run ? 'sel' : ''}"><span class="mono">${v}×</span>${v === 1 ? '<span class="dim">real time</span>' : ''}</button>`).join('')}<span class="ddsep"></span><button data-act="plus1"><span class="mono">+1 h</span><span class="dim">skip ahead</span></button></div>` : '';
  put($('#top'), `<div class="op">Op ${esc(S.MapName)}</div><span class="vsep"></span>
    <div class="clk mono" title="War time (local) · ${dtg(W.Time)}">${hm(W.Time)}<span>${day(W.Time)} · Day ${d} ${dn >= 7 && dn < 19 ? '☀' : '☾'}</span></div>
    <div class="tc" ${W.You ? 'hidden' : ''}><button class="ib2 ${W.Speed && !W.Mission ? 'on' : ''}" data-act="play" ${W.Mission ? 'disabled' : ''} title="${W.Speed ? 'Pause' : 'Run'} clock (Space)">${W.Speed && !W.Mission ? '❚❚' : '▶'}</button><button class="spd mono" data-act="spdd" ${W.Mission ? 'disabled' : ''} title="Time compression">${W.Mission ? 'DCS' : run + '×'} <span>▾</span></button>${dd}</div>
    <span class="grow"></span>${right}<button class="ib2" data-act="menu" title="Main menu" ${W.You ? 'hidden' : ''}>☰</button>`);
}

export function dock() {
  const p = W.pf, dot = { frag: p && p.Status === 'planned', deb: W.Debrief.length && !st.wins.deb?.open };
  put($('#rail'), Object.entries(WINS).map(([id, [t, k, s]]) => `<button data-act="win" data-id="${id}" class="${st.wins[id]?.open ? 'on' : ''}" title="${t} (key ${k})"><span class="k">${k}</span><span class="t">${s}</span>${dot[id] ? '<i class="dot"></i>' : ''}</button>`).join('')
    + `<span class="grow"></span><button data-act="layt" class="${st.layOpen ? 'on' : ''}" title="Layers (key E)"><span class="k">E</span><span class="t">Layers</span></button><button data-act="ruler" class="${ruler.on ? 'on' : ''}" title="Ruler – click two points: bearing (°) and nautical miles"><svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true"><path d="M2.5 13.5 L13.5 2.5 M6 8 l2 2 M8.5 5.5 l2 2 M11 3 l2 2" stroke="currentColor" stroke-width="1.4" fill="none" stroke-linecap="round"/></svg></button><span class="rsep"></span><button data-act="zin" title="Zoom in" class="z">+</button><button data-act="zout" title="Zoom out" class="z">−</button><button data-act="zfit" title="Whole front" class="z">⌂</button>`);
}

export const tplusTxt = () => tplus ? `+${tplus} min · ${hm(iso(now() + tplus * 60e3))}` : 'now';
export function layers() {
  const el = $('#layers');
  el.hidden = !st.layOpen;
  if (!st.layOpen) return;
  const cb = (k, t, tip = '') => `<label title="${tip}"><input type="checkbox" data-lay="${k}" ${lay[k] ? 'checked' : ''}> ${t}</label>`;
  const sw = s => `<svg width="18" height="14" viewBox="0 0 18 14">${s}</svg>`;
  put(el, `<div class="lh"><span>Layers</span><span class="grow"></span><button class="ib" data-act="layt" title="Close">×</button></div><div class="lb">
    <h4>Map</h4><label title="Satellite uses Esri tiles online; DCS and Relief are rendered locally from the height grid">Basemap <select data-bm>${Object.entries(BMN).filter(([v]) => S.Tiles.img || v !== 'game').map(([v, n]) => `<option value="${v}"${lay.bm === v ? ' selected' : ''}>${n}</option>`).join('')}</select></label>${cb('terr', 'Territory and front')}${cb('borders', 'Borders', 'Internationally recognized country borders (Natural Earth)')}${cb('country', 'Country names', 'Name of every state (Natural Earth)')}${cb('towns', 'Towns')}${cb('roads', 'Roads and passes')}${cb('rail', 'Railways')}
    <h4>Situation</h4>${cb('units', 'Ground units')}${cb('objs', 'Targets')}${cb('conv', 'Convoys, trains, freighters')}${cb('supply', 'Supply lines', 'Unit → depot (colour = supply level), convoy routes')}${cb('air', 'Flights')}
    <label title="Own flights as planned at now + x">Time <input type="range" data-rng="tplus" min="0" max="240" step="5" value="${tplus}"><span class="v">${tplusTxt()}</span></label>
    <h4>Air defence</h4>${cb('threats', 'SAM threat rings')}${cb('radar', 'Radar', 'EW radars out to the radar horizon, altitude AGL')}
    <label>Altitude AGL <input type="range" data-rng="alt" min="0" max="40000" step="1000" value="${lay.alt}"><span class="v">${Math.round(lay.alt / 1000)}k ft</span></label>
    <div class="legend">
      ${sw(`<rect x="1" y="2" width="16" height="10" fill="${COL.Blue}" stroke="${C.sym}"/>`)}<span>friendly unit</span>
      ${sw(`<path d="M9,1L16,7L9,13L2,7Z" fill="${COL.Red}" stroke="${C.sym}"/>`)}<span>enemy</span>
      ${sw(`<circle cx="9" cy="7" r="5" fill="${COL.None}" stroke="${C.sym}"/>`)}<span>airbase</span>
      ${sw(`<path d="M9,2L15,12H3Z" fill="${COL.None}" stroke="${C.sym}"/>`)}<span>SAM site</span>
      ${sw(`<rect x="4" y="2" width="10" height="10" fill="${COL.None}" stroke="${C.sym}"/>`)}<span>depot</span>
      ${sw(`<rect x="2" y="5" width="14" height="4" fill="${COL.None}" stroke="${C.sym}"/>`)}<span>bridge</span>
      ${sw(`<rect x="0" y="4" width="18" height="6" fill="${COL.None}" stroke="${C.sym}"/><path d="M6,4V10M12,4V10" stroke="${C.sym}"/>`)}<span>freight train</span>
      ${sw(`<path d="M0,6H18L15,12H3Z" fill="${COL.None}" stroke="${C.sym}"/>`)}<span>freighter</span>
      ${sw(`<path d="M1,7H17" stroke="${C.front}" stroke-width="2.5"/>`)}<span>front line</span>
      ${sw(`<path d="M4,2L14,12M14,2L4,12" stroke="${C.front}" stroke-width="2.5"/>`)}<span>hot spot</span>
    </div>
    <p class="note">Wheel = zoom · drag = pan · click = select. Own planned flight: drag waypoints, Alt+click on the route = insert, right-click = delete.</p></div>`);
}

// ---------- Windows ----------
// firmly docked: situation and reports on the left, frag order on the right, the rest from the bottom in the middle (height per window, shrinks when space is tight)
export const DOCK = { sit: 'L', ev: 'L', frag: 'R' }, HGT = { ato: 290, log: 620, sqn: 640, deb: 680, pilot: 680 };
export const winState = id => st.wins[id] || (st.wins[id] = { open: false });
export function openWin(id, on = true) { const w = winState(id); w.open = on; if (on) w.min = false; saveSt(); render(); }
export function wins() {
  const box = $('#wins');
  if (!box.children.length) box.innerHTML = '<div class="dock" id="dock-L"></div><div class="dock" id="dock-C"></div><div class="dock" id="dock-R"></div>';
  for (const [id, [t, key]] of Object.entries(WINS)) {
    const w = winState(id);
    let el = document.getElementById('w-' + id);
    if (!w.open) { el?.remove(); continue; }
    if (!el) {
      el = document.createElement('section'); el.id = 'w-' + id; el.className = 'win'; el.dataset.win = id;
      el.innerHTML = `<header class="win-h"><b class="ttl">${t}</b><span class="sub"></span><span class="grow"></span><button class="ib" data-act="wmin" data-id="${id}" title="Collapse">–</button><button class="ib" data-act="wclose" data-id="${id}" title="Close (key ${key})">×</button></header><div class="win-b"></div>`;
      if (HGT[id]) el.style.setProperty('--h', HGT[id] + 'px');
      $('#dock-' + (DOCK[id] || 'C')).append(el);
    }
    el.classList.toggle('min', !!w.min);
    put(el.querySelector('.sub'), SUB[id]());
    if (!w.min) put(el.querySelector('.win-b'), PANEL[id]());
  }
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

export const PRIO = [['OCA', 'Airbases (OCA)'], ['DEAD', 'Air defences (DEAD)'], ['Strike', 'Command, depots, industry'], ['Interdiction', 'Supply lines'], ['Antiship', 'Warships (anti-ship)'], ['BAI', 'Troops behind the front'], ['CAS', 'Close air support']];
export const me = () => [...(W.Logbook || [])].reverse().find(c => c.Name === W.Me && ['active', 'missing'].includes(c.Status));
export const PANEL = {
  sit() {
    const c = W.Cmd, mine = W.Units.filter(own), foe = W.Units.filter(u => !own(u)), x = W.Wx;
    const avg = (l, k) => l.length ? l.reduce((a, u) => a + u[k], 0) / l.length : 0;
    const nw = (W.News || []).map(l => l.split('|')), d0 = nw.length ? nw[nw.length - 1][0].slice(0, 10) : '';
    let h = nw.length ? `<h2>Front Line Daily <span class="dim">${day(nw[nw.length - 1][0])}</span></h2>` + nw.filter(n => n[0].startsWith(d0)).reverse().map((n, i) => `<div class="news${i ? '' : ' top'}"><b>${esc(n[1])}</b><span><span class="mono">${hm(n[0])}</span> · ${esc(n[2])}</span></div>`).join('') : '';
    h += '<h2>Commander – air campaign phase</h2><div class="phase">'
      + [['0', 'Auto', 'AI decides'], ...S.Phases.slice(1).map((n, i) => [String(i + 1), String(i + 1), n])].map(([v, a, n]) => `<button data-act="phase" data-v="${v}" class="${String(c.Set) === v ? 'on' : ''} ${v !== '0' && +v === c.Phase ? 'cur' : ''}"><b>${a}</b>${esc(n)}</button>`).join('')
      + `</div><p class="why">${c.Set ? 'Fixed. ' : `AI: phase ${c.Phase} "${esc(S.Phases[c.Phase])}". `}${esc(c.Why)}</p>`
      + `<p class="why">War phase ${W.Esc + 1}/3 · ROE: ${['military targets only', 'factories, power plants and ports cleared', 'government and high command cleared'][W.Esc]}</p>`;
    if ((W.Goals || []).length) h += '<h2>Campaign objective</h2><p class="why">' + W.Goals.map(g => `${esc(g.Kind)}${g.Target ? ' ' + esc(g.Target) : ''} · ${esc(g.Side)}${g.Kind === 'hold' ? ` to day ${W.DeadlineDays}` : g.Kind === 'blockade' || g.Kind === 'airsup' ? ` for ${g.Hours} h` : ''} · <b>${g.Done ? 'achieved' : 'open'}</b>`).join('<br>') + '</p>';
    h += '<h2>Targeting priorities</h2><table class="prio">' + PRIO.map(([t, n]) => `<tr><td>${n}</td><td><div class="phase p3">${['off', 'normal', 'high'].map((l, v) => `<button data-act="prio" data-t="${t}" data-v="${v}" class="${(c.Prio[t] ?? 1) === v ? 'on' : ''}">${l}</button>`).join('')}</div></td></tr>`).join('')
      + `<tr><td>Main effort</td><td><div class="phase" style="grid-template-columns:repeat(${S.Axes.length + 1},minmax(0,1fr))">${[[-1, 'none'], ...S.Axes.map((a, i) => [i, a.Name])].map(([v, n]) => `<button data-act="focus" data-v="${v}" class="${c.Focus === v ? 'on' : ''}">${esc(n)}</button>`).join('')}</div></td></tr></table>`;
    if (W.Report.length) h += `<details class="rep" data-tog="rep" ${repOpen ? 'open' : ''}><summary>${esc(W.Report[0])}</summary><div>${W.Report.slice(1).filter(l => l).map(l => /^[A-Z]{4,}( |$)/.test(l) ? `<b>${esc(l)}</b>` : esc(l) + '<br>').join('')}</div></details>`;
    if (W.Downed) h += `<div class="msg bad">${W.Downed} pilot(s) missing – CSAR under way</div>`;
    const wn = [x.Snow ? 'Snow – passes closed.' : x.Rain ? 'Rain.' : '',
      !x.FrontKmh ? '' : x.FrontKm > 40 ? `Weather front ${Math.round(x.FrontKm)} km west, arriving in approx. ${Math.round(x.FrontKm / x.FrontKmh)} h – no new strikes after that.` : x.FrontKm > -40 ? 'Weather front passing through – no new strikes.' : x.FrontKm > -150 ? 'Weather front has passed.' : ''].filter(Boolean).join(' ');
    h += `<h2>Weather</h2><div class="wxl"><span><b>${Math.round(x.Cloud * 100)} %</b> at ${Math.round(x.Base / FT / 100) * 100} ft</span><span>Wind <b>${String(Math.round(x.WindDir) % 360).padStart(3, '0')}°/${Math.round(x.Wind / KT)} kt</b></span><span><b>${Math.round(x.Temp)} °C</b> · QNH ${Math.round(x.Qnh * 1.33322)}</span>${x.Vis < 8000 ? `<span>Vis <b>${Math.round(x.Vis / 1000)} km</b></span>` : ''}</div>`
      + (wn ? `<p class="note">${wn}</p>` : '');
    h += '<h2>Front</h2><table>';
    S.Axes.forEach((a, i) => {
      const f = W.Fronts[i], att = W.Units.filter(u => u.Axis === i && u.Order === 'attack'), op = W.Ops[i];
      h += `<tr class="click" data-act="goto" data-x="${f ? S.Nodes[f[0]].X : 0}" data-z="${f ? S.Nodes[f[0]].Z : 0}"><td><b>${esc(a.Name)}</b>`
        + (op?.Op ? ` <span class="tag ${op.OpSide}">${op.OpSide === W.Player ? 'friendly' : 'enemy'} operation: ${esc(op.Op)} · ${ago(op.OpSince)}</span>` : att.length ? ' <span class="warn">⚔ Attack</span>' : '') + '<br>'
        + a.Keys.map(k => `<span class="tag ${['', 'Red', 'Blue'][W.Owners[k]]}">${esc(S.Nodes[k].Name)}</span>`).join('') + '</td></tr>';
    });
    const sq = W.Sqns.filter(own), ac = sq.reduce((a, q) => a + q.Ac, 0), size = sq.reduce((a, q) => a + q.Size, 0), lost = sq.reduce((a, q) => a + q.Lost, 0);
    h += '</table><h2>Forces</h2><div class="kpi">'
      + `<div><span>Friendly ground units</span><b>${mine.length}</b><small>Strength ${pct(avg(mine, 'Str'))} · Ammo ${pct(avg(mine, 'Supply'))} · Fuel ${pct(avg(mine, 'Fuel'))}</small></div>`
      + `<div><span>Enemy (detected)</span><b>${foe.length}</b><small>est. strength ${pct(avg(foe, 'Str'))}</small></div>`
      + `<div><span>Aircraft ready</span><b>${ac}/${size}</b><small>${W.Flights.filter(f => own(f) && UP.includes(f.Status)).length} flights airborne · ${lost} lost</small></div>`
      + `<div><span>Air contacts</span><b>${W.Flights.filter(f => f.Src).length}</b><small>Radar / AWACS</small></div></div>`;
    const tg = W.Objs.filter(o => !own(o) && o.Side !== 'None').sort((a, b) => a.Kind.localeCompare(b.Kind) || a.Name.localeCompare(b.Name));
    const aimed = new Set(W.Pkgs.filter(p => p.TargetKind === 'obj').map(p => p.Target));
    h += `<h2>Known targets <span class="dim">(${tg.length})</span></h2><table><tr><th>Target</th><th>Type</th><th>Condition</th><th>Seen</th></tr>`
      + tg.map(o => `<tr class="click${sel?.t === 'o' && sel.id === o.Id ? ' sel' : ''}" data-act="sel" data-t="o" data-id="${o.Id}"><td>${aimed.has(o.Id) ? '✈ ' : ''}${esc(o.Name)}</td><td class="dim">${KIND[o.Kind]}${o.Sys ? ' ' + esc(o.Sys) : ''}</td><td>${bar(o.Health)}</td><td class="dim">${o.Seen ? ago(o.Seen) : ''}</td></tr>`).join('') + '</table>';
    return h;
  },

  ato() {
    const t0 = now() - 3600e3, t1 = now() + 8 * 3600e3, span = t1 - t0, pos = t => Math.max(0, Math.min(100, (T(t) - t0) / span * 100));
    let fl = W.Flights.filter(f => own(f) && T(f.Land) > t0 && T(f.Takeoff) < t1);
    if (atoPlay) fl = fl.filter(f => W.sq.get(f.Sqn)?.Player);
    const ptot = {};                                                       // package TOT from the flights (stations have none)
    for (const f of fl) ptot[f.Pkg] = Math.min(ptot[f.Pkg] ?? Infinity, T(f.Tot) || T(f.Takeoff));
    fl.sort((a, b) => ptot[a.Pkg] - ptot[b.Pkg] || a.Pkg - b.Pkg || T(a.Takeoff) - T(b.Takeoff));
    let h = `<div class="row" style="margin-top:0"><label style="display:flex;gap:6px;align-items:center;cursor:pointer"><input type="checkbox" data-chg="atoplay" ${atoPlay ? 'checked' : ''}> playable squadrons only</label><span class="grow"></span>${['CAP', 'SEAD', 'DEAD', 'CAS', 'OCA', 'Interdiction'].map(chip).join(' ')}</div><div class="gantt"><div class="gaxis">`;
    for (let t = Math.ceil(t0 / 3600e3) * 3600e3; t < t1; t += 3600e3) h += `<span style="left:${(t - t0) / span * 100}%">${iso(t).slice(11, 13)}</span>`;
    h += '</div>';
    let pk = null;
    for (const f of fl) {
      if (f.Pkg !== pk) { pk = f.Pkg; const p = W.pk.get(pk); h += `<div class="gpk" title="${esc(p?.Why)}"><b class="mono">${p ? `#${p.Code}` : pk}</b><b>${esc(p?.Name ?? '')}</b>${stars(p?.Stars)}${risk(p)}<span>TOT ${hm(iso(ptot[pk]))}</span>${!W.You && W.Flights.some(x => x.Pkg === pk && takeable(x)) ? `<button class="ib" data-act="takepkg" data-id="${pk}" title="Multiplayer: every aircraft of this package becomes a client slot – players claim the flights">→ players</button>` : ''}</div>`; }
      const l = pos(f.Takeoff), w = Math.max(0.6, pos(f.Land) - l), done = /landed|lost/.test(f.Status), me = sel?.t === 'f' && sel.id === f.Id;
      h += `<div class="grow2 ${me ? 'sel' : ''}" data-act="sel" data-t="f" data-id="${f.Id}" title="${esc(`${f.Callsign} · ${typ(f.Type)} ×${f.Alive}/${f.N} · ${f.Task} · ${f.Status}\nTakeoff ${hm(f.Takeoff)} · TOT ${hm(f.Tot)} · Landing ${hm(f.Land)}`)}">`
        + `<span class="gl">${f.Player ? '★ ' : ''}${esc(f.Callsign)}${f.Status === 'lost' ? ' ✝' : ''}</span><span class="gt"><span class="gbar" style="left:${l}%;width:${w}%;background:${TASKC[f.Task] || '#ccc'};opacity:${done ? 0.3 : 0.9};${f.Player ? 'outline:2px solid var(--accent);outline-offset:1px;' : ''}"></span>`
        + (f.Tot ? `<span class="gtot" style="left:${pos(f.Tot)}%"></span>` : '') + '</span></div>';
    }
    h += `<div class="gnow" style="left:calc((100% - 120px) * ${(now() - t0) / span})"></div></div>`;
    if (!fl.length) h += '<p class="note">No friendly flights in the next 8 hours.</p>';
    return h + '<p class="note">Bar = takeoff to landing, tick = TOT, ★ = your flight. Click shows the flight and its package on the map. New package: click a target on the map.</p>';
  },

  frag() {
    const f = myFlight(), t = f ? (FTABS.some(x => x[0] === st.ftab) ? st.ftab : 'plan') : 'list', i = FTABS.findIndex(x => x[0] === t);
    let h = `<div class="tabs steps">${FTABS.map(([k, n], j) => `<button data-act="ftab" data-v="${k}" class="${k === t ? 'on' : ''}" ${f || !j ? '' : 'disabled'}><i>${j + 1}</i>${n}</button>`).join('')}</div>`;
    if (W.Mission) h += `<div class="msg ${W.MissionLive ? '' : 'warn'}">${W.MissionLive ? 'DCS mission running – the war clock follows DCS time.' : `Mission ready: in DCS Mission → folder Campaign → ${esc(fname(W.MissionFile))}`} <button class="stop" data-act="end" style="margin-left:8px">End mission</button></div>`;
    h += FTAB[t](f);
    if (f) h += `<div class="wnav">${i > 0 ? `<button data-act="ftab" data-v="${FTABS[i - 1][0]}">‹ ${FTABS[i - 1][1]}</button>` : '<span></span>'}`
      + `${i < FTABS.length - 1 ? `<button class="go" data-act="ftab" data-v="${FTABS[i + 1][0]}">Next: ${FTABS[i + 1][1]} ›</button>` : ''}</div>`;
    return h;
  },
  log() {
    const ob = W.Objs.filter(o => own(o) && ['Depot', 'Factory', 'Port', 'Airbase'].includes(o.Kind)).sort((a, b) => a.Kind.localeCompare(b.Kind) || a.Name.localeCompare(b.Name));
    const t = (v, cap) => cap > 0 ? `${bar(v / cap, 44)} <span class="mono">${Math.round(v)} t</span>` : v > 0 ? `<span class="mono">${Math.round(v)} t</span>` : '–';
    let h = '<h2>Supply inflow <span class="dim">trains 05:00 and 17:00</span></h2>' + W.Gates.map(g => `<div class="msg ${g.Open ? '' : 'bad'}">${esc(g.At)}: ${g.Open ? `open · ${g.Tons} t per train` : 'cut – railway station lost'}</div>`).join('');
    h += '<h2>Depots, factories, ports, airbases</h2><table><tr><th>Name</th><th>Condition</th><th>Ammo</th><th>Fuel</th></tr>'
      + ob.map(o => `<tr class="click" data-act="sel" data-t="o" data-id="${o.Id}"><td>${esc(o.Name)}<br><span class="dim">${KIND[o.Kind]}</span></td><td>${bar(o.Health, 44)}</td><td>${t(o.Stock, o.Cap)}</td><td>${o.Kind === 'Factory' ? '' : t(o.Fuel, o.Cap)}</td></tr>`).join('') + '</table>';
    const br = W.Objs.filter(o => own(o) && o.Kind === 'Bridge' && o.Flow > 1).sort((a, b) => b.Flow - a.Flow).slice(0, 6);
    if (br.length) h += '<h2>Chokepoints <span class="dim">bridges by supply traffic</span></h2><table>' + br.map(o => `<tr class="click" data-act="sel" data-t="o" data-id="${o.Id}"><td>${esc(o.Name)}</td><td class="n">~${Math.round(o.Flow)} t/day</td><td>${bar(o.Health)}</td></tr>`).join('') + '</table>';
    const co = W.Convoys.filter(own);
    h += `<h2>En route <span class="dim">(${co.length})</span></h2>` + (co.length ? '<table><tr><th>Transport</th><th>To</th><th class="n">Ammo / fuel</th></tr>'
      + co.map(c => `<tr class="click" data-act="sel" data-t="c" data-id="${c.Id}"><td>${esc(c.What)}<br><span class="dim">${c.Trucks} ${c.Navy ? 'ships' : c.Ship ? 'holds' : c.Rail ? 'wagons' : 'trucks'}</span></td><td>${esc(c.To)}${c.Troops ? `<br><span class="dim">${esc(c.Troops)}</span>` : ''}</td><td class="n">${c.Troops ? '–' : `${Math.round(c.Tons)} / ${Math.round(c.Fuel)} t`}</td></tr>`).join('') + '</table>' : '<p class="note">none</p>');
    const low = W.Units.filter(own).sort((a, b) => Math.min(a.Supply, a.Fuel) - Math.min(b.Supply, b.Fuel)).slice(0, 15);
    h += '<h2>Unit supply <span class="dim">lowest first</span></h2><table><tr><th>Unit</th><th>Ammo</th><th>Fuel</th><th>Supply line</th></tr>'
      + low.map(u => `<tr class="click" data-act="sel" data-t="u" data-id="${u.Id}" title="${esc(u.Why)}"><td>${esc(u.Name)}<br><span class="dim">${esc(W.ob.get(u.Dp)?.Name ?? '')}</span></td><td>${bar(u.Supply, 44)}</td><td>${bar(u.Fuel, 44)}</td><td>${u.Line > 0 ? `<span class="mono">${pct(u.Line)}</span>` : '<span class="warn">cut off</span>'}</td></tr>`).join('') + '</table>';
    return h;
  },

  sqn() {
    let h = '<h2>Friendly squadrons</h2><table><tr><th>Squadron</th><th>Base</th><th class="n">Ready</th><th class="n">Rep.</th><th class="n">Lost</th><th class="n">Pilots</th></tr>';
    for (const q of W.Sqns.filter(own)) {
      const act = q.Pilots.filter(p => p.Status === 'active').length;
      h += `<tr class="click" data-act="pilots" data-id="${q.Id}"><td>${open.has(q.Id) ? '▾' : '▸'} <b>${esc(q.Name)}</b>${q.Player ? ' <span class="tag">playable</span>' : ''}<br><span class="dim">${typ(q.Type)} · ${q.Roles.join(', ')}</span></td><td>${esc(baseName(q))}</td><td class="n">${q.Ac}/${q.Size}</td><td class="n">${q.Repair}</td><td class="n">${q.Lost}</td><td class="n">${act}/${q.Pilots.length}</td></tr>`;
      if (open.has(q.Id)) h += `<tr><td colspan="6" style="padding:4px 0 10px 18px"><table><tr><th>Pilot</th><th>Skill</th><th class="n">Sorties</th><th class="n">Kills</th><th>Fitness</th><th>Status</th></tr>`
        + q.Pilots.map(p => `<tr><td>${esc(p.Name)}</td><td>${SKILL[p.Skill] ?? p.Skill}</td><td class="n">${p.Sorties}</td><td class="n">${p.Kills}</td><td>${bar(Math.max(0, 1 - p.Fatigue), 50)}</td><td class="${p.Status === 'active' ? '' : /missing|KIA|captured/i.test(p.Status) ? 'red' : 'warn'}">${esc(p.Status)}</td></tr>`).join('') + '</table></td></tr>';
    }
    h += '</table><h2>Enemy <span class="dim">known squadrons</span></h2><table><tr><th>Squadron</th><th>Type</th><th>Base</th></tr>'
      + W.Sqns.filter(q => !own(q)).map(q => `<tr><td>${esc(q.Name)}</td><td>${typ(q.Type)}</td><td>${esc(baseName(q))}</td></tr>`).join('') + '</table>';
    return h;
  },

  ev() {
    const kinds = [...new Set(W.Events.map(e => e.Kind))].sort();
    const ev = W.Events.filter(e => !evKind || e.Kind === evKind).slice(-300).reverse();
    return `<div class="row" style="margin-top:0"><button data-act="evk" data-v="" class="${!evKind ? 'on' : ''}">all</button>${kinds.map(k => `<button data-act="evk" data-v="${esc(k)}" class="${k === evKind ? 'on' : ''}">${esc(k)}</button>`).join('')}</div>` + events(ev);
  },

  pilot() {
    const L = W.Logbook || [], c = me();
    let h = `<h2>Your pilot</h2><p>DCS player name <input data-chg="me" value="${esc(W.Me)}" placeholder="as in DCS" style="width:150px"> <span class="dim">the logbook follows this name – set by your first sortie</span></p>`;
    if (c) {
      const med = {};
      for (const m of c.Medals) { const k = m.replace(/ \(.*$/, ''); med[k] = (med[k] || 0) + 1; }
      h += kv([['Rank', `<b>${esc(c.Rank)}</b>`], ['Status', `<span class="${c.Status === 'active' ? '' : 'red'}">${esc(c.Status)}</span>`], ['Sorties', c.Sorties], ['Flight hours', c.Hours.toFixed(1)],
        ['Kills', `${c.Air} air · ${c.Ground} ground`], ['Decorations', Object.entries(med).map(([k, n]) => esc(k) + (n > 1 ? ' ×' + n : '')).join(' · ') || '<span class="dim">none yet</span>']]);
      if (c.Status === 'missing') h += '<p class="warn">MIA behind enemy lines – CSAR is on it. No new sorties until you are home.</p>';
      h += '<p><button data-act="newpilot">Retire – start a new pilot</button></p>';
      h += '<h2>Logbook</h2>' + (c.Book.length ? '<table><tr><th>Date</th><th>Flight</th><th>Task</th><th class="n">h</th><th class="n">A/G</th><th>Result</th></tr>'
        + c.Book.map(b => `<tr><td class="mono">${day(b.Up)}<br>${hm(b.Up)}</td><td><span class="mono">${esc(b.Callsign)}</span><br><span class="dim">${typ(b.Type)}</span></td><td>${chip(b.Task)}<br><span class="dim">${esc(b.Target)}</span></td><td class="n">${b.Hours.toFixed(1)}</td><td class="n">${b.Air}/${b.Ground}</td><td>${esc(b.Result)}</td></tr>`).join('') + '</table>'
        : '<p class="dim">No sorties yet.</p>');
    } else h += '<p class="dim">No pilot yet – your first DCS sortie opens the logbook (rank, kills, decorations; shot down = MIA, captured or KIA).</p>';
    const rest = L.filter(x => x !== c);
    if (rest.length) h += '<h2>Roster <span class="dim">all human pilots</span></h2><table><tr><th>Pilot</th><th>Rank</th><th>Status</th><th class="n">Sorties</th><th class="n">A/G</th><th class="n">Medals</th></tr>'
      + rest.slice().reverse().map(x => `<tr><td>${esc(x.Name)}</td><td>${esc(x.Rank)}</td><td class="${x.Status === 'active' ? '' : 'red'}">${esc(x.Status)}</td><td class="n">${x.Sorties}</td><td class="n">${x.Air}/${x.Ground}</td><td class="n">${x.Medals.length}</td></tr>`).join('') + '</table>';
    return h;
  },

  deb() {
    const S_ = W.Sorties || [], gc = ['plan', 'soon', 'lost'], gn = ['Success', 'Partial success', 'Failure'];
    let h = '<h2>Last DCS mission</h2>';
    if (S_.length) h += S_.map(s => {
      const tgt = s.Before >= 0 && s.After >= 0 ? `<div class="rel" style="margin:4px 0">Target: ${bar(s.Before, 60)} → ${bar(s.After, 60)}${s.Damage > 0 ? ` <span class="dim">(${pct(s.Damage)} damage)</span>` : ''}</div>` : '';
      const times = s.Up || s.Land ? `<div class="rel mono dim">${s.Up ? 'Up ' + s.Up : ''}${s.Up && s.Land ? ' · ' : ''}${s.Land ? 'Land ' + s.Land : ''}</div>` : '';
      return `<div class="mine"><div class="row" style="margin:0 0 4px;justify-content:space-between"><span><span class="cs">${esc(s.Callsign)}</span> ${typ(s.Type)} · ${chip(s.Task)}${s.Owner ? ' · ' + esc(s.Owner) : ''}</span><span class="st ${gc[s.Grade]}">${gn[s.Grade]}</span></div>`
        + `<div>${esc(s.Why)}</div>${tgt}${times}${s.Air || s.Ground ? `<div class="rel">kills: ${s.Air} air · ${s.Ground} ground</div>` : ''}${s.Log.length ? `<details><summary class="dim">${s.Log.length} events</summary>${s.Log.map(l => `<div class="rel mono">${esc(l)}</div>`).join('')}</details>` : ''}</div>`;
    }).join('')
      + (W.You ? '' : '<div class="btnrow"><button data-act="tacview" title="newest Tacview recording since the mission (Documents\\Tacview)">Open in Tacview</button></div>');
    h += (S_.length ? `<details><summary class="dim">All reports (${W.Debrief.length})</summary>` : '') + (W.Debrief.length ? W.Debrief.map(l => `<div class="msg ${/lost|shot down|ejected|bailed out|missing|KIA|crash|downed|dead/i.test(l) ? 'bad' : /⚠|not |no |fail|short/i.test(l) ? 'warn' : ''}">${esc(l)}</div>`).join('') : '<p class="note">No mission debriefed yet.</p>') + (S_.length ? '</details>' : '');
    const done = W.Flights.filter(f => own(f) && /landed|lost/.test(f.Status)).sort((a, b) => T(b.Land) - T(a.Land)).slice(0, 40);
    h += '<h2>Completed friendly flights</h2><table><tr><th>Landing</th><th>Flight</th><th>Status</th><th>Result</th></tr>'
      + done.map(f => `<tr class="click" data-act="sel" data-t="f" data-id="${f.Id}"><td class="mono">${hm(f.Land)}</td><td><span class="mono">${esc(f.Callsign)}</span><br>${chip(f.Task)}</td><td class="${f.Status === 'lost' ? 'red' : ''}">${esc(f.Status)}</td><td>${esc(f.Result) || '<span class="dim">–</span>'}</td></tr>`).join('') + '</table>';
    return h;
  },
};

export function events(l) {
  return l.map(e => `<div class="ev ${e.Side}" data-act="goto" data-x="${e.X}" data-z="${e.Z}"><span class="t">${day(e.T)}<br>${hm(e.T)}</span><span>${esc(e.Text)}<span class="kd">${esc(e.Kind)}</span></span></div>`).join('');
}

// ---------- Frag order: the ordered packages with their flights, and the planning of one flight ----------

export const FTABS = [['list', 'Frag order'], ['plan', 'Plan'], ['wpn', 'Weapons'], ['kit', 'Cartridge'], ['go', 'Start']];
export const ART = { 'Air-to-air': ['CAP', 'Escort', 'Sweep'], 'Air-to-ground': ['Strike', 'OCA', 'CAS', 'BAI', 'Interdiction', 'Antiship'], 'SEAD/DEAD': ['SEAD', 'DEAD', 'Jammer'] };
export const seg = (act, cur, opts) => `<span class="seg">${opts.map(([v, n]) => `<button data-act="${act}" data-v="${v}" class="${v === cur ? 'on' : ''}">${n}</button>`).join('')}</span>`;
export const myFlight = () => W.pf && !/landed|lost|cancelled/.test(W.pf.Status) ? W.pf : null;
export const playable = f => !!W.sq.get(f.Sqn)?.Player;
export const takeable = f => own(f) && playable(f) && !W.Mission && (!f.Player || !!W.You && !f.Owner) && (!W.You || W.Mp) && ['planned', 'airborne', 'on task'].includes(f.Status);
export const dur = m => m >= 60 ? `${Math.floor(m / 60)}:${pad(m % 60)} h` : `${m} min`;
export const pkName = p => p?.Name || (p ? `Package ${p.Code || p.Id}` : '');
export const tgt = f => pkName(W.pk.get(f.Pkg));
export const mixTxt = mix => Object.entries(mix).map(([t, n]) => `${t} ${n.map(a => '×' + a).join(' ')}`).join('  ');
export const kitOf = t => W.Kits[t] || {};

/// Status for humans: colour + word + when
export function fstat(f) {
  const m = Math.round((T(f.Takeoff) - now()) / 60e3);
  switch (f.Status) {
    case 'planned': return m > 25 ? ['plan', f.Status, `takeoff in ${dur(m)}`] : ['soon', m > 0 ? 'starting soon' : 'taxiing', m > 0 ? `takeoff in ${m} min – tight for a cold start` : 'takeoff now'];
    case 'airborne': return ['air', f.Status, `for ${dur(-m)} · landing ${hm(f.Land)}`];
    case 'on task': return ['ops', f.Status, `TOT ${hm(f.Tot)} · landing ${hm(f.Land)}`];
    case 'RTB': case 'aborted': return ['back', f.Status, `landing ${hm(f.Land)}`];
    case 'landed': return ['done', f.Status, `landed ${hm(f.Land)}`];
    default: return ['lost', f.Status, ''];
  }
}

/// Element line of an offered package: which unit would fly it, from which airfield, how many aircraft, when it
/// is over the target. Any element a player unit flies can be selected - selecting it builds the package as
/// shown and the player takes the seat in that element; "with it" marks the elements an AI unit flies.
export function propRow(r, e) {
  const d = Math.round((T(e.Tot) - r.tot) / 6e4);
  return `<tr data-q="${esc(qs(r))}" data-prop="q${r.i}" class="fe${e.Core ? ' me' : ''}" title="${esc(e.Why)}">`
    + `<td class="mono">${hm(e.Tot)}<div class="rel">${d ? `${d > 0 ? '+' : ''}${d} min` : 'package TOT'}</div></td>`
    + `<td>${typ(e.Type)} ×${e.N}<div class="rel mono">${esc(e.Name)}</div></td>`
    + `<td>${chip(e.Task)}<div class="rel">${esc(e.Base)}${e.Core ? ' · lead element' : ''}</div></td>`
    + `<td class="n">${playable(e) ? `<button data-act="offer" data-i="${r.q.Off}" data-s="${e.Sqn}" data-e="${esc(e.Task)}" title="${e.Core ? `select the ${esc(r.q.Task)} ${esc(r.q.Name)} package – the elements shown come with it` : `take a seat in the ${esc(e.Task)} element – the package is built as shown`}">Select</button>` : '<span class="tag" title="comes with the package, flown by its own unit">with it</span>'}</td></tr>`;
}

/// Element row of an ordered package: its flight, what it is doing, whether the player can take the seat.
/// Route risk of a package (tasks.txt): 1-4 like the difficulty stars, so the player reads both the same way
export const band = v => v >= 14 ? 4 : v >= 8 ? 3 : v >= 4 ? 2 : 1;
export const risk = x => x && x.Risk != null ? ` <span title="threat along the route: ${Math.round(x.Risk)} air defense${x.Arisk ? ` + ${Math.round(x.Arisk)} enemy fighters` : ''} – band ${band(x.Risk)} of 4">⚔${band(x.Risk)}</span>` : '';
export const stars = n => n ? ` <span class="dim" title="difficulty ${n} of 4">${'★'.repeat(n)}</span>` : '';
export function fragRow(x, txt) {
  const [c, t, rel] = fstat(x), up = x.Status !== 'planned';
  return `<tr data-q="${esc(txt)}" data-fl="${x.Id}" class="fe click${x.Player ? ' me' : ''}${x.Id === sel?.id && sel.t === 'f' ? ' sel' : ''}" data-act="${x.Player ? 'cur' : 'foc'}" data-id="${x.Id}" title="${esc(x.Why)}"><td class="mono">${hm(x.Tot)}<div class="rel">${up ? `<span class="st ${c}">${t}</span> ` : ''}${esc(rel)}</div></td>`
    + `<td>${typ(x.Type)} ×${x.N}<div class="rel mono">${esc(x.Callsign)}${playable(x) ? '' : ' · ' + esc(W.sq.get(x.Sqn)?.Name ?? '')}</div></td><td>${chip(x.Task)}<div class="rel">${esc(tgt(x))}${x.Load ? ' · ' + esc(x.Load) : ''}</div></td>`
    + `<td class="n">${takeable(x) ? `<button data-act="take" data-id="${x.Id}" ${up ? 'title="Mission starts in the air at its current position"' : ''}>${x.Player ? 'Claim' : up ? 'Jump in' : W.Mp ? '+ add' : 'Select'}</button>`
      : x.Player ? `<span class="tag">${W.Mp ? esc(x.Owner || 'in mission') : 'your flight'}</span>` : playable(x) ? '' : '<span class="tag" title="no cockpit in this air force – the AI always flies this element">AI</span>'}</td></tr>`;
}

/// Filter of the tasking list; the search text is matched per row
// session only: every app start shows the whole list again
export const of = { typ: '', art: '', src: '', base: '', t: '', dif: '', sort: '', q: '' };
export const ofSet = (k, v) => { of[k] = v; render(); };
export const ofClear = () => { for (const k in of) of[k] = ''; render(); };
export const qs = r => r.txt ?? '';
export const tgtWp = x => x.Route.find(p => p.Kind === 'target' || p.Kind === 'orbit') || x.Route[x.Route.length - 1];
/// Multiplayer: the host invites players (link + code), a player sees who they are in
export const invite = () => W.You ? `<div class="msg">Joined as <b>${esc(W.You)}</b> – claim a flight below ("Claim" = slot opened by the host), plan it, the host generates the mission.</div>`
  : !W.Mp ? '' : W.Invite ? `<div class="msg">Players open in their browser: ${W.Invite.Ips.map(ip => `<b class="mono">http://${ip}:${W.Invite.Port}/?code=${W.Invite.Code}</b>`).join(' or ') || 'no network found'}<br>Online: ${W.Online.length ? W.Online.map(esc).join(', ') : 'nobody yet'} · over the internet they need a VPN (e.g. the one you use for the DCS server) or port ${W.Invite.Port} forwarded</div>`
  : '<div class="row"><button data-act="invite">Invite players over the network</button><span class="dim">they plan their own flights in their browser · Windows may ask once whether DcsFront may use the network</span></div>';
export const FTAB = {
  list(f) {
    let h = '';
    const ses = W.Mp ? W.mine.filter(x => !/landed|lost|cancelled/.test(x.Status)) : [];
    h += invite();
    if (ses.length) {
      h += '<h2>Mission flights <span class="dim">multiplayer</span></h2><table class="ftbl">' + ses.map(x => { const [c, t] = fstat(x);
        return `<tr class="click${x === f ? ' me' : ''}" data-act="cur" data-id="${x.Id}" title="plan"><td class="mono">${hm(x.Tot)}<div class="rel"><span class="st ${c}">${t}</span></div></td>`
          + `<td>${typ(x.Type)} ×${x.N}<div class="rel mono">${esc(x.Callsign)}</div></td><td>${chip(x.Task)}<div class="rel">${[...crew(x)].filter(k => k === 'P').length} players · ${esc(x.Owner || 'open')} · ${esc(tgt(x))}</div></td>`
          + `<td class="n">${W.Mission ? '' : `<button class="ib" data-act="drop" data-id="${x.Id}" title="${W.You ? 'give the slot back – another player can claim it' : 'remove from mission – the AI flies it'}">✕</button>`}</td></tr>`; }).join('') + '</table>';
    } else if (f) {
      const [c, t, rel] = fstat(f);
      h += `<div class="mine"><div class="row" style="margin:0 0 4px;justify-content:space-between"><span class="cs">${esc(f.Callsign)}</span><span class="st ${c}">${t}</span></div>`
        + `<div>${typ(f.Type)} ×${f.Alive} · ${chip(f.Task)} · ${esc(tgt(f))}</div><div class="rel mono">Takeoff ${hm(f.Takeoff)} · TOT ${hm(f.Tot)} – ${esc(rel)}</div></div>`;
    } else if (W.pf) h += `<div class="msg ${W.pf.Status === 'lost' ? 'bad' : ''}">Last flight ${esc(W.pf.Callsign)}: ${esc(W.pf.Status)}${W.pf.Result ? ' – ' + esc(W.pf.Result) : ''}</div>`;
    if (W.Mission && W.pf?.Status === 'landed') h += '<div class="msg">Landed. End the mission in DCS – then continue here with the next flight.</div>';
    // the order of battle: one line per package, every element that belongs to it included - also the flights
    // of squadrons the player takes no seat in, because that is what the package is worth
    const pk = W.Pkgs.map(p => {
      const fl = p.Flights.map(id => W.fl.get(id)).filter(x => x && !/landed|lost|cancelled/.test(x.Status));
      if (!fl.length) return null;
      const mix = {};                                                    // BMS "PACKAGE ELEMENTS": what still flies, per task
      for (const x of fl) mix[x.Task] = (mix[x.Task] ?? []).concat(x.N || 0);
      const r = { p, fl, mix, stars: p.Stars || 0,
        bases: [...new Set(fl.map(x => x.Route[0]?.Name).filter(Boolean))],
        tot: T(p.Tot) || Math.min(...fl.map(x => T(x.Tot) || T(x.Takeoff))),
        nm: Math.round(Math.max(...fl.map(x => tgtWp(x) && x.Route[0] ? Math.hypot(tgtWp(x).X - x.Route[0].X, tgtWp(x).Z - x.Route[0].Z) / 1852 : 0))),
        types: [...new Set(fl.map(x => x.Type))], tasks: [...new Set(fl.map(x => x.Task))],
        txt: `#${p.Code} ${pkName(p)} ${p.Why} ${p.Task} ${fl.map(x => `${x.Callsign} ${typ(x.Type)} ${x.Task} ${x.Route[0]?.Name ?? ''}`).join(' ')}`.toLowerCase() };
      return r;
    }).filter(Boolean);
    // The offers as packages (BMS frag order): one line per target the staff would send a package against, with
    // the SEAD, jammer, escort and cover that come with it already worked out. The player reads the package and
    // takes a seat in one element, instead of picking a lone flight out of a list of squadron-target pairs.
    const off = W.Mission ? [] : (W.Proposals ?? []).map((p, i) => {
      const mix = {};
      for (const e of p.El) mix[e.Task] = (mix[e.Task] ?? []).concat(e.N);
      return { q: p, i, Stars: p.Stars || 0, stars: p.Stars || 0, Nm: p.Nm, tot: T(p.Tot), nm: p.Nm,
        types: p.El.map(e => e.Type), tasks: p.El.map(e => e.Task), bases: [...new Set(p.El.map(e => e.Base))], mix,
        txt: `#${p.Code} ${p.Name} ${p.Why} ${p.Task} ${p.El.map(e => `${e.Task} ${typ(e.Type)} ${e.Name} ${e.Base}`).join(' ')}`.toLowerCase() };
    });
    const all = [...pk, ...off];
    const has = (r, k, v) => (r.p || r.q ? r[k].some(x => x === v) : r[k] === v);
    const l = all.filter(r => (!of.typ || has(r, 'types', of.typ)) && (!of.art || (ART[of.art] ? r.tasks.some(t => ART[of.art].includes(t)) : has(r, 'tasks', of.art)))
        && (!of.src || (of.src === 'new') === !!r.q) && (!of.base || has(r, 'bases', of.base)) && (!of.t || r.tot - now() <= of.t * 6e4)
        && (!of.dif || r.stars === +of.dif) && (!of.q || qs(r).includes(of.q.toLowerCase())))
      .sort(of.sort === 'near' ? (a, b) => a.nm - b.nm : of.sort === 'typ' ? (a, b) => typ(a.types[0]).localeCompare(typ(b.types[0]))
        : of.sort === 'dif' ? (a, b) => a.stars - b.stars : of.sort === 'difa' ? (a, b) => b.stars - a.stars : (a, b) => a.tot - b.tot);
    const opt = (k, list) => `<select data-chg="of" data-k="${k}">${list.map(([v, n]) => `<option value="${esc(v)}" ${v === String(of[k]) ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select>`;
    h += '<div class="row">' + opt('typ', [['', 'all aircraft'], ...[...new Set(all.flatMap(r => r.types))].map(t => [t, typ(t)])])
      + opt('src', [['', 'packages + offered'], ['planned', 'ordered packages'], ['new', 'offered packages']])
      + opt('art', [['', 'all tasks'], ...Object.keys(ART).map(a => [a, a]), ...[...new Set(all.flatMap(r => r.tasks))].map(t => [t, t])])
      + opt('base', [['', 'all bases'], ...[...new Set(all.flatMap(r => r.bases))].filter(Boolean).sort().map(b => [b, b])])
      + opt('t', [['', 'any start time'], ['30', 'start ≤ 30 min'], ['60', 'start ≤ 1 h'], ['120', 'start ≤ 2 h']])
      + opt('dif', [['', 'any difficulty'], ...[1, 2, 3, 4].map(n => [String(n), `${'★'.repeat(n)} ${n}`])])
      + opt('sort', [['', 'sort by TOT'], ['near', 'sort by distance'], ['typ', 'sort by aircraft'], ['dif', 'sort by difficulty ↑'], ['difa', 'sort by difficulty ↓']])
      + `<input type="search" data-chg="of" data-k="q" placeholder="search: code, target, callsign, base" value="${esc(of.q)}" style="flex:1;min-width:140px">`
      + (Object.values(of).some(v => v) ? '<button class="ib" data-act="oclear" title="reset all filters">✕</button>' : '') + `<span class="dim">${l.length}/${all.length}</span></div>`;
    if (!l.length) h += '<p class="note">Nothing matches right now: squadrons without free aircraft, fuel or ammo, no Su-25T at night – or change the filters.</p>';
    else {
      let rows = '';
      for (const r of l.filter(x => x.p)) {
        const op = open.has('p' + r.p.Id);
        rows += `<tr class="pk${sel?.t === 'p' && sel.id === r.p.Id ? ' sel' : ''}" data-pkg="${r.p.Id}" data-q="${esc(r.txt)}" data-act="pk" data-id="${r.p.Id}" title="${esc(r.p.Why)}">`
          + `<td class="mono">${hm(iso(r.tot))}<div class="rel">${r.fl.length} flights · ${r.fl.reduce((a, x) => a + x.N, 0)} ac</div></td>`
          + `<td><b class="mono">#${r.p.Code}</b><div class="rel mono">${r.nm} NM</div></td>`
          + `<td>${esc(pkName(r.p))}${stars(r.stars)}${risk(r.p)}<div class="rel">${esc(mixTxt(r.mix))}</div></td>`
          + `<td class="n"><span class="chev">${op ? '▾' : '▸'}</span></td></tr>`;
        if (op) rows += r.fl.map(x => fragRow(x, r.txt)).join('');
      }
      const pr = l.filter(x => x.q);
      if (pr.length) rows += `<tr class="sep"><td colspan="4">Offered packages · select one and its elements come with it</td></tr>`;
      for (const r of pr) {
        const op = open.has('q' + r.i);
        rows += `<tr class="pk offer" data-prop="q${r.i}" data-q="${esc(qs(r))}" data-act="pq" data-id="${r.i}" title="${esc(r.q.Why)}">`
          + `<td class="mono">${hm(r.q.Tot)}<div class="rel">${r.q.El.length} elements · ${r.q.Ac} ac</div></td>`
          + `<td><b class="mono">#${r.q.Code}</b><div class="rel mono">${r.q.Nm} NM</div></td>`
          + `<td><b>${esc(r.q.Task)} ${esc(r.q.Name)}</b>${stars(r.Stars)}${risk(r.q)}<div class="rel">${esc(mixTxt(r.mix))}</div></td>`
          + `<td class="n"><span class="chev">${op ? '▾' : '▸'}</span></td></tr>`;
        if (op) rows += r.q.El.map(e => propRow(r, e)).join('');
      }
      h += `<table class="ftbl"><tr><th>TOT</th><th>No. · range</th><th>Package · elements</th><th></th></tr>${rows}</table>`;
    }
    return h + `<p class="note">One line per package – ▸ opens its elements, and a package under the pointer is the package on the map: every route of it is drawn and the view moves onto it. Take a seat in an element – route, TOT and loadout stand, you fly it. The lines below are the packages the staff would send against the targets worth working: ▸ shows which unit flies each element and how far behind the strikers it arrives, and "Select" commits that package – SEAD, jammer, escort and cover included, exactly as the AI would fly it, with you in the element you select. "Jump in" takes over an airborne flight. Then Next through Plan, Weapons and Cartridge – the defaults are fine. ${W.Mp ? 'Multiplayer: "+ add" puts more flights into the same mission, clicking a claimed flight plans it, ✕ hands it back to the AI.' : 'You can switch at any time; the AI flies the old flight.'}</p>`;
  },

  plan: f => card(f),

  wpn(f) {
    const ed = editable(f), sta = S.Stations[f.Type] || {}, pre = S.Loads[f.Type] || [];
    const cur = f.Pyl || pre.find(p => p.Name === f.Load)?.Pyl || {};
    const wn = id => { const w = S.Wpn[id]; return !id ? '— empty —' : w ? (w[1] > 1 ? `${w[1]}× ${w[0]}` : w[0]) : id; };
    let h = `<h2>Loadout</h2><select data-chg="load" ${ed ? '' : 'disabled'} style="width:100%">${f.Pyl ? '<option selected>— custom loadout —</option>' : ''}${pre.map(p => `<option ${!f.Pyl && p.Name === f.Load ? 'selected' : ''}>${esc(p.Name)}</option>`).join('')}</select>`
      + (f.Pyl ? `<p class="why">${esc(f.Load) || '–'}</p>` : '');
    const nums = Object.keys(sta).map(Number).sort((a, b) => a - b);
    if (nums.length) h += '<h2>Stations</h2><table class="stn">' + nums.map(n => {
      const ids = ['', ...sta[n]];
      if (cur[n] && !ids.includes(cur[n])) ids.push(cur[n]);
      return `<tr><td>Stn ${n}</td><td><select data-chg="pyl" data-n="${n}" ${ed ? '' : 'disabled'}>${ids.map(id => `<option value="${esc(id)}" ${id === (cur[n] || '') ? 'selected' : ''}>${esc(wn(id))}</option>`).join('')}</select></td></tr>`;
    }).join('') + '</table>';
    return h + `<p class="note">Each station lists everything a DCS loadout of this aircraft carries there; custom loadouts from the DCS mission editor (Saved Games\\DCS\\MissionEditor\\UnitPayloads) are added after restarting the campaign. The whole flight carries the same loadout.${ed ? '' : ' <b>Flight is under way – can no longer be changed.</b>'}</p>`;
  },

  prof(f) {                                                   // profiles: saved loadouts per type, for all campaigns
    const ps = W.Profiles?.[f.Type] || [], dis = hostOnly();
    if (!ps.includes(kprof)) setKprof(ps[0] || '');
    return `<h2>Profiles <span class="dim">saved ${typ(f.Type)} setups – kept for future campaigns</span></h2><div class="row">`
      + (ps.length ? `<select data-chg="kprof">${ps.map(n => `<option ${n === kprof ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select><button data-act="kload" ${dis}>Load</button><button class="ib" data-act="kdrop" title="delete profile">✕</button><span class="dim">·</span>` : '')
      + `<input data-kname maxlength="24" placeholder="profile name" style="width:150px"><button data-act="ksave">Save current setup</button></div>`
      + '<p class="note">A profile named "Default" is loaded automatically into every new campaign.</p>';
  },

  abw(f) {
    const k = kitOf(f.Type), tk = S.Tanks[f.Type], dis = hostOnly(), sum = tk.Chaff + tk.Flare;
    return `<h2>Countermeasures and fuel</h2><div class="form">`
      + `<span>Chaff</span><span><input type="number" min="0" max="${sum}" step="10" data-chg="kit" data-k="Chaff" value="${k.Chaff >= 0 ? k.Chaff : tk.Chaff}" ${dis}> <span class="dim">chaff + flares max. ${sum} together</span></span>`
      + `<span>Flares</span><span><input type="number" min="0" max="${sum}" step="10" data-chg="kit" data-k="Flare" value="${k.Flare >= 0 ? k.Flare : tk.Flare}" ${dis}></span>`
      + `<span>Gun</span><span><input type="number" min="0" max="100" step="10" data-chg="kit" data-k="Gun" value="${k.Gun ?? 100}" ${dis}> %</span>`
      + `<span>Fuel</span><span><input type="number" min="10" max="100" step="5" data-chg="kit" data-k="Fuel" value="${k.Fuel ?? 100}" ${dis}> % internal <span class="dim">${Math.round(tk.Fuel * (k.Fuel ?? 100) / 100)} kg</span></span></div>`
      + (f.Type === 'FA-18C_hornet' ? '' : '<p class="note">Countermeasure programs for this aircraft are set in the cockpit.</p>');
  },

  ale(f) {
    const c = W.Plan.Cmds, lim = [[0, 6, 1], [1, 24, 1], [0.25, 5, 0.25], [0, 6, 1]], dis = hostOnly();
    return '<h2>ALE-47 programs <span class="dim">MAN 1–6</span></h2><table class="cmds"><tr><th>Prog.</th><th>Chaff</th><th>Repeat</th><th>Interval s</th><th>Flares</th></tr>'
      + S.Cmds.map(pr => `<tr><td class="mono">${pr.replace('_', ' ')}</td>${c[pr].map((v, i) => `<td><input type="number" data-chg="cmd" data-p="${pr}" data-i="${i}" value="${v}" min="${lim[i][0]}" max="${lim[i][1]}" step="${lim[i][2]}" ${dis}></td>`).join('')}</tr>`).join('') + '</table>'
      + `<p class="note">Per release: chaff × repeat at the interval, plus flares. Loaded into the jet via the cartridge "${esc(W.Plan.Dtc)}".</p>`;
  },

  com(f) {
    const P = W.Plan, dis = hostOnly();
    if (f.Type === 'Su-25T') return '<h2>Radio</h2><p class="note">The Su-25T has no radio presets in the mission editor – the frequencies are on the kneeboard.</p>'
      + '<table class="comm"><tr><th>Ch</th><th>MHz</th><th>Name</th></tr>' + P.Comm[0].slice(0, 6).map((c, i) => `<tr><td class="mono">${i + 1}</td><td class="mono">${c.F.toFixed(3)}</td><td>${esc(c.N)}</td></tr>`).join('') + '</table>';
    const names = { 'F-14B': ['ARC-159 pilot', 'ARC-182 RIO'], 'F-15ESE': ['UHF 1', 'UHF 2'] }[f.Type] || ['COMM 1', 'COMM 2'];
    const cell = (r, i) => {
      const c = P.Comm[r][i], k = `${r + 1}-${i + 1}`, o = c.Own ? ' class="own"' : '';
      return `<td${o}><input class="f" type="number" step="0.025" min="30" max="400" data-chg="comm" data-c="${k}" data-f="F" value="${c.F}" ${dis}></td>`
        + `<td${o}><input class="n" maxlength="14" data-chg="comm" data-c="${k}" data-f="N" value="${esc(c.N)}" ${dis}>${c.Own ? `<button class="ib" data-act="commx" data-c="${k}" title="back to default">↺</button>` : ''}</td>`;
    };
    return `<h2>Radio presets <span class="dim">20 per radio</span></h2><table class="comm"><tr><th>Ch</th><th colspan="2">${names[0]}</th><th colspan="2">${names[1]}</th></tr>`
      + P.Comm[0].map((_, i) => `<tr><td class="mono">${i + 1}</td>${cell(0, i)}${cell(1, i)}</tr>`).join('') + '</table>'
      + '<p class="note">Default per mission: 1 flight, 2 package, 3 AWACS, 4/5 tankers, then friendly airfields (home first), 20 guard. Your changes (yellow) stay for every flight of this aircraft; ↺ = back to default. Everything is also on the kneeboard.</p>';
  },

  sys(f) {
    const k = kitOf(f.Type), P = W.Plan, dis = hostOnly();
    let h = `<h2>Navigation and systems</h2><div class="form"><span>TACAN</span><span><input data-chg="kit" data-k="Tacan" data-s="1" value="${esc(k.Tacan || '')}" placeholder="${esc(P.Tacan || '–')}" style="width:80px" ${dis}> <span class="dim">empty = home base ${esc(P.Home)}${P.Tacan && !k.Tacan ? ' (' + esc(P.Tacan) + ')' : ''}</span></span>`;
    if (f.Type === 'FA-18C_hornet') {
      h += `<span>Baro warning</span><span><input type="number" step="100" min="0" data-chg="kit" data-k="AltBaro" value="${P.Alt[0]}" ${dis}> ft</span><span>Radar warning</span><span><input type="number" step="50" min="0" data-chg="kit" data-k="AltRdr" value="${P.Alt[1]}" ${dis}> ft</span>`
        + `<span>Helmet</span><span class="seg">${['none', 'JHMCS', 'NVG'].map((n, i) => `<button data-act="kitv" data-k="Hmd" data-v="${i}" class="${(k.Hmd ?? 1) === i ? 'on' : ''}" ${dis}>${n}</button>`).join('')}</span>`
        + `<span>Rockets</span><span class="seg">${['single', 'ripple'].map((n, i) => `<button data-act="kitv" data-k="Ripple" data-v="${i}" class="${!!k.Ripple === !!i ? 'on' : ''}" ${dis}>${n}</button>`).join('')}</span></div>`
        + `<div class="msg">Cartridge (DTC) "${esc(P.Dtc)}" – radio 1–20 with names, waypoints with Zulu times, TACAN, ALE-47 programs, altitude warnings, known SAM rings (MEZ), front line (FLOT). Loads automatically at start.</div>`;
    } else h += '</div>';
    return h + '<p class="note">Laser codes (default 1688), datalink and everything else in the cockpit.</p>'
      + `<div class="btnrow"><button data-act="kitreset" ${dis}>Reset ${typ(f.Type)} setup to default</button></div>`;
  },

  kit: f => FTAB.prof(f) + FTAB.abw(f) + (f.Type === 'FA-18C_hornet' ? FTAB.ale(f) : '') + FTAB.com(f) + FTAB.sys(f),

  go(f) {
    const P = W.Plan, k = kitOf(f.Type), tk = S.Tanks[f.Type], [c, t] = fstat(f), a = assess.id === f.Id ? assess.lines : null;
    check(f);
    let h = `<div class="mine"><div class="row" style="margin:0 0 4px;justify-content:space-between"><span class="cs">${esc(f.Callsign)}</span><span class="st ${c}">${t}</span></div><div>${typ(f.Type)} ×${f.Alive} · ${chip(f.Task)} · ${esc(tgt(f))}</div></div>`
      + `<div class="form">${W.You ? '' : `<span>Mission</span><span>${seg('mp', W.Mp ? '1' : '', [['', 'Single player'], ['1', 'Multiplayer']])}</span>`
      + `<span>Performance</span><span>${seg('perf', String(W.Perf ?? 1), [['0', 'Low-end PC'], ['1', 'Normal'], ['2', 'High-end PC']])}</span>`}`
      + `<span>Crew</span><span>${[...crew(f)].map((c, i) => `${i + 1} ${c === 'P' ? (W.Mp ? 'Player' : i ? 'AI' : 'You') : 'AI'}`).join(' · ')}</span>`
      + `<span>Takeoff</span><span>${hm(f.Takeoff)} ${esc(P.Home)} · ${esc(f.Start)}</span><span>TOT</span><span class="mono" style="color:var(--accent)">${hm(f.Tot)}</span><span>Landing</span><span>${hm(f.Land)}</span>`
      + `<span>Weapons</span><span>${esc(f.Load) || '–'}</span><span>Countermeasures</span><span>${k.Chaff >= 0 ? k.Chaff : tk.Chaff} chaff · ${k.Flare >= 0 ? k.Flare : tk.Flare} flares · gun ${k.Gun ?? 100} % · fuel ${k.Fuel ?? 100} %</span>`
      + `<span>Radio</span><span>${P.Comm[0].slice(0, 5).map((x, i) => `${i + 1} ${esc(x.N)} <span class="mono dim">${x.F.toFixed(1)}</span>`).join(' · ')}</span><span>TACAN</span><span>${esc(k.Tacan || P.Tacan || '–')}</span></div>`;
    if (W.Mp) h += `<h2>Mission flights <span class="dim">${W.mine.length}</span></h2><table class="ftbl">${W.mine.map(x => `<tr class="click${x === f ? ' me' : ''}" data-act="cur" data-id="${x.Id}"><td class="mono">${hm(x.Takeoff)}<div class="rel">${esc(x.Start)}</div></td><td>${typ(x.Type)}<div class="rel mono">${esc(x.Callsign)}</div></td><td>${[...crew(x)].map((c, i) => `${i + 1} ${c === 'P' ? 'Player' : 'AI'}`).join(' · ')}<div class="rel">${esc(x.Owner || 'open')}</div></td></tr>`).join('')}</table>`
      + '<div class="msg">Multiplayer: DCS → Multiplayer → New Server → this mission (folder Campaign). Other players take the "Player" slots, the AI flies the rest. If someone leaves while airborne, the AI flies their aircraft home – slot "…U" in the slot list brings it back. Once everyone has landed the campaign debriefs; the server loads the next mission by itself (needs the live-connection hook). Dedicated server on this PC: works the same – the app copies the hook into its Saved Games profile (restart the server once), load this mission there or any mission first, then "Fly" sends the next one.</div>';
    if (a) h += a.filter(l => l.startsWith('⚠')).map(l => `<div class="msg warn">${esc(l)}</div>`).join('') || '<div class="msg">Check: fuel, air defences and timing OK.</div>';
    if (W.You) return h + `<p class="note">The host generates the mission. In DCS take the slots of ${esc(f.Callsign)} (${esc(W.You)}).</p>`;
    return h + (W.Mission ? '' : `<div class="btnrow"><button class="go big" data-act="fly">Generate mission and fly${W.Mp && W.mine.length > 1 ? ` (${W.mine.length} flights)` : ''}</button></div>` + '<p class="note">Writes the mission to Saved Games\\DCS\\Missions\\Campaign (older campaign missions there are deleted) and fast-forwards the campaign to mission start.</p>');
  },
};

/// Crew per machine: single player "you" + AI; multiplayer each seat player or AI (click switches)
export const crew = f => (f.Crew || 'P').padEnd(f.N, 'K').slice(0, f.N);
export const crewSeg = f => `<span class="seg">${[...crew(f)].map((c, i) => W.Mp
  ? `<button data-act="crew" data-i="${i}" class="${c === 'P' ? 'on' : ''}" title="Player or AI">${i + 1} ${c === 'P' ? 'Player' : 'AI'}</button>`
  : `<button disabled class="${i ? '' : 'on'}">${i + 1} ${i ? 'AI' : 'You'}</button>`).join('')}</span>`;

/// Height above ground (ft) of a waypoint: MSL minus the terrain height under the point.
export const agl = p => Math.max(0, Math.round((p.Alt - (p.Gnd ?? 0)) / FT / 100) * 100);

/// Own flight: head, takeoff/TOT, waypoints, check, fly.
export function card(f) {
  const r = rt(f), plan = editable(f), pk = W.pk.get(f.Pkg), q = W.sq.get(f.Sqn), mates = W.Flights.filter(x => x.Pkg === f.Pkg && x !== f);
  let h = `<div class="fhead"><div><div class="cs">${esc(f.Callsign)}</div><div>${typ(f.Type)} ×${f.Alive} · ${chip(f.Task)} · <b>${esc(f.Status)}</b></div></div>`
    + `<div class="times"><span>Takeoff</span><span>Push</span><span>TOT</span><span>Landing</span><b>${hm(f.Takeoff)}</b><b>${hm(r.find(p => p.Kind === 'push')?.T)}</b><b style="color:var(--accent)">${hm(f.Tot)}</b><b>${hm(f.Land)}</b></div></div>`;
  h += `<p class="why">${pk ? `<b class="mono">#${pk.Code}</b> ${esc(pkName(pk))}` : ''} – ${esc(f.Why)}${f.Result ? ' – ' + esc(f.Result) : ''}<br>Radio <span class="mono">${f.Freq.toFixed(2)} MHz</span>${f.Tacan ? ` · TACAN <span class="mono">${f.Tacan}X</span>` : ''} · ${esc(q?.Name ?? '')}${q ? ', ' + esc(baseName(q)) : ''}</p>`;
  if (mates.length) h += '<div class="row">' + mates.map(x => `<span class="tag" data-act="sel" data-t="f" data-id="${x.Id}" style="cursor:pointer"><span class="mono">${esc(x.Callsign)}</span>&nbsp;${x.Task}&nbsp;<span class="dim">${hm(x.Tot)}</span></span>`).join('') + '</div>';
  if (plan) {
    const tg = f.TargetKind === 'obj' && W.ob.get(f.Target), dmpi = tg && !['Recon', 'DEAD', 'SEAD'].includes(f.Task) && S.Parts[tg.Kind];   // aim point (part)
    h += '<div class="form">'
      + ((S.Variants[f.Type] ?? []).length > 1 ? `<span>Variant</span><span>${seg('mvar', f.Type, S.Variants[f.Type].map(t => [t, typ(t)]))}</span>` : '')
      + `<span>Takeoff</span><span class="seg">${Object.entries({ cold: 25, hot: 10, runway: 2, 'air start': -1e9 }).map(([s, m]) => { const left = Math.floor((T(f.Takeoff) - now()) / 60e3), no = f.Status === 'planned' && left < m;   // too tight: DCS picks the next faster start
          return `<button data-act="fstart" data-v="${s}" class="${s === f.Start ? 'on' : ''}" ${no ? `disabled title="takeoff in ${left} min – ${s} start needs ${m} min (move the TOT)"` : ''}>${s}</button>`; }).join('')}</span>`
      + (dmpi ? `<span>Aim</span><span class="seg">${[-1, ...dmpi.map((_, i) => i)].map(i => `<button data-act="fpart" data-v="${i}" class="${i === f.Part ? 'on' : ''}" title="${i < 0 ? 'AI picks: runway first, then shelters / the fuller store' : 'aim point'}">${i < 0 ? 'Auto' : esc(dmpi[i])}</button>`).join('')}</span>` : '')
      + `<span>TOT</span><span><input type="time" data-chg="tot" value="${hm(f.Tot)}"> <span class="dim">times are recalculated</span></span>`
      + `<span>Crew</span><span>${crewSeg(f)} <button class="ib" data-act="crewn" data-v="-1" title="one aircraft fewer – it stays with the squadron" ${f.N > 1 ? '' : 'disabled'}>−</button><button class="ib" data-act="crewn" data-v="1" title="one more aircraft from the squadron">+</button></span></div>`;
  }
  h += '<h2>Waypoints</h2><table class="wpt"><tr><th>#</th><th>Point</th><th>Time</th><th>Alt ft AGL</th><th>Speed kt</th><th></th></tr>';
  r.forEach((p, i) => {
    const mid = i > 0 && i < r.length - 1, kind = wpk(f.Type, p.Kind);
    const add = plan && i < r.length - 1 ? `<button class="ib" data-act="wpadd" data-i="${i}" title="insert a waypoint after ${i} (middle of the leg – then drag it on the map)">+</button>` : '';
    h += `<tr><td>${i}</td><td>${esc(p.Name || kind)}${p.Name && p.Kind !== 'nav' && kind !== p.Name ? ` <span class="dim">${kind}</span>` : ''}</td><td class="mono">${hm(p.T)}</td>`
      + (plan && mid ? `<td><input type="number" step="500" data-chg="wpalt" data-i="${i}" value="${agl(p)}"></td><td><input type="number" step="10" data-chg="wpspd" data-i="${i}" value="${Math.round(p.Spd / KT)}"></td>`
        + `<td>${['target', 'orbit', 'orbit2'].includes(p.Kind) ? '' : `<button class="ib" data-act="wpdel" data-i="${i}" title="delete waypoint">✕</button>`}${add}</td>`
        : `<td class="mono">${mid ? agl(p) : ''}</td><td class="mono">${mid ? Math.round(p.Spd / KT) : ''}</td><td>${add}</td>`) + '</tr>';
  });
  h += '</table>';
  if (plan) { h += '<p class="note">+ inserts a waypoint, ✕ deletes it; altitude and speed are editable here (names are fixed by the nav system). Map: drag waypoints · Alt+click on the route = insert · right-click = delete. TOT stays, the takeoff time moves.</p>'; check(f); }
  if (assess.id === f.Id && assess.lines.length) h += '<h2>Check</h2>' + assess.lines.map(l => `<div class="msg ${l.startsWith('⚠') ? 'warn' : ''}">${esc(l)}</div>`).join('');
  return h;
}

/// get the check (fuel, air defence, timing) once the route or the situation minute changed
export function check(f) {
  const k = f.Id + JSON.stringify(f.Route.map(p => [p.X, p.Z, p.Alt, p.Spd])) + f.Load + W.Time.slice(0, 16);
  if (assess.key === k || assess.busy) return;
  assess.busy = true;
  api('assess?id=' + f.Id).then(l => { setAssess({ id: f.Id, key: k, lines: l, busy: false }); render(); }).catch(() => assess.busy = false);
}
