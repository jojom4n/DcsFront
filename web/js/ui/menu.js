import { towns, units } from './../map/layers.js';
import { newc } from './../main.js';
import { label, map } from './../map/map.js';
import { $, ATTACK, DEFTASK, FT, KIND, NM, S, T, TYP, UKIND, W, ago, api, bar, chip, day, deckable, dlg, dtg, editable, esc, fname, form, hm, item, join, kv, now, own, pct, put, saveSel, sel, setSaveSel, sideName, st, typ } from './../state.js';
import { render } from './shell.js';
import { pl, takeable } from './kit.js';
export let saves = [];                   // the save list of the menu

// ---------- The selection card: what the map pointer picked ----------

export function info() {
  const el = $('#info'), o = item(sel);
  if (!o || st.screen !== 'map') { el.hidden = true; el._h = ''; return; }
  el.hidden = false;
  el.dataset.side = sel.t === 'n' ? ['None', 'Red', 'Blue'][W.Owners[o.Id]] : o.Side;
  put(el, '<button class="ib" data-act="unsel" title="Clear selection (Esc)">✕</button>' + INFO[sel.t](o));
}

export function attackForm(kind, id, def) {
  if (W.You) return '';                                                     // the host plans the packages
  const task = form.task || def, role = task === 'DEAD' ? 'Strike' : task;
  const sq = W.Sqns.filter(q => own(q) && q.Roles.includes(role) && q.Ac > 0);
  return `<h2 style="margin-top:12px">Plan an attack</h2><div class="row"><select data-chg="ptask">${ATTACK.map(t => `<option ${t === task ? 'selected' : ''}>${t}</option>`).join('')}</select>`
    + `<select data-chg="psqn" style="flex:1;min-width:0"><option value="">Squadron: auto</option>${sq.map(q => `<option value="${q.Id}" ${String(q.Id) === form.sqn ? 'selected' : ''}>${esc(q.Name)} (${typ(q.Type)}, ${q.Ac} ready)${q.Player ? ' ★' : ''}</option>`).join('')}</select></div>`
    + `<div class="btnrow" style="margin-top:4px"><button class="go" data-act="pkg" data-kind="${kind}" data-id="${id}" data-task="${task}">Create package</button><span class="note" style="margin:5px 0 0">★ = playable, then take it over under "Flight"</span></div>`;
}

