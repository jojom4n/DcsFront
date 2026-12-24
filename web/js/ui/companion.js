// DcsFront companion: the existing state feed, without the interactive map.
import { $, S, W, chip, day, esc, hm, iso, now, typ } from './../state.js';
import { fstat } from './kit.js';

const pageName = p => p.split('/').pop().replace(/\.png$/i, '');
const pageImage = p => `/kneeboard?mission=${encodeURIComponent(W.Mission)}&entry=${encodeURIComponent(p)}`;

export function renderCompanion() {
  const el = $('#companion');
  if (!el) return;
  if (!W || W.Nowar) {
    el.innerHTML = '<main class="companion-shell companion-empty"><h1>DcsFront companion</h1><p>No campaign is running on this instance.</p><a href="./">Open the full interface</a></main>';
    return;
  }
  const p = W.pf && !/landed|lost|cancelled/.test(W.pf.Status) ? W.pf : null;
  const [fc, status, detail] = p ? fstat(p) : ['done', 'no active flight', ''];
  const pages = W.MissionKneeboard || [], events = (W.Events || []).slice(-40).reverse(), news = (W.News || []).slice(-3).reverse();
  const x = W.Wx, phase = W.Cmd?.Set ? W.Cmd.Set : W.Cmd?.Phase;
  el.innerHTML = `<main class="companion-shell">
    <header class="companion-head"><div><span class="companion-kicker">${esc(S?.MapName || 'DcsFront')} · companion</span><h1>${esc(W.Save || W.Name || 'Campaign')}</h1></div>
      <div class="companion-clock"><b>${hm(iso(now()))}<small>Z</small></b><span>${day(W.Time)} · ${W.MissionLive ? 'DCS connected' : W.Mission ? 'Mission ready' : W.Speed ? `RUN ${W.Speed}×` : 'PAUSED'}</span></div>
      <a href="./">Full interface</a></header>
    <section class="companion-flight"><span class="companion-label">Your flight</span>${p ? `<div class="companion-callsign">${esc(p.Callsign)}</div><div>${typ(p.Type)} · ${chip(p.Task)} · <span class="st ${fc}">${esc(status)}</span></div><div class="companion-detail">${esc(detail)}</div><div class="companion-times">Takeoff ${hm(p.Takeoff)} · TOT ${hm(p.Tot)} · Landing ${hm(p.Land)}</div>` : '<p class="note">No active flight selected.</p>'}</section>
    <div class="companion-meta"><span>${esc(S?.Phases?.[phase] || `Phase ${phase ?? '–'}`)}</span><span>${Math.round((x?.Cloud || 0) * 100)}% cloud · ${String(Math.round(x?.WindDir || 0) % 360).padStart(3, '0')}°/${Math.round((x?.Wind || 0) / 0.514444)} kt</span><span>${W.MissionLive ? 'War clock follows DCS' : 'Campaign clock'}</span></div>
    <div class="companion-grid">
      <section class="companion-panel"><h2>Kneeboard <span class="dim">${pages.length} pages</span></h2>${pages.length ? `<div class="companion-pages">${pages.map(pg => `<figure><img src="${esc(pageImage(pg))}" alt="${esc(pageName(pg))}" loading="lazy"><figcaption>${esc(pageName(pg))}</figcaption></figure>`).join('')}</div>` : '<p class="note">Kneeboard pages appear after the mission is generated.</p>'}</section>
      <section class="companion-panel"><h2>War log</h2>${news.length ? `<div class="companion-news">${news.map(l => l.split('|')).map(n => `<div><span class="mono">${hm(n[0])}</span> ${esc(n[1])} <span class="dim">${esc(n[2] || '')}</span></div>`).join('')}</div>` : ''}${events.length ? events.map(e => `<div class="companion-event"><span class="mono">${hm(e.T)}</span><span>${esc(e.Text)}</span></div>`).join('') : '<p class="note">No reports yet.</p>'}</section>
    </div>
  </main>`;
}
