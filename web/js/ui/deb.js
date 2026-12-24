// DcsFront - the debriefing: what the last DCS mission achieved, a scrubbable timeline of its
// events (the map replays kills, losses and impacts up to the scrub time), the war effect since
// the mission started, and the friendly flights that have come home.
import { focus, redraw } from './../map/map.js';
import { T, W, bar, chip, esc, hm, iso, own, pct, replay, typ } from './../state.js';
import { render } from './shell.js';
import { sinceLastSortie } from './since.js';

// ---------- The replay timeline ----------
// The mission window runs from the first event DCS reported to the last one. Scrubbing sets
// replay.t; the map (layers.js sortieEvents) then draws only the events up to that time, so the
// board replays the sortie. The filter lifts when the Debrief tab is closed or another tab shows.
let tlDrag = null;                       // { x0, t, moved, ev, r } while the handle is dragged
let tlTimer = 0;                         // the playback interval, 0 when paused
const tlSpan = () => {
  const evs = W.MapEvents || [];
  if (!evs.length) return null;
  const t0 = T(evs[0].T), t1 = Math.max(T(evs[evs.length - 1].T), t0 + 60e3);   // MapEvents arrive in time order
  return { t0, t1, evs };
};
const tlPct = t => (t - replay.t0) / (replay.t1 - replay.t0) * 100;

function timeline(sp) {
  const { t0, t1, evs } = sp, span = t1 - t0;
  const stepH = [1, 2, 3, 6, 12].find(s => span / 3600e3 / s <= 8) || 24, gs = stepH * 3600e3;
  let grid = '';
  for (let t = Math.ceil(t0 / gs) * gs; t <= t1; t += gs) grid += `<span class="tl-tick" style="left:${(t - t0) / span * 100}%"><em>${hm(iso(t))}</em></span>`;
  const mark = evs.map((e, i) => {
    const side = e.Side === W.Player ? 'ok' : e.Side === 'None' ? 'dim' : 'ho';
    const gl = { kill: '✛', loss: '✕', impact: '✸' }[e.Kind] || '•';
    return `<span class="tl-ev ${e.Kind} ${side}${replay.on && i === replay.sel ? ' sel' : ''}" style="left:${(T(e.T) - t0) / span * 100}%" data-ev="${i}" title="${esc(hm(e.T))} · ${esc(e.Text)}">${gl}</span>`;
  }).join('');
  const hp = tlPct(replay.t);
  const n = replay.on ? evs.filter(e => T(e.T) <= replay.t).length : evs.length;
  const selT = replay.on && replay.sel >= 0 ? evs[replay.sel]?.Text : '';
  return `<div class="tlbox">
    <div class="tl-bar" data-tlbar>${grid}${mark}<span class="tl-ph${hp > 82 ? ' end' : ''}" style="left:${hp}%"><i></i><em class="mono">${hm(iso(replay.t))}</em></span></div>
    <div class="tl-ctl">
      <button class="ib2${tlTimer ? ' on' : ''}" data-act="tlplay" title="${tlTimer ? 'Pause' : 'Play the mission on the map'}">${tlTimer ? '❚❚' : '▶'}</button>
      <button class="ib2" data-act="tlall" title="Show every event on the map"${replay.on ? '' : ' disabled'}>all</button>
      <span class="tl-n mono">${n}/${evs.length} events</span>
      <span class="tl-sel${selT ? '' : ' dim'}">${selT ? esc(selT) : 'drag to replay the mission on the map · click a marker to inspect it'}</span>
    </div>
  </div>`;
}

// The minimum update while scrubbing or playing: the handle, its time and the counter follow
// replay.t without rebuilding the whole window (render() does that on release and on the 1 s poll).
function tlSync() {
  const bar = document.querySelector('[data-tlbar]');
  if (!bar) return;
  const hp = tlPct(replay.t);
  const ph = bar.querySelector('.tl-ph');
  if (ph) { ph.style.left = hp + '%'; ph.classList.toggle('end', hp > 82); ph.querySelector('em').textContent = hm(iso(replay.t)); }
  const evs = W.MapEvents || [];
  const nEl = bar.parentElement?.querySelector('.tl-n');
  if (nEl && replay.on) nEl.textContent = `${evs.filter(e => T(e.T) <= replay.t).length}/${evs.length} events`;
  redraw();
}

function stopPlay() { clearInterval(tlTimer); tlTimer = 0; }

