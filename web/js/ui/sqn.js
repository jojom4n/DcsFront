// DcsFront - the squadrons: for every friendly unit a plate with its airfield, a strength
// meter (airframes ready of establishment), the repair backlog and the pilot line. Click
// the plate to open the pilot roster; the pilot line is what decides how many sorties the
// squadron can actually generate, not the airframes.
import { SKILL, W, bar, baseName, esc, open, own, typ } from './../state.js';

export function sqn() {
  let h = '<h2>Friendly squadrons</h2><div class="plates">';
  for (const q of W.Sqns.filter(own)) {
    const act = q.Pilots.filter(p => p.Status === 'active').length, on = open.has(q.Id);
    h += `<div class="plate${on ? ' on' : ''}">
      <div class="plh click" data-act="pilots" data-id="${q.Id}">
        <span class="chev">${on ? '▾' : '▸'}</span>
        <span class="nm"><b>${esc(q.Name)}</b>${q.Player ? '<span class="tag play">playable</span>' : ''}<span class="dim">${typ(q.Type)} · ${q.Roles.join(', ')}</span></span>
        <span class="bs dim">${esc(baseName(q))}</span>
        <span class="meter" title="${q.Ac} airframes ready of ${q.Size}"><i style="width:${Math.min(100, q.Size ? q.Ac / q.Size * 100 : 0)}%"></i></span>
        <span class="num"><b>${q.Ac}<i>/${q.Size}</i></b></span>
        <span class="num rep" title="airframes in repair">+${q.Repair}</span>
        <span class="num lost" title="airframes lost this war">✝${q.Lost}</span>
        <span class="num pl" title="pilots effectively fit (not fatigued, missing or dead)">✈ ${act}<i>/${q.Pilots.length}</i></span>
      </div>`;
    if (on) h += `<div class="pls"><table><tr><th>Pilot</th><th>Skill</th><th class="n">Sorties</th><th class="n">Kills</th><th>Fitness</th><th>Status</th></tr>`
      + q.Pilots.map(p => `<tr><td>${esc(p.Name)}</td><td>${SKILL[p.Skill] ?? p.Skill}</td><td class="n">${p.Sorties}</td><td class="n">${p.Kills}</td><td>${bar(Math.max(0, 1 - p.Fatigue), 50)}</td><td class="${p.Status === 'active' ? '' : /missing|KIA|captured/i.test(p.Status) ? 'red' : 'warn'}">${esc(p.Status)}</td></tr>`).join('')
      + '</table></div>';
    h += '</div>';
  }
  h += '</div><h2>Enemy <span class="dim">known squadrons</span></h2><table><tr><th>Squadron</th><th>Type</th><th>Base</th></tr>'
    + W.Sqns.filter(q => !own(q)).map(q => `<tr><td>${esc(q.Name)}</td><td>${typ(q.Type)}</td><td>${esc(baseName(q))}</td></tr>`).join('') + '</table>';
  return h;
}
