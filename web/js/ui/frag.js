// DcsFront - the fragmentary order: the packages the staff has ordered and would offer,
// one line each, their elements under them, and the planning of the flight you take
// the seat in: route, loadout, cartridge, start.
import { FAM, FT, KT, NM, S, T, TASKC, TASKG, W, assess, baseName, chip, checkFlight, editable, esc, fname, hm, hostOnly, iso, kprof, lay, now, open, own, rt, sel, setKprof, st, typ, wpk } from './../state.js';
import { fstat, kitOf, mixTxt, myFlight, pkName, pl, playable, risk, stars, takeable, tgt, tgtWp } from './kit.js';
import { atoPlay } from './../main.js';
import { render } from './shell.js';

export function frag() {
    const f = myFlight(), t = f ? (FTABS.some(x => x[0] === st.ftab) ? st.ftab : 'plan') : 'list', i = FTABS.findIndex(x => x[0] === t);
    let h = `<div class="tabs steps" role="tablist" aria-label="Flight planning steps">${FTABS.map(([k, n], j) => { const lock = !f && j, warn = stepState(j, f).includes('warn'); return `<button type="button" role="tab" data-act="ftab" data-v="${k}" class="${k === t ? 'on' : ''}" ${lock ? 'disabled' : ''} aria-selected="${k === t}" ${k === t ? 'aria-current="step"' : ''} aria-label="Step ${j + 1} of ${FTABS.length}: ${n}${lock ? ', select a flight first' : ''}${warn ? ', the check has warnings' : ''}" title="${n}${lock ? ' – select a flight first' : ''}${warn ? ' – the check has warnings' : ''}"><i>${j + 1}</i><span class="st-t">${n}</span>${stepState(j, f)}</button>`; }).join('')}</div>`;
    if (W.Mission && t !== 'go') h += `<div class="msg ${W.MissionLive ? '' : 'warn'}">${W.MissionLive ? 'DCS mission running – the war clock follows DCS time.' : `Mission ready: in DCS Mission → folder Campaign → ${esc(fname(W.MissionFile))}`} <button class="stop" data-act="end" style="margin-left:8px">End mission</button></div>`;
    h += FTAB[t](f);
    if (f) h += `<div class="wnav">${t === 'plan' ? checkBar(f) : ''}<div class="wnav-nav">${i > 0 ? `<button data-act="ftab" data-v="${FTABS[i - 1][0]}">‹ ${FTABS[i - 1][1]}</button>` : '<span></span>'}`
      + `${i < FTABS.length - 1 ? `<button class="go" data-act="ftab" data-v="${FTABS[i + 1][0]}">Next: ${FTABS[i + 1][1]} ›</button>` : ''}</div></div>`;
    return h;
}

export const FTABS = [['list', 'Frag order'], ['plan', 'Plan'], ['wpn', 'Weapons'], ['kit', 'Cartridge'], ['go', 'Start']];
export const seg = (act, cur, opts) => `<span class="seg">${opts.map(([v, n]) => `<button data-act="${act}" data-v="${v}" class="${v === cur ? 'on' : ''}">${n}</button>`).join('')}</span>`;
/// Step state, from what the engine actually says: the assessment lines (fuel, air defences, timing).
/// Only the two steps carrying the check show an icon - a green tick no computation stands behind is noise.
export function stepState(j, f) {
  if (!f || (j !== 1 && j !== 4) || assess.id !== f.Id || !assess.lines.length) return '';
  return assess.lines.some(l => l.status === 'warn' || l.status === 'fail')
    ? '<span class="st-s warn" title="The check has warnings - open the Plan or the Start step">⚠</span>'
    : '<span class="st-s ok" title="The check is clean">✔</span>';
}