export function debAct(name) {
  if (name === 'tlplay') {
    if (tlTimer) { stopPlay(); render(); return; }
    const sp = tlSpan();
    if (!sp) return;
    replay.on = true; replay.sel = -1;
    if (replay.t >= replay.t1 - 500) replay.t = replay.t0;                 // it ran to the end: replay from the start
    tlTimer = setInterval(() => {
      replay.t = Math.min(replay.t1, replay.t + (replay.t1 - replay.t0) / 120);   // the whole mission in ~12 s
      tlSync();
      if (replay.t >= replay.t1) { stopPlay(); render(); }
    }, 100);
    render();
  } else if (name === 'tlall') {
    stopPlay(); replay.on = false; replay.sel = -1; render();
  }
}

/// What the war did with the mission: objectives that changed hands and places destroyed since it
/// started (the capture/destruction reports the campaign logs), plus the damage the sorties dealt.
function warEffect(t0) {
  const evs = (W.Events || []).filter(e => T(e.T) >= t0);
  const caps = evs.filter(e => e.Kind === 'front' && /captured/i.test(e.Text));
  const dest = evs.filter(e => e.Kind === 'supply' && /destroyed/i.test(e.Text));
  const hits = (W.Sorties || []).filter(s => s.Damage > 0);
  const parts = [];
  if (caps.length) parts.push(`<b>${caps.length} captured</b> ${caps.slice(-5).map(e => `${esc(e.Text.split(' captured')[0])} <span class="dim">${hm(e.T)}</span>`).join(' · ')}`);
  if (dest.length) parts.push(`<b>${dest.length} destroyed</b> ${dest.slice(-3).map(e => `${esc(e.Text.split(' destroyed')[0])} <span class="dim">${hm(e.T)}</span>`).join(' · ')}`);
  if (hits.length) parts.push(`<b>damage dealt</b> ${hits.map(s => `${esc(s.Task)} ${pct(s.Damage)}`).join(' · ')}`);
  const line = parts.length ? parts.join(' &nbsp;·&nbsp; ') : 'no objective changed hands and no target was hit since the mission started';
  return `<div class="weff"><b>War effect</b> since ${hm(iso(t0))}Z — ${line}</div>`;
}

export function deb() {
  const S_ = W.Sorties || [], gc = ['plan', 'soon', 'lost'], gn = ['Success', 'Partial success', 'Failure'];
  const sp = tlSpan();
  if (!sp) { stopPlay(); replay.on = false; replay.sel = -1; }   // a new mission cleared the events: the replay starts over
  else {
    replay.t0 = sp.t0; replay.t1 = sp.t1;
    if (!replay.t || replay.t < sp.t0 || replay.t > sp.t1) replay.t = sp.t1;   // first open or new events: the whole mission
    if (replay.sel >= sp.evs.length) replay.sel = -1;
  }
  const ms = T(W.MissionStart);
  const t0 = ms > T('1990-01-01T00:00:00') ? ms : sp ? sp.t0 : T(W.Time);
  let h = '<h2>Last DCS mission</h2>';
  if (sp || S_.length) h += (sp ? timeline(sp) : '') + warEffect(t0);   // a mission with ratings but no map events still reports its war effect
  if (W.LastSeen) h += sinceLastSortie();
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

// Scrubbing and marker clicks: document-level listeners like the drawer resize handle, so a poll
// rebuild of the timeline mid-drag never eats the gesture. A press that moved less than 3 px is a
// click: on a marker it selects and frames the event, on the bare track it jumps the playhead.
document.addEventListener('pointerdown', e => {
  const bar = e.target.closest?.('[data-tlbar]');
  if (!bar) return;
  e.preventDefault();
  tlDrag = { x0: e.clientX, moved: 0, ev: e.target.closest('.tl-ev')?.dataset.ev ?? -1, r: bar.getBoundingClientRect() };
});
document.addEventListener('pointermove', e => {
  if (!tlDrag) return;
  tlDrag.moved = Math.max(tlDrag.moved, Math.abs(e.clientX - tlDrag.x0));
  if (tlDrag.moved < 3) return;
  const span = replay.t1 - replay.t0;
  replay.on = true;
  replay.t = Math.min(replay.t1, Math.max(replay.t0, replay.t0 + (e.clientX - tlDrag.r.left) / tlDrag.r.width * span));
  tlSync();
});
document.addEventListener('pointerup', e => {
  if (!tlDrag) return;
  const d = tlDrag; tlDrag = null;
  if (d.moved < 3) {
    if (d.ev >= 0 && W.MapEvents?.[+d.ev]) {                       // click a marker: select it and frame it on the map
      const e = W.MapEvents[+d.ev];
      replay.on = true; replay.sel = +d.ev;
      replay.t = Math.max(replay.t, T(e.T));
      focus([{ X: e.X, Z: e.Z }]);
    } else {                                                       // click the bare track: jump the playhead there
      replay.on = true;
      replay.t = Math.min(replay.t1, Math.max(replay.t0, replay.t0 + (e.clientX - d.r.left) / d.r.width * (replay.t1 - replay.t0)));
    }
  }
  render();
});