export const INFO = {
  u(u) {
    const age = u.Seen ? (now() - T(u.Seen)) / 3600e3 : 99;
    if (!own(u)) return `<h3 class="${u.Side}">${esc(u.Name)}</h3><div class="dim">${UKIND[u.Kind]} · seen ${u.Seen ? ago(u.Seen) : '?'} (${esc(u.Why)})</div>`
      + kv([['est. strength', `${bar(u.Str)} ${pct(u.Str)}`], ['Report', `<span class="tag">${age < 3 ? 'confirmed' : age < 12 ? 'probable' : 'suspected'}</span>`]]) + attackForm('unit', u.Id, 'BAI');
    const to = u.Path.length ? S.Nodes[u.Path[u.Path.length - 1]].Name : '', dp = W.ob.get(u.Dp);
    return `<h3 class="${u.Side}">${esc(u.Name)}</h3><div class="dim">${UKIND[u.Kind]} · ${u.Veh} vehicles (${esc(u.Template)})</div>`
      + kv([['Strength', `${bar(u.Str)} ${pct(u.Str)}`], ['Ammo', `${bar(u.Supply)} ${pct(u.Supply)}`], ['Fuel', `${bar(u.Fuel)} ${pct(u.Fuel)}`],
        ['Supply line', u.Line > 0 ? `${bar(u.Line)} ${pct(u.Line)}` : '<span class="warn">cut off</span>'], ['Morale', `${bar(u.Morale)} ${pct(u.Morale)}`], ['Dug in', `${bar(u.Dig)} ${pct(u.Dig)}`],
        ['Order', `<b>${esc(u.Order)}</b>${to ? ' → ' + esc(to) : ''}`], dp && ['Depot', esc(dp.Name)]])
      + (u.Why ? `<p class="why">${esc(u.Why)}</p>` : '');
  },
  o(o) {
    const h = `<h3 class="${o.Side}">${esc(o.Name)}</h3><div class="dim">${o.BaseId < 0 ? 'Aircraft carrier' : KIND[o.Kind]}${o.Sys && o.BaseId >= 0 ? ' ' + esc(o.Sys) : ''} · ${sideName(o.Side)}${o.Decoy ? ' · <span class="warn">decoy</span>' : ''}</div>`;
    const rows = [['Condition', `${bar(o.Health)} ${pct(o.Health)}${o.Claim ? ' <span class="warn">claimed – unconfirmed, needs recon</span>' : ''}`]], b = o.Kind === 'Airbase' && S.Bases.find(b => b.Id === o.BaseId);
    if (b) rows.push(['Runway heading', `${esc(b.Rwy)} · ${Math.round(b.RwyHdg)}°`]);
    const pn = S.Parts[o.Kind];                                               // parts (own, otherwise only after recon/report)
    if (pn && (o.Parts || own(o))) pn.forEach((n, i) => { const v = o.Parts ? o.Parts[i] : o.Health; rows.push(['· ' + n, `${bar(v)} ${pct(v)}${n === 'Runway' && v < 0.4 ? ' <span class="warn">closed</span>' : ''}`]); });
    if (o.Kind === 'Sam') rows.push(['Range', `${own(o) ? '' : 'approx. '}${Math.round(o.Range / NM)} NM · up to ${Math.round(o.MaxAlt / FT / 1000)}k ft AGL${own(o) ? ` · ${o.Missiles} missiles` : ''}${o.Quiet ? ' · <span class="warn">radar off</span>' : ''}`]);
    if (own(o) && (o.Cap > 0 || o.Stock > 0)) {
      const t = v => o.Cap > 0 ? `${bar(v / o.Cap)} ${Math.round(v)} / ${Math.round(o.Cap)} t` : `${Math.round(v)} t`;
      rows.push(['Ammo', t(o.Stock)]);
      if (o.Kind !== 'Factory') rows.push(['Fuel', t(o.Fuel)]);
    }
    if (o.Arms) rows.push(['Weapons', Object.entries(o.ArmsFull || {}).map(([c, n]) => `<span class="${(o.Arms[c] || 0) < n * 0.25 ? 'warn' : ''}">${c} ${o.Arms[c] || 0}/${n}</span>`).join(' · ') || '–']);
    if (own(o) && o.Flow > 1) rows.push(['Supply', `~${Math.round(o.Flow)} t/day`]);
    const sq = W.Sqns.filter(q => q.Base === o.Id);
    if (sq.length) rows.push(['Squadrons', sq.map(q => `${esc(q.Name)} <span class="dim">(${typ(q.Type)}${own(q) ? ', ' + q.Ac + ' ready' : ''})</span>`).join('<br>')]);
    if (own(o)) return h + kv(rows);
    if (o.Seen) rows.push(['Seen', `${ago(o.Seen)} <span class="dim">${esc(o.Src)}</span>`]);
    const pk = W.Pkgs.filter(p => p.TargetKind === 'obj' && p.Target === o.Id);
    if (pk.length) rows.push(['Planned', pk.map(p => `<b class="mono">#${p.Code}</b> ${esc(p.Task)} ${esc(p.Name)} (TOT ${hm(p.Tot)})`).join('<br>')]);
    return h + kv(rows) + attackForm('obj', o.Id, DEFTASK[o.Kind] || 'Strike');
  },
  f(f) {
    if (f.Src) return `<h3 class="${f.Side}">Air contact</h3>` + kv([['Count', `${f.N} aircraft`], ['Altitude MSL', `approx. ${Math.round(f.Alt / FT / 1000)}k ft`], ['Reported', `${esc(f.Src)}${f.Takeoff ? ' · ' + ago(f.Takeoff) : ''}`]]);
    const inPlan = !!W.Plans?.[f.Id] || (f.Id === W.pf?.Id && !/landed|lost|cancelled/.test(f.Status));
    const pk = inPlan ? null : W.pk.get(f.Pkg), q = inPlan ? null : W.sq.get(f.Sqn);
    let h = `<h3 class="${f.Side}"><span class="mono">${esc(f.Callsign)}</span>${f.Player ? ` <span class="tag">${W.Mp ? esc(f.Owner || 'open slot') : 'your flight'}</span>` : ''}</h3><div>${typ(f.Type)} ×${f.Alive}/${f.N} · ${chip(f.Task)} · <b>${esc(f.Status)}</b></div>`
      + kv([
        ...(!inPlan ? [
          ['Squadron', esc(q?.Name ?? '')],
          ['Times', `<span class="mono">Takeoff ${hm(f.Takeoff)} · TOT ${hm(f.Tot)} · Landing ${hm(f.Land)}</span>`],
          ['Package', pk ? `<b class="mono">#${pk.Code}</b> ${esc(pk.Task)}${pk.Name ? ' · ' + esc(pk.Name) : ''}` : '–']
        ] : []),
        ['Loadout', esc(f.Load) || '–'],
        ...(!inPlan ? [
          ['Radio', `<span class="mono">${f.Freq.toFixed(2)} MHz${f.Tacan ? ` · TACAN ${f.Tacan}X` : ''}</span>`]
        ] : []),
        f.Result && ['Result', esc(f.Result)]
      ]);
    if (f.Why) h += `<p class="why">${esc(f.Why)}</p>`;
    if (takeable(f)) h += `<div class="btnrow"><button class="go" data-act="take" data-id="${f.Id}">${f.Player ? 'Claim this flight' : f.Status === 'planned' ? 'Take this flight' : 'Take over (air start)'}</button></div>`;
    if (editable(f)) h += '<p class="note">Route: drag waypoints · Alt+click on the line = insert · right-click = delete</p>';
    return h;
  },
  c(c) {
    if (c.Navy) return `<h3 class="${c.Side}">${esc(c.What)}</h3>` + kv([['Ships', `${c.Trucks} · ${c.Types.map(typ).join(', ')}`], ['Air defence', `${Math.round(c.Range / NM)} NM`], c.Missiles >= 0 && ['Anti-ship missiles', c.Missiles], own(c) && ['Home port', esc(c.To)]])
      + (own(c) ? '' : '<p class="why">Enemy surface group – strike it with anti-ship missiles (Harpoon, Kh-31A, Kh-35) from outside its air defence.</p>');
    const items = c.Ship ? 'holds' : c.Rail ? 'wagons' : 'trucks';
    return `<h3 class="${c.Side}">${esc(c.What)}</h3>` + kv([['Size', `${c.Trucks} ${items}`], ['Destination', esc(c.To)], c.Troops ? ['Carrying', esc(c.Troops)] : c.Tons >= 0 && ['Cargo', `ammo ${Math.round(c.Tons)} t · fuel ${Math.round(c.Fuel)} t`]])
      + (own(c) ? '' : '<p class="why">Enemy supply – a worthwhile interdiction target.</p>');
  },
  n(n) {
    const ow = ['None', 'Red', 'Blue'][W.Owners[n.Id]], near = W.Units.filter(u => Math.hypot(u.X - n.X, u.Z - n.Z) < 4000);
    return `<h3 class="${ow}">${esc(n.Name)}</h3><div class="dim">Town · ${sideName(ow)}${n.Key === n.Id ? ' · key town' : ''}</div>`
      + (near.length ? '<div class="row">' + near.map(u => `<span class="tag ${u.Side}" data-act="sel" data-t="u" data-id="${u.Id}" style="cursor:pointer">${esc(u.Name)}</span>`).join('') + '</div>' : '');
  },
};