/// Element line of an offered package: which unit would fly it, from which airfield, how many aircraft, when it
/// is over the target. Any element a player unit flies can be selected - selecting it builds the package as
/// shown and the player takes the seat in that element; "with it" marks the elements an AI unit flies.
export function propRow(r, e, i) {
  const d = Math.round((T(e.Tot) - r.tot) / 6e4);
  return `<tr data-q="${esc(qs(r))}" data-prop="q${r.i}e${i}" class="fe${e.Core ? ' me' : ''}" title="${esc(e.Why)}">`
    + `<td class="mono">${hm(e.Tot)}<div class="rel">${d ? `${d > 0 ? '+' : ''}${d} min` : 'package TOT'}</div></td>`
    + `<td>${typ(e.Type)} ×${e.N}<div class="rel mono">${esc(e.Name)}</div></td>`
    + `<td>${chip(e.Task)}<div class="rel">${esc(e.Base)}${e.Core ? ' · lead element' : ''}</div></td>`
    + `<td class="n">${playable(e) ? `<button data-act="offer" data-i="${r.q.Off}" data-s="${e.Sqn}" data-e="${esc(e.Task)}" title="${e.Core ? `select the ${esc(r.q.Task)} ${esc(r.q.Name)} package – the elements shown come with it` : `take a seat in the ${esc(e.Task)} element – the package is built as shown`}">Select</button>` : '<span class="tag" title="comes with the package, flown by its own unit">with it</span>'}</td></tr>`;
}

/// Element row of an ordered package: its flight, what it is doing, whether the player can take the seat.
export function fragRow(x, txt) {
  const [c, t, rel] = fstat(x), up = x.Status !== 'planned';
  return `<tr data-q="${esc(txt)}" data-fl="${x.Id}" class="fe click${x.Player ? ' me' : ''}${x.Id === sel?.id && sel.t === 'f' ? ' sel' : ''}" data-act="${x.Player ? 'cur' : 'foc'}" data-id="${x.Id}" title="${esc(x.Why)}"><td class="mono">${hm(x.Tot)}<div class="rel">${up ? `<span class="st ${c}">${t}</span> ` : ''}${esc(rel)}</div></td>`
    + `<td>${typ(x.Type)} ×${x.N}<div class="rel mono">${esc(x.Callsign)}${playable(x) ? '' : ' · ' + esc(W.sq.get(x.Sqn)?.Name ?? '')}</div></td><td>${chip(x.Task)}<div class="rel">${esc(tgt(x))}${x.Load ? ' · ' + esc(x.Load) : ''}</div></td>`
    + `<td class="n">${takeable(x) ? `<button data-act="take" data-id="${x.Id}" ${up ? 'title="Mission starts in the air at its current position"' : ''}>${x.Player ? 'Claim' : up ? 'Jump in' : W.Mp ? '+ add' : 'Select'}</button>`
      : x.Player ? `<span class="tag">${W.Mp ? esc(x.Owner || 'in mission') : 'your flight'}</span>` : playable(x) ? '' : '<span class="tag" title="no cockpit in this air force – the AI always flies this element">AI</span>'}</td></tr>`;
}

/// Filter of the tasking list; the search text is matched per row
// session only: every app start shows the whole list again
export const of = { typ: [], src: [], base: [], t: [], dif: [], sort: '', task: [], fam: [], q: '' };
const active = v => Array.isArray(v) ? v.length : v;
export const ofSet = (k, v) => { of[k] = Array.isArray(of[k]) ? (Array.isArray(v) ? v : v ? [v] : []) : v; render(); };
export const ofClear = () => { for (const k in of) of[k] = Array.isArray(of[k]) ? [] : ''; render(); };
export const ofToggle = (k, v) => {
  if (Array.isArray(of[k])) of[k] = of[k].includes(v) ? of[k].filter(x => x !== v) : [...of[k], v];
  else of[k] = of[k] === v ? '' : v;
  render();
};
let advOpen = false, noteOpen = false;                       // session only: the advanced filters and the long note stay where you left them
export const ofAdvToggle = () => { advOpen = !advOpen; render(); };
export const noteToggle = () => { noteOpen = !noteOpen; render(); };
export const qs = r => r.txt ?? '';
/// Multiplayer: the host invites players (link + code), a player sees who they are in
export const invite = () => W.You ? `<div class="msg">Joined as <b>${esc(W.You)}</b> – claim a flight below ("Claim" = slot opened by the host), plan it, the host generates the mission.</div>`
  : !W.Mp ? '' : W.Invite ? `<div class="msg">Players open in their browser: ${W.Invite.Ips.map(ip => `<b class="mono">http://${ip}:${W.Invite.Port}/?code=${W.Invite.Code}</b>`).join(' or ') || 'no network found'}<br>Online: ${W.Online.length ? W.Online.map(esc).join(', ') : 'nobody yet'} · over the internet they need a VPN (e.g. the one you use for the DCS server) or port ${W.Invite.Port} forwarded</div>`
  : '<div class="row"><button data-act="invite">Invite players over the network</button><span class="dim">they plan their own flights in their browser · Windows may ask once whether DcsFront may use the network</span></div>';
