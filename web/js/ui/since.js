import { S, T, W, esc, hm } from './../state.js';

const number = v => Number.isFinite(v) ? v : 0;
const total = (rows, key) => rows.reduce((a, o) => a + number(o[key]), 0);
const signed = v => `${v > 0 ? '+' : ''}${Math.round(v)}`;
const unique = rows => [...new Set(rows.filter(Boolean))];

/// Campaign-level counterpart of the debrief's War effect row. The snapshot is written by Mission.Fly,
/// before the war fast-forwards, and contains only the player side's visible state.
export function sinceLastSortie() {
  const old = W.LastSeen;
  if (!old) return '';
  const since = T(old.Time), events = (W.Events || []).filter(e => T(e.T) > since);
  const nodeNames = new Map((S.Nodes || []).map(n => [n.Id, n.Name]));
  const front = [];
  (old.Owners || []).forEach((owner, i) => {
    if (W.Owners?.[i] != null && W.Owners[i] !== owner) front.push(nodeNames.get(i) || `Place ${i}`);
  });

  const oldObjs = new Map((old.Objs || []).map(o => [o.Id, o]));
  const objs = (W.Objs || []).filter(o => o.Side === W.Player);
  const currentObjs = new Map(objs.map(o => [o.Id, o]));
  const objectives = [];
  for (const o of oldObjs.values()) {
    const now = currentObjs.get(o.Id);
    if (!now) objectives.push(`${o.Name} no longer reported`);
    else if (now.Side !== o.Side) objectives.push(`${o.Name} captured`);
    else if (o.Health - now.Health > .08 || (o.Health >= .3 && now.Health < .3)) objectives.push(`${o.Name} damaged`);
  }
  for (const e of events) if (['front', 'supply'].includes(e.Kind) && /captured|destroyed|collapsed|hit/i.test(e.Text)) objectives.push(e.Text);

  const oldSqns = new Map((old.Sqns || []).map(q => [q.Id, q]));
  const sqns = (W.Sqns || []).filter(q => q.Side === W.Player);
  const currentSqns = new Map(sqns.map(q => [q.Id, q]));
  let aircraftLost = 0;
  for (const q of oldSqns.values()) aircraftLost += Math.max(0, (currentSqns.get(q.Id)?.Lost || 0) - q.Lost);
  const oldUnits = new Map((old.Units || []).map(u => [u.Id, u]));
  const units = (W.Units || []).filter(u => u.Side === W.Player);
  const currentUnits = new Map(units.map(u => [u.Id, u]));
  const groundLost = [...oldUnits.values()].filter(u => !currentUnits.has(u.Id)).length;
  const lossEvents = events.filter(e => /lost|shot down|KIA|taken prisoner|vehicle destroyed/i.test(e.Text));

  const oldConvoys = (old.Convoys || []).filter(c => c.Side === W.Player);
  const convoys = (W.Convoys || []).filter(c => c.Side === W.Player);
  const ammo = total(objs, 'Stock') - total([...oldObjs.values()], 'Stock');
  const fuel = total(objs, 'Fuel') - total([...oldObjs.values()], 'Fuel');
  const cargo = total(convoys, 'Tons') - total(oldConvoys, 'Tons') + total(convoys, 'Fuel') - total(oldConvoys, 'Fuel');
  const cut = units.filter(u => u.Line <= 0).length - (old.Units || []).filter(u => u.Line <= 0).length;
  const supply = [ammo || cargo ? `${signed(ammo)} t ammo · ${signed(fuel + cargo)} t fuel` : 'stores unchanged', cut ? `${signed(cut)} units cut off` : 'supply lines unchanged'];

  const row = (label, value, detail = '') => `<div class="since-row"><span>${label}</span><b>${esc(value)}</b>${detail ? `<small>${detail}</small>` : ''}</div>`;
  return `<section class="since-card" aria-label="Since your last sortie"><div class="since-h"><b>Since your last sortie</b><span class="mono">${esc(hm(old.Time))}Z</span></div><div class="since-grid">`
    + row('Front', front.length ? `${front.length} ${front.length === 1 ? 'place' : 'places'} changed hands` : 'unchanged', front.length ? unique(front).slice(0, 4).map(esc).join(' · ') : '')
    + row('Objectives', objectives.length ? `${unique(objectives).length} ${unique(objectives).length === 1 ? 'report' : 'reports'}` : 'unchanged', unique(objectives).slice(0, 3).map(x => esc(x)).join(' · '))
    + row('Losses', aircraftLost + groundLost ? `${aircraftLost} aircraft · ${groundLost} ground ${groundLost === 1 ? 'unit' : 'units'}` : 'none reported', lossEvents.slice(-2).map(e => esc(`${hm(e.T)} ${e.Text}`)).join(' · '))
    + row('Supply', supply.join(' · '), '')
    + '</div></section>';
}