// ---------- Main menu, new campaign ----------

export function getSaves() { api('saves').then(l => { saves = l; setSaveSel(Math.max(0, l.findIndex(s => !s.Current))); render(); }).catch(() => { }); }
/// A campaign name out of a save file name (the menu shows names, not file names).
export const sname = f => String(f || '').replace(/\.json$/, '');

/// force curve: own share of ground strength, aircraft and SAM sites per day (50 % = even)
export function ratioSvg(H) {
  if (!H || H.length < 2) return '<span class="dim">chart from day 2</span>';
  const me = W.Player === 'Blue' ? 'Blue' : 'Red', foe = me === 'Blue' ? 'Red' : 'Blue', w = 280, h = 64;
  const ser = [['G', 'Ground', 'var(--ok)'], ['A', 'Air', 'var(--blue)'], ['S', 'Air defense', 'var(--warn)']];
  const share = (p, k) => p[me + k] + p[foe + k] > 0 ? p[me + k] / (p[me + k] + p[foe + k]) : 0.5;
  const x = i => (4 + i * (w - 8) / (H.length - 1)).toFixed(1), y = v => (h - 4 - v * (h - 8)).toFixed(1);
  return `<svg width="${w}" height="${h}" style="display:block;background:rgba(255,255,255,.03)"><line x1="0" x2="${w}" y1="${y(.5)}" y2="${y(.5)}" stroke="var(--none)" stroke-dasharray="3 3" stroke-width=".7"/>`
    + ser.map(([k, , c]) => `<path d="${H.map((p, i) => (i ? 'L' : 'M') + x(i) + ',' + y(share(p, k))).join('')}" stroke="${c}" fill="none" stroke-width="1.6"/>`).join('') + '</svg>'
    + ser.map(([k, t, c]) => `<span style="color:${c}">■</span> ${t} ${pct(share(H[H.length - 1], k))}`).join(' &nbsp;') + ` <span class="dim">· own share, ${H.length} days</span>`;
}
export const CVS = [['CVN_75', 'Supercarrier (CVN-75 Truman)'], ['Stennis', 'Stennis (no module)'], ['Tarawa', 'Tarawa (LHA, the Harriers)'], ['', 'no carrier']];
export const PCT = [50, 75, 100, 125, 150].map(v => [v, v + ' %']);
export const DIFF = [['Air', 'Air', PCT], ['Ground', 'Ground', PCT], ['Sam', 'Air defense', PCT], ['Skill', 'Pilots', [[-1, 'Rookie'], [0, 'Normal'], [1, 'Veteran'], [2, 'Ace']]], ['Supply', 'Supply', PCT]];

