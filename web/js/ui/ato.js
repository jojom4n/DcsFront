// DcsFront - the ATO board: ordered packages as blocks on a war-time ruler, takeoff to
// landing. A package is one unit of work, so it gets one block: its code and TOT stamped
// on the left, its flights as strips under a shared time scale, the now line through all
// of them. Clicking a strip selects the flight and draws its route.
import { atoPlay } from './../main.js';
import { T, TASKC, W, chip, esc, hm, iso, now, own, sel } from './../state.js';
import { pkName, risk, stars, takeable } from './kit.js';


export function ato() {
  const t0 = now() - 3600e3, t1 = now() + 8 * 3600e3, span = t1 - t0;
  const pos = t => Math.max(0, Math.min(100, (T(t) - t0) / span * 100));
  let fl = W.Flights.filter(f => own(f) && T(f.Land) > t0 && T(f.Takeoff) < t1);
  if (atoPlay) fl = fl.filter(f => W.sq.get(f.Sqn)?.Player);
  const ptot = {};                                                       // package TOT from the flights (stations have none)
  for (const f of fl) ptot[f.Pkg] = Math.min(ptot[f.Pkg] ?? Infinity, T(f.Tot) || T(f.Takeoff));
  fl.sort((a, b) => ptot[a.Pkg] - ptot[b.Pkg] || a.Pkg - b.Pkg || T(a.Takeoff) - T(b.Takeoff));

  let h = `<div class="row afilt"><label><input type="checkbox" data-chg="atoplay" ${atoPlay ? 'checked' : ''}> playable squadrons only</label>`
    + `<span class="grow"></span>${Object.keys(TASKC).filter(t => fl.some(f => f.Task === t)).map(chip).join('')}</div>`;   // the legend lists only the families this ATO actually flies
  if (!fl.length) return h + '<p class="note">No friendly flights in the next 8 hours. Click a target on the map to have a package built for it.</p>';

  h += '<div class="aboard"><div class="arule">';
  for (let t = Math.ceil(t0 / 3600e3) * 3600e3; t < t1; t += 3600e3) h += `<span style="left:${(t - t0) / span * 100}%">${iso(t).slice(11, 13)}</span>`;
  h += '</div>';

  let pk = null;
  for (const f of fl) {
    if (f.Pkg !== pk) {
      pk = f.Pkg; const p = W.pk.get(pk);
      h += `<div class="apkgh" title="${esc(p?.Why)}"><b class="code">${p ? `#${p.Code}` : pk}</b><b class="nm">${esc(p?.Name ?? '')}</b>`
        + `${stars(p?.Stars)}${risk(p)}<span class="tot">${hm(iso(ptot[pk]))}Z</span>`
        + `${!W.You && W.Flights.some(x => x.Pkg === pk && takeable(x)) ? `<button class="ib" data-act="takepkg" data-id="${pk}" title="Multiplayer: every aircraft of this package becomes a client slot – players claim the flights">players</button>` : ''}</div>`;
    }
    const l = pos(f.Takeoff), w = Math.max(0.6, pos(f.Land) - l), done = /landed|lost/.test(f.Status), seld = sel?.t === 'f' && sel.id === f.Id;
    h += `<div class="aflt${seld ? ' sel' : ''}" data-act="sel" data-t="f" data-id="${f.Id}" title="${esc(`${f.Callsign} · ${f.Type} ×${f.Alive}/${f.N} · ${f.Task} · ${f.Status}\nTakeoff ${hm(f.Takeoff)} · TOT ${hm(f.Tot)} · Landing ${hm(f.Land)}`)}">`
      + `<span class="cs">${f.Player ? '★' : ''}${esc(f.Callsign)}${f.Status === 'lost' ? ' ✝' : ''}</span>`
      + `<span class="trak"><i style="left:${l}%;width:${w}%;background:${TASKC[f.Task] || 'var(--none)'};${done ? 'opacity:.28' : ''}${f.Player ? ';outline:1px solid var(--accent);outline-offset:2px' : ''}"></i>`
      + (f.Tot ? `<s style="left:${pos(f.Tot)}%" title="time over target"></s>` : '') + '</span></div>';
  }
  h += `<div class="anow" style="left:calc(132px + (100% - 132px) * ${Math.max(0, Math.min(1, (now() - t0) / span))})"></div>`;
  return h + '<p class="note">Strip = takeoff to landing, gold tick = time over target, ★ = your flight. The now line runs through every package.</p>';
}
