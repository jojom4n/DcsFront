import { $, FT, NM, W, assess, checkFlight, esc, lay, put, riskColor, rt, sel } from './../state.js';

// The profile belongs to the selected flight (or the player flight when nothing is selected).
// It is deliberately a separate map strip: #over is reserved for campaign alerts.
function profileFlight() {
  if (!W) return null;
  if (sel) return sel.t === 'f' ? W.fl.get(sel.id) ?? null : null;
  return W.pf;
}

function hideProfile(el) {
  if (el.hidden) return;
  el.hidden = true; el.innerHTML = ''; el._h = '';
}

export function renderProfile() {
  const el = $('#route-profile');
  if (!el) return;
  const f = profileFlight();
  if (!f?.Route?.length) { hideProfile(el); return; }
  checkFlight(f);
  const data = assess.id === f.Id ? assess.lines.find(l => l.id === 'airdefense')?.data : null;
  const legs = data?.legs, r = rt(f);
  if (!legs?.length || legs.length !== r.length - 1) { hideProfile(el); return; }

  let distance = 0;
  const points = r.map((p, i) => {
    if (i) distance += Math.hypot(p.X - r[i - 1].X, p.Z - r[i - 1].Z) / NM;
    return { nm: distance, agl: Math.max(0, (p.Alt - (p.Gnd ?? 0)) / FT) };
  });
  const total = Math.max(.001, distance), top = Math.max(10000, lay.alt, ...points.map(p => p.agl));
  const yMax = Math.ceil(top / 5000) * 5000, x = nm => 48 + nm / total * 900, y = agl => 82 - agl / yMax * 62;
  const bands = legs.map((leg, i) => {
    const a = points[i], b = points[i + 1], risk = Number(leg.risk) || 0;
    const sites = (leg.sites ?? []).map(s => s.name).filter(Boolean).join(', ');
    const title = `${leg.from || 'leg'} -> ${leg.to || 'leg'}: ${risk.toFixed(1)} lethality-km${sites ? ' · ' + sites : ''}`;
    return `<rect x="${x(a.nm).toFixed(1)}" y="14" width="${Math.max(1, x(b.nm) - x(a.nm)).toFixed(1)}" height="68" fill="${riskColor(risk)}" opacity="${risk ? '.28' : '.10'}"><title>${esc(title)}</title></rect>`;
  }).join('');
  const line = points.map((p, i) => `${i ? 'L' : 'M'} ${x(p.nm).toFixed(1)} ${y(p.agl).toFixed(1)}`).join(' ');
  const lensY = y(lay.alt).toFixed(1);
  const h = `<div class="profile-head"><span>ROUTE PROFILE · ${esc(f.Callsign)}</span><span>${total.toFixed(0)} NM · ${legs.length} LEGS</span></div>`
    + `<svg viewBox="0 0 1000 104" role="img" aria-label="Route altitude and threat exposure profile">`
    + `<text x="4" y="18" class="profile-axis">AGL FT</text><text x="4" y="94" class="profile-axis">0</text>`
    + `<text x="48" y="99" class="profile-axis">0 NM</text><text x="890" y="99" class="profile-axis">${total.toFixed(0)} NM</text>`
    + bands
    + `<line x1="48" y1="${lensY}" x2="948" y2="${lensY}" stroke="var(--accent)" stroke-width="1" stroke-dasharray="4 4" opacity=".65"/>`
    + `<text x="952" y="${lensY}" class="profile-lens">${Math.round(lay.alt / 1000)}k</text>`
    + `<path d="${line}" fill="none" stroke="var(--text)" stroke-width="2" stroke-linejoin="round"/>`
    + `<text x="48" y="12" class="profile-axis">${yMax.toLocaleString('en-US')} FT</text></svg>`;
  el.hidden = false;
  put(el, h);
}