function preflight() {
  const pages = W.MissionKneeboard || [], dcs = W.Dcs || {};
  const name = p => p.split('/').pop().replace(/\.png$/i, '');
  const files = W.Mission ? `<div class="preflight-block"><h3>Generated files</h3><ul class="preflight-files"><li><b>${esc(fname(W.MissionFile))}</b><span>.miz</span></li>${pages.map(p => `<li>${esc(p.split('/').pop())}</li>`).join('')}</ul></div>` : '';
  const previews = pages.length ? `<div class="preflight-block"><h3>Kneeboard preview</h3><div class="preflight-grid">${pages.map(p => {
    const n = name(p), src = `/kneeboard?mission=${encodeURIComponent(W.Mission)}&entry=${encodeURIComponent(p)}`;
    return `<figure><img src="${esc(src)}" alt="${esc(n)}" loading="lazy"><figcaption>${esc(n)}</figcaption></figure>`;
  }).join('')}</div></div>` : '';
  const link = !W.Mission ? '<div class="msg dim">DCS link: no mission generated. FLY writes the mission and waits for DCS START.</div>'
    : W.MissionLive ? '<div class="msg">DCS link: connected — the mission is running and the war clock follows DCS.</div>'
    : `<div class="msg ${dcs.Log ? '' : 'warn'}">DCS link: ${dcs.Log ? 'return channel ready — waiting for DCS START' : 'no DCS log found — check the DCS profile and hook'} · ${dcs.Hook ? 'hook installed' : 'hook not found'}.</div>`;
  const action = W.You ? '' : W.Mission
    ? '<div class="btnrow"><button class="stop" data-act="end">End mission</button></div><p class="note">The mission is ready. Open it in DCS → Mission → folder Campaign, then fly; this screen updates when DCS connects.</p>'
    : `<div class="btnrow"><button class="go big" data-act="fly">FLY · generate mission${W.Mp && W.mine.length > 1 ? ` (${pl(W.mine.length, 'flight')})` : ''}</button></div><p class="note">Writes the .miz and kneeboard pages to Saved Games\\DCS\\Missions\\Campaign, then fast-forwards to mission start. Older campaign missions there are deleted.</p>`;
  return `<section class="preflight">${files}${previews}${link}${action}</section>`;
}

