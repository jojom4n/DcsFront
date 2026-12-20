// DcsFront - the pilot's own book: the logbook the DCS name opens, rank, decorations and
// the roster of every human who has flown this war.
import { W, chip, day, esc, hm, kv, typ } from './../state.js';
import { me } from './kit.js';

export function pilot() {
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
}
