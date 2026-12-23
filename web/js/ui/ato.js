// DcsFront - the ATO board: ordered packages as blocks on an adaptive war-time ruler.
// A package is one unit of work, so it gets one block: its code and TOT stamped on the
// left, its flights as strips under a shared time scale, the now line through all of them.
// Clicking a strip selects the flight and draws its route.
import { atoPlay } from './../main.js';
import { T, TASKC, TASKG, W, chip, esc, hm, iso, now, own, sel, st } from './../state.js';
import { risk, stars, takeable } from './kit.js';

const HOUR = 3600e3, MARGIN = 30 * 60e3;

export function ato() {
  const n = now(), from = n - HOUR, to = n + 8 * HOUR;
  let fl = W.Flights.filter(f => own(f) && T(f.Land) > from && T(f.Takeoff) < to);
  if (atoPlay) fl = fl.filter(f => W.sq.get(f.Sqn)?.Player);
  const ptot = {};                                                       // package TOT from the flights (stations have none)
  for (const f of fl) ptot[f.Pkg] = Math.min(ptot[f.Pkg] ?? Infinity, T(f.Tot) || T(f.Takeoff));
  fl.sort((a, b) => ptot[a.Pkg] - ptot[b.Pkg] || a.Pkg - b.Pkg || T(a.Takeoff) - T(b.Takeoff));

  const zoom = Math.max(.5, Math.min(4, st.atoZoom || 1));
  let h = `<div class="row afilt"><label><input type="checkbox" data-chg="atoplay" ${atoPlay ? 'checked' : ''}> playable squadrons only</label>`
    + `<span class="grow"></span><button class="ib" data-act="atozoom" data-v="-1" title="Zoom out the ATO axis">−</button><button class="ib" data-act="atozoom" data-v="1" title="Zoom in the ATO axis">+</button>`
    + `${Object.keys(TASKC).filter(t => fl.some(f => f.Task === t)).map(chip).join('')}</div>`;   // the legend lists only the families this ATO actually flies
  if (!fl.length) return h + '<p class="note">No friendly flights in the next 8 hours. Click a target on the map to have a package built for it.</p>';

  const t0 = Math.min(...fl.map(f => T(f.Takeoff))) - MARGIN;
  let t1 = Math.max(...fl.map(f => T(f.Land))) + MARGIN;
  if (t1 - t0 < HOUR) t1 = t0 + HOUR;
  const span = t1 - t0;
  const pos = t => { const ms = typeof t === 'number' ? t : T(t); return Math.max(0, Math.min(100, (ms - t0) / span * 100)); };
  const ticks = [];
  for (let t = Math.ceil(t0 / HOUR) * HOUR; t <= t1; t += HOUR) ticks.push(t);
  const axisWidth = Math.max(360, Math.round(span / HOUR * 96 * zoom));
  const tickLabels = ticks.map((t, i) => `<span${i === 0 ? ' class="first"' : i === ticks.length - 1 ? ' class="last"' : ''} style="left:${(t - t0) / span * 100}%">${iso(t).slice(11, 13)}</span>`).join('');
  const grid = ticks.map(t => `<span style="left:${(t - t0) / span * 100}%"></span>`).join('');
  h += `<div class="asroll"><div class="atime" style="min-width:max(100%, ${axisWidth}px)"><div class="arule">${tickLabels}</div><div class="abody"><div class="agrid">${grid}</div>`;

  let pk = null;
  for (const f of fl) {
    if (f.Pkg !== pk) {
      pk = f.Pkg; const p = W.pk.get(pk);
      h += `<div class="apkgh" data-pkg="${pk}" title="${esc(p?.Why)}"><b class="code">${p ? `#${p.Code}` : pk}</b><b class="nm">${esc(p?.Name ?? '')}</b>`
        + `${stars(p?.Stars)}${risk(p)}<span class="tot">${hm(iso(ptot[pk]))}Z</span>`
        + `${!W.You && W.Flights.some(x => x.Pkg === pk && takeable(x)) ? `<button type="button" class="takepkg" data-act="takepkg" data-id="${pk}" title="Multiplayer: every aircraft of this package becomes a client slot – players claim the flights">players</button>` : ''}</div>`;
    }
    const l = pos(f.Takeoff), w = Math.max(0, Math.min(100 - l, Math.max(.6, pos(f.Land) - l))), done = /landed|lost/.test(f.Status), seld = sel?.t === 'f' && sel.id === f.Id, c = TASKC[f.Task] || 'var(--none)';
    const label = `${f.Player ? '★' : ''}${TASKG[f.Task] || '□'} ${esc(f.Callsign)}${f.Status === 'lost' ? ' ✝' : ''}`;
    h += `<div class="aflt${seld ? ' sel' : ''}" data-act="sel" data-t="f" data-id="${f.Id}" title="${esc(`${f.Callsign} · ${f.Type} ×${f.Alive}/${f.N} · ${f.Task} · ${f.Status}\nTakeoff ${hm(f.Takeoff)} · TOT ${hm(f.Tot)} · Landing ${hm(f.Land)}`)}">`
      + `<span class="trak"><i class="${done ? 'done' : ''}" style="left:${l}%;width:${w}%;background:color-mix(in oklab, ${c} ${done ? 16 : 38}%, transparent);border:1px solid color-mix(in oklab, ${c} ${done ? 45 : 100}%, var(--line2));${f.Player ? ';outline:1px solid var(--accent);outline-offset:2px' : ''}">${label}</i>`
      + (f.Tot ? `<b class="totmark" style="left:${pos(f.Tot)}%" title="TOT ${hm(f.Tot)}Z" aria-hidden="true">◆</b>` : '') + '</span></div>';
  }
  h += `<div class="anow" style="left:${pos(n)}%"></div></div></div></div>`;
  return h;
}