function pylonView(f, cur, sta, ed, wn) {
  const nums = Object.keys(sta).map(Number).sort((a, b) => a - b);
  if (!nums.length) return '<p class="note">No DCS pylon table for this aircraft; use the loadout list above.</p>';
  const cut = Math.ceil(nums.length / 2), left = nums.slice(0, cut), right = nums.slice(cut);
  const h = Math.max(220, Math.max(left.length, right.length) * 42 + 50);
  const node = (n, side, i, count) => {
    const ids = ['', ...sta[n]];
    if (cur[n] && !ids.includes(cur[n])) ids.push(cur[n]);
    const y = count === 1 ? h / 2 : 30 + i * (h - 60) / (count - 1), x = side === 'left' ? 72 : 268;
    return `<div class="pylon-node ${cur[n] ? 'loaded' : 'empty'}" style="left:${x}px;top:${y}px"><span class="pylon-num">${n}</span><select data-chg="pyl" data-n="${n}" aria-label="Station ${n} weapon" ${ed ? '' : 'disabled'}>${ids.map(id => `<option value="${esc(id)}" ${id === (cur[n] || '') ? 'selected' : ''}>${esc(wn(id))}</option>`).join('')}</select></div>`;
  };
  return `<div class="pylon-scroll"><div class="pylon-view" style="height:${h}px" aria-label="Schematic front pylon view for ${esc(f.Callsign)}"><svg viewBox="0 0 340 ${h}" aria-hidden="true"><g transform="translate(0 ${(h - 220) / 2})"><path class="pylon-shape" d="M170 10 L181 45 L183 85 L310 125 L310 140 L183 125 L181 180 L195 195 L195 205 L170 195 L145 205 L145 195 L159 180 L157 125 L30 140 L30 125 L157 85 L159 45 Z"/><path class="pylon-spine" d="M170 25V185"/></g></svg>${left.map((n, i) => node(n, 'left', i, left.length)).join('')}${right.map((n, i) => node(n, 'right', i, right.length)).join('')}</div></div><p class="note">Schematic front view: station numbers follow the DCS table; the drawing is not a geometrical pylon plan. Choose a weapon at each station. The whole flight carries the same loadout.</p>`;
}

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
    const has = (r, k, values) => !values.length || values.some(v => r[k].includes(v));
    const els = r => r.p ? r.fl : r.q.El;                 // the flights/elements a package offers a seat in
    const at = now();
    const l = all.filter(r => (!atoPlay || els(r).some(playable))
        && has(r, 'types', of.typ) && has(r, 'tasks', of.task)
        && (!of.fam.length || of.fam.some(f => r.tasks.some(t => FAM[t] === f)))
        && (!of.src.length || of.src.some(v => (v === 'new') === !!r.q))
        && has(r, 'bases', of.base) && (!of.t.length || of.t.some(v => r.tot - at <= v * 6e4))
        && (!of.dif.length || of.dif.some(v => r.stars === +v)) && (!of.q || qs(r).includes(of.q.toLowerCase())))
      .sort(of.sort === 'near' ? (a, b) => a.nm - b.nm : of.sort === 'typ' ? (a, b) => typ(a.types[0]).localeCompare(typ(b.types[0]))
        : of.sort === 'dif' ? (a, b) => a.stars - b.stars : of.sort === 'difa' ? (a, b) => b.stars - a.stars : (a, b) => a.tot - b.tot);
    const opt = (k, list) => {
      const multi = k !== 'sort', cur = multi ? of[k] : [String(of[k])];
      const label = { typ: 'Aircraft', src: 'Source', base: 'Base', t: 'Start time', dif: 'Difficulty', task: 'Mission type', sort: 'Sort' }[k];
      return `<select data-chg="of" data-k="${k}" aria-label="${label}" ${multi ? 'multiple size="4" title="Select several with Ctrl/Cmd; none = all"' : ''}>${list.filter(([v]) => !multi || v).map(([v, n]) => `<option value="${esc(v)}" ${cur.includes(String(v)) ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select>`;
    };
    const fams = [...new Set(all.flatMap(r => r.tasks).map(t => FAM[t]).filter(Boolean))];
    const famChip = fam => { const rep = all.flatMap(r => r.tasks).find(t => FAM[t] === fam);
      return `<button data-act="offam" data-v="${fam}" class="fchip${of.fam.includes(fam) ? ' on' : ''}" title="Mission family ${fam} – click to toggle; several can be active"><i style="color:${TASKC[rep] || 'var(--dim)'}">${TASKG[rep] || '□'}</i>${fam}</button>`; };
    const adv = ['typ', 'src', 'base', 't', 'dif', 'task', 'sort'].reduce((n, k) => n + (Array.isArray(of[k]) ? of[k].length : of[k] ? 1 : 0), 0);
    h += '<div class="ftools"><div class="frow">'
      + `<label class="fplay" title="Same flag as the ATO: only packages with an element your squadron can fly"><input type="checkbox" data-chg="atoplay" ${atoPlay ? 'checked' : ''}> playable</label>`
      + fams.map(famChip).join('')
      + '<span class="grow"></span>'
      + (Object.values(of).some(v => active(v)) ? '<button class="ib" data-act="oclear" title="reset all filters">✕</button>' : '')
      + `<span class="dim">${l.length}/${all.length}</span>`
      + '</div><div class="frow">'
      + `<button data-act="ofadv" style="flex:0 0 auto" title="Aircraft, source, base, mission type, start time, difficulty and sort – multi-select with Ctrl/Cmd">${advOpen ? '▾' : '▸'} Filtri avanzati (${adv})</button>`
      + `<input type="search" data-chg="of" data-k="q" placeholder="search: code, target, callsign, base" value="${esc(of.q)}" style="flex:1 1 120px;min-width:120px">`
      + '</div>';
    if (advOpen) h += '<div class="fadb">'
      + opt('typ', [['', 'all aircraft'], ...[...new Set(all.flatMap(r => r.types))].map(t => [t, typ(t)])])
      + opt('src', [['', 'packages + offered'], ['planned', 'ordered packages'], ['new', 'offered packages']])
      + opt('base', [['', 'all bases'], ...[...new Set(all.flatMap(r => r.bases))].filter(Boolean).sort().map(b => [b, b])])
      + opt('t', [['', 'any start time'], ['30', 'start ≤ 30 min'], ['60', 'start ≤ 1 h'], ['120', 'start ≤ 2 h']])
      + opt('dif', [['', 'any difficulty'], ...[1, 2, 3, 4].map(n => [String(n), `${'★'.repeat(n)} ${n}`])])
      + opt('task', [...new Set(all.flatMap(r => r.tasks))].sort().map(t => [t, t]))
      + opt('sort', [['', 'sort by TOT'], ['near', 'sort by distance'], ['typ', 'sort by aircraft'], ['dif', 'sort by difficulty ↑'], ['difa', 'sort by difficulty ↓']])
      + '</div>';
    h += '</div>';
    h += '<div class="flegend"><span class="stars">★★☆☆</span> difficulty = SAM coverage · <span class="risk r2">⚔ 2</span> route risk</div>';
    if (!l.length) h += '<p class="note">Nothing matches right now: squadrons without free aircraft, fuel or ammo, no Su-25T at night – or change the filters.</p>';
    else {
      let rows = '';
      for (const r of l.filter(x => x.p)) {
        const op = open.has('p' + r.p.Id);
        rows += `<tr class="pk${sel?.t === 'p' && sel.id === r.p.Id ? ' sel' : ''}" data-pkg="${r.p.Id}" data-q="${esc(r.txt)}" data-act="pk" data-id="${r.p.Id}" title="${esc(r.p.Why)}">`
          + `<td class="mono">${hm(iso(r.tot))}<div class="rel">${pl(r.fl.length, 'flight')} · ${r.fl.reduce((a, x) => a + x.N, 0)} ac</div></td>`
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
        if (op) rows += r.q.El.map((e, i) => propRow(r, e, i)).join('');
      }
      h += `<table class="ftbl"><tr><th>TOT</th><th>No. · range</th><th>Package · elements</th><th></th></tr>${rows}</table>`;
    }
    const note = `One line per package – ▸ opens its elements, and the package under the pointer is the package on the map: its routes are drawn. "Select" commits an offered package as the staff would fly it – SEAD, jammer, escort and cover included – with you in the element you pick; "Jump in" takes over an airborne flight. Then Next through Plan, Weapons and Cartridge: the defaults are fine. ${W.Mp ? 'Multiplayer: "+ add" puts more flights into the same mission, ✕ hands one back to the AI.' : 'You can switch flights at any time; the AI flies the old one.'}`;
    return h + `<div class="fnote"><p class="note${noteOpen ? '' : ' clamp'}">${esc(note)}</p><button class="ib" data-act="fnote" title="${noteOpen ? 'Collapse note' : 'Read the full note'}">?</button></div>`;
  },

  plan: f => card(f),

  wpn(f) {
    const ed = editable(f), sta = S.Stations[f.Type] || {}, pre = S.Loads[f.Type] || [];
    const cur = f.Pyl || pre.find(p => p.Name === f.Load)?.Pyl || {};
    const wn = id => { const w = S.Wpn[id]; return !id ? '— empty —' : w ? (w[1] > 1 ? `${w[1]}× ${w[0]}` : w[0]) : id; };
    let h = `<h2>Loadout</h2><select data-chg="load" ${ed ? '' : 'disabled'} style="width:100%">${f.Pyl ? '<option selected>— custom loadout —</option>' : ''}${pre.map(p => `<option ${!f.Pyl && p.Name === f.Load ? 'selected' : ''}>${esc(p.Name)}</option>`).join('')}</select>`
      + (f.Pyl ? `<p class="why">${esc(f.Load) || '–'}</p>` : '');
    return h + pylonView(f, cur, sta, ed, wn) + `<p class="note">Each station lists everything a DCS loadout of this aircraft carries there; custom loadouts from the DCS mission editor (Saved Games\\DCS\\MissionEditor\\UnitPayloads) are added after restarting the campaign.${ed ? '' : ' <b>Flight is under way – can no longer be changed.</b>'}</p>`;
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
    if (a) h += a.filter(l => l.status !== 'ok').map(l => `<div class="msg ${l.status === 'warn' ? 'warn' : 'bad'}">${esc(l.text)}</div>`).join('') || '<div class="msg">Check: fuel, air defences and timing OK.</div>';
    if (W.You) return h + `<p class="note">The host generates the mission. In DCS take the slots of ${esc(f.Callsign)} (${esc(W.You)}).</p>` + preflight();
    return h + preflight();
  },
};
/// Crew per machine: single player "you" + AI; multiplayer each seat player or AI (click switches)
export const crew = f => (f.Crew || 'P').padEnd(f.N, 'K').slice(0, f.N);
export const crewSeg = f => `<span class="seg">${[...crew(f)].map((c, i) => W.Mp
  ? `<button data-act="crew" data-i="${i}" class="${c === 'P' ? 'on' : ''}" title="Player or AI">${i + 1} ${c === 'P' ? 'Player' : 'AI'}</button>`
  : `<button disabled class="${i ? '' : 'on'}">${i + 1} ${i ? 'AI' : 'You'}</button>`).join('')}</span>`;

/// Height above ground (ft) of a waypoint: MSL minus the terrain height under the point.
export const agl = p => Math.max(0, Math.round((p.Alt - (p.Gnd ?? 0)) / FT / 100) * 100);

let optsOpen = false, altMsl = false;
export const optsToggle = () => { optsOpen = !optsOpen; render(); };
export const altToggle = v => { altMsl = v === 'msl'; render(); };

const statusIcon = s => s === 'ok' ? '✓' : s === 'warn' ? '⚠' : '✕';
const statusClass = s => s === 'ok' ? '' : s === 'warn' ? 'warn' : 'bad';
const statusName = id => ({ fuel: 'Fuel', conflict: 'Conflict', airdefense: 'Air defence', weapons: 'Weapons', timing: 'Timing', takeoff: 'Takeoff', terrain: 'Terrain' })[id] || id;

export function checkBar(f) {
  if (assess.id !== f.Id || !assess.lines.length) return '';
  return `<div class="checkbar"><span class="check-k">CHECK</span>${assess.lines.map((l, i) => `<button class="check-entry ${statusClass(l.status)}" data-act="assess" data-i="${i}" title="${esc(l.text)}">${statusIcon(l.status)} ${esc(statusName(l.id))}</button>`).join('')}</div>`;
}

export function checkDlg(f, i = 0) {
  const lines = assess.id === f.Id ? assess.lines : [];
  return `<div class="card-h">Check · ${esc(f.Callsign)}</div><div class="nc-b">${lines.length ? lines.map((l, j) => `<div class="msg ${statusClass(l.status)}${j === i ? ' sel' : ''}">${esc(l.text)}</div>`).join('') : '<div class="msg dim">Check is loading…</div>'}</div><div class="nc-f"><span class="grow"></span><button data-act="dlgclose">Close</button></div>`;
}

function targetName(f) {
  const o = W.ob.get(f.Target) || W.un.get(f.Target) || (W.Convoys || []).find(c => c.Id === f.Target);
  return o?.Name || o?.What || tgtWp(f)?.Name || f.TargetKind || 'target';
}

/// Package elements on one time axis: the route is the subject, the other elements are context.
function packageTimeline(f, pk) {
  const all = W.Flights.filter(x => x.Pkg === f.Pkg && x.Route?.length);
  if (!all.length) return '';
  const starts = all.map(x => T(x.Takeoff)).filter(Boolean), ends = all.map(x => T(x.Land) || T(x.Tot) + 3600e3).filter(Boolean);
  const t0 = starts.length ? Math.min(...starts) : T(f.Tot), t1 = ends.length ? Math.max(...ends) : t0 + 3600e3, span = Math.max(1, t1 - t0);
  const why = f.Why || '', badge = risk(pk) || (/⚠|threat|air defense|fighter|SAM/i.test(why) ? `<span class="tag warn" title="${esc(why)}">threat note</span>` : '');
  const rows = all.slice().sort((a, b) => T(a.Tot) - T(b.Tot)).map(x => {
    const a = T(x.Takeoff), b = T(x.Land) || T(x.Tot) + 3600e3;
    const left = Math.max(0, Math.min(100, (a - t0) / span * 100)), width = Math.max(2, Math.min(100 - left, (b - a) / span * 100));
    const tot = Math.max(0, Math.min(100, (T(x.Tot) - t0) / span * 100));
    const act = x.Id === f.Id ? '' : `data-act="sel" data-t="f" data-id="${x.Id}"`;
    return `<div class="pt-row${x.Id === f.Id ? ' me' : ''}" ${act}><span class="pt-name mono">${esc(x.Callsign)}</span><span class="pt-task">${TASKG[x.Task] || '□'} ${esc(x.Task)}</span><span class="pt-track"><i style="left:${left}%;width:${width}%"></i><b style="left:${tot}%"></b></span><span class="pt-time mono">${hm(x.Tot)}</span></div>`;
  }).join('');
  return `<section class="ptimeline" title="${esc(why)}"><div class="pt-head"><span class="mono">#${pk?.Code ?? f.Pkg}</span><span>·</span>${chip(f.Task)}<span>·</span><span>${esc(targetName(f))}</span>${badge}</div><div class="pt-rows">${rows}</div></section>`;
}

/// Own flight: compact header, package context, optional settings, route and waypoint fuel.
export function card(f) {
  const r = rt(f), plan = editable(f), pk = W.pk.get(f.Pkg), q = W.sq.get(f.Sqn);
  const fuel = assess.id === f.Id ? assess.lines.find(l => l.id === 'fuel')?.data : null;
  let h = `<div class="fhead"><div><div class="cs">${esc(f.Callsign)}</div><div>${typ(f.Type)} ×${f.Alive} · ${chip(f.Task)} · <b>${esc(f.Status)}</b></div></div>`
    + `<div class="times"><span>Takeoff</span><span>Push</span><span>TOT</span><span>Landing</span><b>${hm(f.Takeoff)}</b><b>${hm(r.find(p => p.Kind === 'push')?.T)}</b><b class="tot" style="color:var(--accent)">${hm(f.Tot)}<span class="lock" title="TOT stays fixed when the route changes">🔒</span></b><b>${hm(f.Land)}</b></div></div>`;
  h += `<div class="fsub">Radio <span class="mono">${f.Freq.toFixed(2)} MHz</span>${f.Tacan ? ` · TACAN <span class="mono">${f.Tacan}X</span>` : ''} · ${esc(q?.Name ?? '')}${q ? ', ' + esc(baseName(q)) : ''}${f.Result ? ' · ' + esc(f.Result) : ''}</div>`;
  h += packageTimeline(f, pk);
  h += `<div class="lensbar"><button data-act="altlens" title="Set the threat lens to this route's target/station altitude AGL">Show threats at my altitude</button>${lay.altLens ? `<span class="lens-state">ALT ${Math.round(lay.alt / 1000)}k AGL</span>` : ''}</div>`;
  if (plan) {
    const tg = f.TargetKind === 'obj' && W.ob.get(f.Target), dmpi = tg && !['Recon', 'DEAD', 'SEAD'].includes(f.Task) && S.Parts[tg.Kind];
    h += `<div class="optbar"><span>${esc(f.Start)} · TOT ${hm(f.Tot)} · ${esc(crew(f))}</span><button data-act="popts">${optsOpen ? 'Hide options' : 'Edit options'}</button></div>`;
    if (optsOpen) h += '<div class="form plan-form">'
      + ((S.Variants[f.Type] ?? []).length > 1 ? `<span>Variant</span><span>${seg('mvar', f.Type, S.Variants[f.Type].map(t => [t, typ(t)]))}</span>` : '')
      + `<span>Takeoff</span><span class="seg">${Object.entries({ cold: 25, hot: 10, runway: 2, 'air start': -1e9 }).map(([s, m]) => { const left = Math.floor((T(f.Takeoff) - now()) / 60e3), no = f.Status === 'planned' && left < m;
          return `<button data-act="fstart" data-v="${s}" class="${s === f.Start ? 'on' : ''}" ${no ? `disabled title="takeoff in ${left} min – ${s} start needs ${m} min (move the TOT)"` : ''}>${s}</button>`; }).join('')}</span>`
      + (dmpi ? `<span>Aim</span><span class="seg">${[-1, ...dmpi.map((_, i) => i)].map(i => `<button data-act="fpart" data-v="${i}" class="${i === f.Part ? 'on' : ''}" title="${i < 0 ? 'AI picks: runway first, then shelters / the fuller store' : 'aim point'}">${i < 0 ? 'Auto' : esc(dmpi[i])}</button>`).join('')}</span>` : '')
      + `<span>TOT</span><span><input class="hm" data-chg="tot" value="${esc(hm(f.Tot))}" maxlength="5" inputmode="numeric" placeholder="HH:MM" title="Zulu, 24 h - the arrow keys adjust by 5 minutes, with Shift by 1"></span>`
      + `<span>Crew</span><span>${crewSeg(f)} <button class="ib" data-act="crewn" data-v="-1" title="one aircraft fewer – it stays with the squadron" ${f.N > 1 ? '' : 'disabled'}>−</button><button class="ib" data-act="crewn" data-v="1" title="one more aircraft from the squadron">+</button></span></div>`;
  }
  h += `<div class="wp-head"><h2>Waypoints</h2>${seg('palt', altMsl ? 'msl' : 'agl', [['agl', 'AGL'], ['msl', 'MSL']])}</div>`;
  h += '<table class="wpt"><tr><th>#</th><th>Point</th><th>Time</th><th>HDG · DST NM</th><th>Alt ft</th><th>KT</th><th>Fuel lb</th><th></th></tr>';
  r.forEach((p, i) => {
    const mid = i > 0 && i < r.length - 1, kind = wpk(f.Type, p.Kind), prev = r[i - 1];
    const dx = prev ? p.X - prev.X : 0, dz = prev ? p.Z - prev.Z : 0;
    const hdg = prev ? (Math.atan2(dz, dx) * 180 / Math.PI + 360) % 360 : null, dst = prev ? Math.hypot(dx, dz) / NM : null;
    const wf = fuel?.wps?.[i], alt = altMsl ? Math.round(p.Alt / FT / 100) * 100 : agl(p);
    const fuelText = wf ? (wf.fuelLb >= 10000 ? (wf.fuelLb / 1000).toFixed(1) + 'k' : Math.round(wf.fuelLb)) : '–';
    const fuelTitle = wf ? `${Math.round(wf.fuelLb)} lb · ${Math.round(wf.minutes)} min remaining` : '';
    const add = plan && i < r.length - 1 ? `<button class="ib" data-act="wpadd" data-i="${i}" title="insert a waypoint after ${i} (middle of the leg – then drag it on the map)">+</button>` : '';
    const del = plan && mid && !['target', 'orbit', 'orbit2'].includes(p.Kind) ? `<button class="ib" data-act="wpdel" data-i="${i}" title="delete waypoint">✕</button>` : '';
    h += `<tr><td>${i}</td><td>${esc(p.Name || kind)}${p.Name && p.Kind !== 'nav' && kind !== p.Name ? ` <span class="dim">${kind}</span>` : ''}</td><td class="mono">${hm(p.T)}</td><td class="mono">${prev ? `${Math.round(hdg)}° · ${dst.toFixed(0)}` : '–'}</td>`
      + (plan && mid ? `<td><input type="number" step="500" data-chg="wpalt" data-i="${i}" data-alt="${altMsl ? 'msl' : 'agl'}" value="${alt}"></td><td><input type="number" step="10" data-chg="wpspd" data-i="${i}" value="${Math.round(p.Spd / KT)}"></td>`
        : `<td class="mono">${alt}</td><td class="mono">${Math.round(p.Spd / KT)}</td>`)
      + `<td class="fuel mono" title="${esc(fuelTitle)}">${fuelText}</td><td><span class="wpt-act">${del}${add}</span></td></tr>`;
  });
  h += '</table>';
  if (plan) { h += '<p class="note">Map: drag waypoints · Alt+click inserts · right-click deletes. TOT stays fixed.</p>'; check(f); }
  return h;
}
/// get the check (fuel, air defence, timing) once the route or the situation minute changed
export function check(f) { checkFlight(f); }
