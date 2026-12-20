// DcsFront - the logistics ledger: how much is coming in, what is stored where, what is
// moving and what is starving. The plates at the top answer "am I being strangled?"
// without scrolling; every row selects its object on the map.
import { KIND, W, bar, esc, own, pct } from './../state.js';

export function log() {
  const ob = W.Objs.filter(o => own(o) && ['Depot', 'Factory', 'Port', 'Airbase'].includes(o.Kind)).sort((a, b) => a.Kind.localeCompare(b.Kind) || a.Name.localeCompare(b.Name));
  const co = W.Convoys.filter(own), low = W.Units.filter(own).sort((a, b) => Math.min(a.Supply, a.Fuel) - Math.min(b.Supply, b.Fuel)).slice(0, 15);
  const cut = W.Units.filter(u => own(u) && u.Line <= 0).length, gates = W.Gates.filter(g => g.Open).length;
  const tons = co.reduce((a, c) => a + (c.Troops ? 0 : c.Tons), 0), fuel = co.reduce((a, c) => a + (c.Troops ? 0 : c.Fuel), 0);
  const stock = ob.filter(o => o.Kind === 'Depot').reduce((a, o) => a + o.Stock, 0);

  let h = `<div class="kpi c4">`
    + `<div><span>Railway gates</span><b class="${gates === W.Gates.length ? '' : 'warn'}">${gates}/${W.Gates.length}</b><small>all open = full inflow</small></div>`
    + `<div><span>Ammo in depots</span><b>${Math.round(stock)} t</b><small>${ob.filter(o => o.Kind === 'Depot').length} depots</small></div>`
    + `<div><span>Afloat and on road</span><b>${Math.round(tons)} / ${Math.round(fuel)} t</b><small>${co.length} transports en route</small></div>`
    + `<div><span>Units cut off</span><b class="${cut ? 'red' : 'ok'}">${cut}</b><small>no supply line to a depot</small></div></div>`;

  h += '<h2>Supply inflow <span class="dim">trains 05:00 and 17:00</span></h2>'
    + (W.Gates.length ? W.Gates.map(g => `<div class="msg ${g.Open ? '' : 'bad'}">${esc(g.At)}: ${g.Open ? `open · ${g.Tons} t per train` : 'cut – railway station lost'}</div>`).join('') : '<p class="note">no rail gate in this theatre</p>');

  const t = (v, cap) => cap > 0 ? `${bar(v / cap, 44)} <span class="mono">${Math.round(v)} t</span>` : v > 0 ? `<span class="mono">${Math.round(v)} t</span>` : '<span class="dim">–</span>';
  h += '<h2>Depots, factories, ports, airbases</h2><table><tr><th>Name</th><th>Condition</th><th>Ammo</th><th>Fuel</th></tr>'
    + ob.map(o => `<tr class="click" data-act="sel" data-t="o" data-id="${o.Id}"><td>${esc(o.Name)}<br><span class="dim">${KIND[o.Kind]}</span></td><td>${bar(o.Health, 44)}</td><td>${t(o.Stock, o.Cap)}</td><td>${o.Kind === 'Factory' ? '' : t(o.Fuel, o.Cap)}</td></tr>`).join('') + '</table>';

  const br = W.Objs.filter(o => own(o) && o.Kind === 'Bridge' && o.Flow > 1).sort((a, b) => b.Flow - a.Flow).slice(0, 6);
  if (br.length) h += '<h2>Chokepoints <span class="dim">bridges by supply traffic</span></h2><table>'
    + br.map(o => `<tr class="click" data-act="sel" data-t="o" data-id="${o.Id}"><td>${esc(o.Name)}</td><td class="n">~${Math.round(o.Flow)} t/day</td><td>${bar(o.Health)}</td></tr>`).join('') + '</table>';

  h += `<h2>En route <span class="dim">(${co.length})</span></h2>` + (co.length ? '<table><tr><th>Transport</th><th>To</th><th class="n">Ammo / fuel</th></tr>'
    + co.map(c => `<tr class="click" data-act="sel" data-t="c" data-id="${c.Id}"><td>${esc(c.What)}<br><span class="dim">${c.Trucks} ${c.Navy ? 'ships' : c.Ship ? 'holds' : c.Rail ? 'wagons' : 'trucks'}</span></td><td>${esc(c.To)}${c.Troops ? `<br><span class="dim">${esc(c.Troops)}</span>` : ''}</td><td class="n">${c.Troops ? '–' : `${Math.round(c.Tons)} / ${Math.round(c.Fuel)} t`}</td></tr>`).join('') + '</table>' : '<p class="note">nothing moving</p>');

  h += '<h2>Unit supply <span class="dim">lowest first</span></h2><table><tr><th>Unit</th><th>Ammo</th><th>Fuel</th><th>Supply line</th></tr>'
    + low.map(u => `<tr class="click" data-act="sel" data-t="u" data-id="${u.Id}" title="${esc(u.Why)}"><td>${esc(u.Name)}<br><span class="dim">${esc(W.ob.get(u.Dp)?.Name ?? '')}</span></td><td>${bar(u.Supply, 44)}</td><td>${bar(u.Fuel, 44)}</td><td>${u.Line > 0 ? `<span class="mono">${pct(u.Line)}</span>` : '<span class="warn">cut off</span>'}</td></tr>`).join('') + '</table>';
  return h;
}
