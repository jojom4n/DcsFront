// DcsFront - the debriefing: what the last DCS mission achieved, the report lines the
// war sent back, and the friendly flights that have come home.
import { T, W, bar, chip, esc, hm, own, pct, typ } from './../state.js';

export function deb() {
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
}
