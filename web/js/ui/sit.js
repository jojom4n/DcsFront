import { repOpen } from './../main.js';
import { $, KIND, S, T, UP, W, ago, bar, day, esc, hm, kv, now, own, pct, sel } from './../state.js';

// the air campaign phases the commander can force, plus Auto
export const PRIO = [['OCA', 'Airbases (OCA)'], ['DEAD', 'Air defences (DEAD)'], ['Strike', 'Command, depots, industry'], ['Interdiction', 'Supply lines'], ['Antiship', 'Warships (anti-ship)'], ['BAI', 'Troops behind the front'], ['CAS', 'Close air support']];

/// The situation wall: what the war looks like, what the staff is doing, what it needs from you.
export function sit() {
  const c = W.Cmd, mine = W.Units.filter(own), foe = W.Units.filter(u => !own(u)), x = W.Wx;
  const avg = (l, k) => l.length ? l.reduce((a, u) => a + u[k], 0) / l.length : 0;
  const nw = (W.News || []).map(l => l.split('|')), d0 = nw.length ? nw[nw.length - 1][0].slice(0, 10) : '';
  let h = nw.length ? `<h2>Front Line Daily <span class="dim">${day(nw[nw.length - 1][0])}</span></h2>` + nw.filter(n => n[0].startsWith(d0)).reverse().map((n, i) => `<div class="news${i ? '' : ' top'}"><b>${esc(n[1])}</b><span><span class="mono">${hm(n[0])}Z</span> · ${esc(n[2])}</span></div>`).join('') : '';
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
  h += `<h2>Weather</h2><div class="wxl"><span><b>${Math.round(x.Cloud * 100)} %</b> at ${Math.round(x.Base / 304.8 / 100) * 100} ft</span><span>Wind <b>${String(Math.round(x.WindDir) % 360).padStart(3, '0')}°/${Math.round(x.Wind / 0.514444)} kt</b></span><span><b>${Math.round(x.Temp)} °C</b> · QNH ${Math.round(x.Qnh * 1.33322)}</span>${x.Vis < 8000 ? `<span>Vis <b>${Math.round(x.Vis / 1000)} km</b></span>` : ''}</div>`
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
    + `<div><span>Aircraft ready</span><b>${ac}/${size}</b><small>${W.Flights.filter(f => own(f) && (UP.includes(f.Status))).length} flights airborne · ${lost} lost</small></div>`
    + `<div><span>Air contacts</span><b>${W.Flights.filter(f => f.Src).length}</b><small>Radar / AWACS</small></div></div>`;
  const tg = W.Objs.filter(o => !own(o) && o.Side !== 'None').sort((a, b) => a.Kind.localeCompare(b.Kind) || a.Name.localeCompare(b.Name));
  const aimed = new Set(W.Pkgs.filter(p => p.TargetKind === 'obj').map(p => p.Target));
  h += `<h2>Known targets <span class="dim">(${tg.length})</span></h2><table><tr><th>Target</th><th>Type</th><th>Condition</th><th>Seen</th></tr>`
    + tg.map(o => `<tr class="click${sel?.t === 'o' && sel.id === o.Id ? ' sel' : ''}" data-act="sel" data-t="o" data-id="${o.Id}"><td>${aimed.has(o.Id) ? '✈ ' : ''}${esc(o.Name)}</td><td class="dim">${KIND[o.Kind]}${o.Sys ? ' ' + esc(o.Sys) : ''}</td><td>${bar(o.Health)}</td><td class="dim">${o.Seen ? ago(o.Seen) : ''}</td></tr>`).join('') + '</table>';
  return h;
}