/// The main menu: an operation cover sheet - stamp, day plate, the archive as a card wall.
export function screen() {
  const el = $('#screen');
  if (st.screen === 'map') return put(el, '');
  const hasWar = !W.Nowar;
  const d = hasWar ? Math.floor((now() - T(W.Start)) / 864e5) + 1 : 0, c = hasWar ? W.Cmd : null;
  if (st.screen === 'menu') {
    const sv = saves[saveSel], hasArch = saves.some(x => !x.Current), canLoad = hasArch && !(sv && sv.Current), keys = S.Nodes.filter(n => n.Key === n.Id);
    const mineK = hasWar ? keys.filter(n => W.Owners[n.Id] === (W.Player === 'Blue' ? 2 : 1)).length : 0, sq = hasWar ? W.Sqns.filter(own) : [];
    return put(el, `<div class="scr menu"><div class="m-stamp">FRAG ORDER 001<br>${esc(S.Setup).toUpperCase()}</div><div class="menu-l"><div class="brand-xl"><img src="icon.svg" alt="">DcsFront</div>
      <div class="m-day">${hasWar ? `<b class="mono">${d}</b><span>day of the war · ${dtg(W.Time)}</span>` : '<b class="mono">—</b><span>no war on the board</span>'}</div>
      <div class="tagline">Dynamic war${S.Setup ? ` <em>·</em> ${esc(S.Setup)}` : ''}</div>
      <button class="mi primary" data-act="cont" ${hasWar || W.Save ? '' : 'disabled'}><b>Continue</b><span>${hasWar ? `Day ${d} · ${day(W.Time)} ${hm(W.Time)} · ${sideName(W.Player)} · Phase ${c.Phase} ${esc(S.Phases[c.Phase])}` : W.Save ? `Saved war: ${esc(sname(W.Save))} · ${esc(String((saves.find(x => x.File === W.Save) || {}).T || '').slice(0, 16).replace('T', ' '))}` : 'no campaign running'}</span></button>
      <button class="mi" data-act="newc"><b>New campaign</b><span>Theatre, side, fog of war, seed</span></button>
      <button class="mi" data-act="loadsel" ${canLoad ? '' : 'disabled'}><b>Load save</b><span>${canLoad ? esc(sv.File) : hasArch ? 'pick an older save on the right' : 'no saved campaigns'}</span></button>
      <div class="menu-foot">${hasWar ? 'Campaign running' : 'No campaign running'} · ${esc(location.host)}<br>Saves %LOCALAPPDATA%\\DcsFront\\saves · autosave every minute<br>Missions Saved Games\\DCS\\Missions\\Campaign</div></div>
      <div class="menu-r"><div class="card"><div class="card-h">Campaign archive</div><div class="saves">${saves.length ? saves.map((x, i) => `<div class="save ${i === saveSel ? 'sel' : ''}" data-act="save" data-i="${i}"><b>${esc(x.Name)}</b><span>${esc(x.Setup)} · day ${x.Day}</span><span>${x.Current ? 'current war' : 'saved war'}</span><span>saved ${esc(String(x.T).slice(0, 16).replace('T', ' '))}</span><button class="ib" data-act="delsave" data-file="${esc(x.File)}" data-cur="${x.Current ? '1' : ''}" title="Delete this campaign">✕</button></div>`).join('') : '<div class="dim" style="padding:6px 0">No saved campaigns yet.</div>'}</div></div>
      ${hasWar ? `<div class="card"><div class="card-h">Current war</div><div class="sdet"><span>War clock</span><span class="mono">Day ${d} · ${day(W.Time)} ${hm(W.Time)}</span>
        <span>Side</span><span>${sideName(W.Player)}${W.Fog ? ' · fog of war' : ''}</span><span>Phase</span><span>${c.Phase} ${esc(S.Phases[c.Phase])}</span>
        <span>Front</span><span>${mineK} of ${keys.length} key towns held</span>${W.Over ? `<span>Result</span><span class="warn">${esc(W.Over)}</span>` : ''}
        <span>Campaign</span><span><b>${esc(sname(W.Save))}</b> <button data-act="rename">Name</button></span>
        <span>Force ratio</span><span>${ratioSvg(W.History)}</span>
        <span>Own forces</span><span>${W.Units.filter(own).length} ground units · ${sq.reduce((a, q) => a + q.Ac, 0)} aircraft ready</span><span>Losses</span><span>${sq.reduce((a, q) => a + q.Lost, 0)} aircraft</span>
        <span>Latest reports</span><span>${W.Events.slice(-3).reverse().map(e => `<span class="mono dim">${hm(e.T)}</span> ${esc(e.Text)}`).join('<br>')}</span></div></div>`
        : hasArch ? '<div class="card"><div class="card-h">Saved campaign</div><div class="sdet"><span>Load</span><span>Pick a campaign in the list and load it.</span></div></div>'
        : '<div class="card"><div class="card-h">No campaign</div><div class="sdet"><span>Status</span><span>No campaign is running.</span><span>Next</span><span>Start a new campaign or load a saved one.</span></div></div>'}
      </div></div>`);
  }
  const n = newc, steps = ['Theatre', 'Options', 'Air forces', 'Begin'], set = S.Setups.find(x => x.Id === n.set) || S.Setups[0];
  let b = '';
  if (n.step === 0) b = S.Setups.map(x => { const bad = (x.Errors || []).length; return `<button class="theater ${x.Id === set.Id ? 'sel' : ''}" data-act="nset" data-v="${x.Id}" ${x.Installed && !bad ? '' : 'disabled'}><span class="ph"><img src="img/thumbs/${esc(x.Id)}.png" alt="" loading="lazy" onerror="this.style.display='none'"></span><div><b>${esc(x.Name)}</b><br><span class="dim">${!x.Installed ? `Map ${esc(x.MapName)} is not installed in DCS.` : bad ? esc(x.Errors.join(' · ')) : esc(x.Text)}</span></div></button>`; }).join('')
    + `<div class="sides">${[['Blue', set.BlueText, `Pilot and commander. Playable: ${set.Play.map(t => TYP[t] || t).join(', ')}.`], ['Red', set.RedText, 'Commander only: plan packages, set the phase, follow the war.']].map(([s, t, x]) => `<button class="side ${s} ${n.side === s ? 'sel' : ''}" data-act="nside" data-v="${s}"><b>${esc(t)}</b><span>${esc(x)}</span></button>`).join('')}</div>`;
  if (n.step === 1) b = `<div class="opt" data-act="nfog"><input type="checkbox" ${n.fog ? 'checked' : ''} style="margin-top:3px"><b>Fog of war</b><span>The enemy is shown only where radar, AWACS, recon and ground troops can see him. Detected SAM sites relocate, some are decoys.</span></div>`
    + (set.Cv ? `<div class="opt" style="cursor:default"><i></i><b>Aircraft carrier</b><span><div class="row">${CVS.map(([v, t]) => `<button class="${n.cv === v ? 'on' : ''}" data-act="ncv" data-v="${v}" ${v === 'CVN_75' && !S.Supercarrier ? 'disabled' : ''}>${t}</button>`).join('')}</div>Each deck takes the aircraft its flight deck can handle: F/A-18C and F-14B on the catapult ship, the AV-8B and the helicopters on the Tarawa (LHA) – the squadrons of the other kind stay on land. Two squadrons at most per deck. Supercarrier requires the DCS module${S.Supercarrier ? '' : ' (not installed)'}.</span></div>` : '')
    + `<div class="opt" style="cursor:default"><i></i><b>Difficulty</b><span><div class="row diff">${DIFF.map(([k, t, o]) => `<label>${t}<select data-chg="ndiff" data-k="${k}">${o.map(([v, l]) => `<option value="${v}" ${n[k] === v ? 'selected' : ''}>${l}</option>`).join('')}</select></label>`).join('')}</div>Enemy strength and skill, like the BMS campaign options. Ground above 100 %: your own units start weaker.</span></div>`
    + `<div class="opt" style="cursor:default"><i></i><b>Start time</b><span><div class="row"><input type="time" data-chg="nstart" value="${esc(n.start)}" style="width:120px"></div>Local time when the war begins (day 1). Darkness 19:00–07:00.</span></div>`
    + `<div class="opt" style="cursor:default"><i></i><b>Seed</b><span><div class="row"><input type="number" data-chg="nseed" value="${esc(n.seed)}" placeholder="random" style="width:120px"><button data-act="nroll">Roll</button></div>Same seed = same course of the war, given the same decisions.</span></div>`;
  if (n.step === 2) {   // air forces: pick a pattern per squadron (own DCS modules)
    const sq = n.sq ??= set.Air.map(q => ({ ...q }));
    const opts = t => (S.Types.some(x => x.Type === t) ? '' : `<option value="${esc(t)}" selected>${esc(typ(t))}</option>`)
      + [['Player aircraft', true], ['AI only', false]].map(([g, f]) => `<optgroup label="${g}">${S.Types.filter(x => x.Fly === f).map(x => `<option value="${esc(x.Type)}" ${x.Type === t ? 'selected' : ''}>${esc(typ(x.Type))}</option>`).join('')}</optgroup>`).join('');
    const fields = set.Fields || [];
    b = ['Blue', 'Red'].map(s => `<div class="sqh"><b class="${s}">${esc(s === 'Blue' ? set.BlueText : set.RedText)}</b><span class="grow"></span><button data-act="nsqa" data-v="${s}">+ Squadron</button></div>`
      + sq.map((q, i) => q.Side !== s ? '' : `<div class="sqr"><select data-chg="nsqt" data-i="${i}">${opts(q.Type)}</select><input data-chg="nsqn" data-i="${i}" value="${esc(q.Name)}">`
        + `<select data-chg="nsqb" data-i="${i}" ${q.Carrier ? 'disabled' : ''}><option value="">${q.Base ? '' : 'place automatically'}</option>${fields.map(f => `<option value="${esc(f)}" ${f === q.Base ? 'selected' : ''}>${esc(f)}</option>`).join('')}</select>`
        + (set.Cv && q.Side === 'Blue' && deckable(q.Type, n.cv) ? `<button class="${q.Carrier ? 'on' : ''}" data-act="nsqd" data-i="${i}" title="Embark on the carrier">deck</button>` : '')   // the ship carries the carrier side's squadrons
        + `<span class="cnt"><button data-act="nsqc" data-i="${i}" data-v="-1">−</button><span class="mono">${q.N}</span><button data-act="nsqc" data-i="${i}" data-v="1">+</button></span><button data-act="nsqx" data-i="${i}" title="Remove squadron">✕</button></div>`).join('')).join('')
      + `<p class="note">Choose the aircraft each side flies – swap in the modules you own, move a squadron to another airfield of the map or put it on the carrier deck. A new type flies its usual roles; an airfield of the other side brings the squadron to the nearest own field.</p>`;
  }
  if (n.step === 3) b = `<div class="sdet" style="padding:0"><span>Theatre</span><span>${esc(set.Name)}</span><span>Side</span><span class="${n.side}">${n.side === 'Blue' ? esc(set.BlueText) : esc(set.RedText) + ' (commander only)'}</span><span>Fog of war</span><span>${n.fog ? 'on' : 'off'}</span>${set.Cv ? `<span>Aircraft carrier</span><span>${CVS.find(c => c[0] === n.cv)[1]}</span>` : ''}<span>Difficulty</span><span>${DIFF.map(([k, t, o]) => `${t} ${o.find(x => x[0] === n[k])[1]}`).join(' · ')}</span><span>Air forces</span><span>${['Blue', 'Red'].map(s => `${s} ${(n.sq || set.Air).filter(q => q.Side === s).length} squadrons`).join(' · ')}</span><span>Seed</span><span class="mono">${esc(n.seed) || 'random'}</span></div>`
    + (hasWar ? `<p class="note warn" style="margin-top:14px">The current war (day ${d}) keeps its own save file and can be loaded again from the menu.</p>` : '<p class="note warn" style="margin-top:14px">No campaign is running – this starts a fresh one.</p>');
  put(el, `<div class="scr newc"><div class="card nc"><div class="card-h">New campaign<span class="steps">${steps.map((s, i) => `<span class="${i === n.step ? 'on' : ''}">${i + 1} ${s}</span>`).join('')}</span></div><div class="nc-b">${b}</div>
    <div class="nc-f"><button data-act="ncancel">Cancel</button><span class="grow"></span>${n.step ? '<button data-act="nback">Back</button>' : ''}${n.step < 3 ? '<button class="on" data-act="nnext">Next</button>' : '<button class="go" data-act="ngo">Start the war</button>'}</div></div></div>`);
}

export function flyDlg(r) {
  dlg(`<div class="card-h">Mission generated</div><div class="nc-b"><p class="mono"><b>${esc(fname(r.File))}</b><br><span class="dim">${esc(r.File)}</span></p>`
    + `<p>Mission start ${hm(r.Start)} · schedule: ${pl(r.Flights, 'flight')} · ${pl(r.Units, 'ground unit')} · ${pl(r.Sites, 'site')} – they spawn in DCS as soon as they come near you.</p>`
    + (r.Notes.length ? `<p class="warn">${r.Notes.map(esc).join('<br>')}</p>` : '')
    + (W.Mp ? '<p>Multiplayer: if the server is already running a campaign mission, it loads this one by itself. Otherwise: <b>Multiplayer</b> → <b>New Server</b> → folder <b>Campaign</b> → this file.</p>' : '')
    + '<p>In DCS: <b>Mission</b> → folder <b>Campaign</b> → open the file → fly. The war clock waits for DCS and then follows DCS time. The kneeboard (sitrep, tasking, map) is in the mission. When the mission ends, the campaign takes over again.</p></div>'
    + '<div class="nc-f"><span class="grow"></span><button class="on" data-act="dlgclose">OK</button></div>');
}
