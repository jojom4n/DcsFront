import { evKind } from './../main.js';
import { W, day, esc, hm } from './../state.js';

/// Feed row: a report the staff sent - click walks the map to where it happened.
export const events = l => l.map(e => `<div class="ev ${e.Side}" data-act="goto" data-x="${e.X}" data-z="${e.Z}"><span class="t">${day(e.T)}<br>${hm(e.T)}Z</span><span>${esc(e.Text)}<span class="kd">${esc(e.Kind)}</span></span></div>`).join('');

/// Reports: every despatch, filterable by kind.
export function ev() {
  const kinds = [...new Set(W.Events.map(e => e.Kind))].sort();
  const list = W.Events.filter(e => !evKind || e.Kind === evKind).slice(-300).reverse();
  return `<div class="row" style="margin-top:0"><button data-act="evk" data-v="" class="${!evKind ? 'on' : ''}">all</button>${kinds.map(k => `<button data-act="evk" data-v="${esc(k)}" class="${k === evKind ? 'on' : ''}">${esc(k)}</button>`).join('')}</div>` + (list.length ? events(list) : '<p class="note">No reports of this kind yet – the staff sends one when something worth wiring happens.</p>');
}
