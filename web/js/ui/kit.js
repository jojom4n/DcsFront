// DcsFront - the shared vocabulary of flights and packages: what the windows call a
// package, how they spell a status, who may take a seat. One place, every module.
import { T, W, hm, now, own, pad } from './../state.js';

/// Your own pilot record in the logbook (the one the DCS name matches)
export const me = () => [...(W.Logbook || [])].reverse().find(c => c.Name === W.Me && ['active', 'missing'].includes(c.Status));

/// The flight you are flying now: null once it has landed or been lost
export const myFlight = () => W.pf && !/landed|lost|cancelled/.test(W.pf.Status) ? W.pf : null;

/// The squadron has a cockpit in this air force, so a human can fly its elements
export const playable = f => !!W.sq.get(f.Sqn)?.Player;

/// A seat a player can take now: single player selects the flight, multiplayer opens a client slot
export const takeable = f => own(f) && playable(f) && !W.Mission && (!f.Player || !!W.You && !f.Owner) && (!W.You || W.Mp) && ['planned', 'airborne', 'on task'].includes(f.Status);

/// One or many: "1 flight", "3 flights"
export const pl = (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`;
export const dur = m => m >= 60 ? `${Math.floor(m / 60)}:${pad(m % 60)} h` : `${m} min`;
export const pkName = p => p?.Name || (p ? `Package ${p.Code || p.Id}` : '');
export const tgt = f => pkName(W.pk.get(f.Pkg));
export const tgtWp = x => x.Route.find(p => p.Kind === 'target' || p.Kind === 'orbit') || x.Route[x.Route.length - 1];
export const mixTxt = mix => Object.entries(mix).map(([t, n]) => `${t} ${n.map(a => '×' + a).join(' ')}`).join('  ');
export const kitOf = t => W.Kits[t] || {};

/// Route risk (tasks.txt) and target difficulty as one 1-4 scale, so the player reads both the same way
export const band = v => v >= 14 ? 4 : v >= 8 ? 3 : v >= 4 ? 2 : 1;
export const risk = x => x && x.Risk != null ? ` <span class="risk r${band(x.Risk)}" title="threat along the route: ${Math.round(x.Risk)} air defense${x.Arisk ? ` + ${Math.round(x.Arisk)} enemy fighters` : ''} – band ${band(x.Risk)} of 4">⚔ ${band(x.Risk)}</span>` : '';
export const stars = n => n ? ` <span class="stars" title="difficulty ${n} of 4">${'★'.repeat(n)}<i>${'☆'.repeat(4 - n)}</i></span>` : '';

/// Status as the player sees it: colour class, word, and when the next thing happens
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
