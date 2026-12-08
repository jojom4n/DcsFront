import { S } from './../state.js';
export const A = 6378137, F = 1 / 298.257223563, K0 = 0.9996, D2R = Math.PI / 180, R2D = 180 / Math.PI;
export const E2 = F * (2 - F), Ep2 = E2 / (1 - E2);
export function toLL(x, z, m) {
  const e1 = (1 - Math.sqrt(1 - E2)) / (1 + Math.sqrt(1 - E2));
  const mm = (x - m.FN) / K0, mu = mm / (A * (1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 ** 3 / 256));
  const p1 = mu + (3 * e1 / 2 - 27 * e1 ** 3 / 32) * Math.sin(2 * mu) + (21 * e1 * e1 / 16 - 55 * e1 ** 4 / 32) * Math.sin(4 * mu)
    + 151 * e1 ** 3 / 96 * Math.sin(6 * mu) + 1097 * e1 ** 4 / 512 * Math.sin(8 * mu);
  const s = Math.sin(p1), c = Math.cos(p1), t = Math.tan(p1);
  const C1 = Ep2 * c * c, T1 = t * t, n1 = A / Math.sqrt(1 - E2 * s * s), r1 = A * (1 - E2) / (1 - E2 * s * s) ** 1.5;
  const d = (z - m.FE) / (n1 * K0);
  const lat = p1 - n1 * t / r1 * (d * d / 2 - (5 + 3 * T1 + 10 * C1 - 4 * C1 * C1 - 9 * Ep2) * d ** 4 / 24
    + (61 + 90 * T1 + 298 * C1 + 45 * T1 * T1 - 252 * Ep2 - 3 * C1 * C1) * d ** 6 / 720);
  const lon = (d - (1 + 2 * T1 + C1) * d ** 3 / 6 + (5 - 2 * C1 + 28 * T1 - 3 * C1 * C1 + 8 * Ep2 + 24 * T1 * T1) * d ** 5 / 120) / c;
  return [lat * R2D, m.Lon0 + lon * R2D];
}
export function toXZ(lat, lon, m) {
  const phi = lat * D2R, lam = (lon - m.Lon0) * D2R;
  const s = Math.sin(phi), c = Math.cos(phi), t = Math.tan(phi);
  const n = A / Math.sqrt(1 - E2 * s * s), T = t * t, C = Ep2 * c * c, a = lam * c;
  const M = A * ((1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 ** 3 / 256) * phi
    - (3 * E2 / 8 + 3 * E2 * E2 / 32 + 45 * E2 ** 3 / 1024) * Math.sin(2 * phi)
    + (15 * E2 * E2 / 256 + 45 * E2 ** 3 / 1024) * Math.sin(4 * phi)
    - 35 * E2 ** 3 / 3072 * Math.sin(6 * phi));
  return [m.FN + K0 * (M + n * t * (a * a / 2 + (5 - T + 9 * C + 4 * C * C) * a ** 4 / 24
    + (61 - 58 * T + T * T + 600 * C - 330 * Ep2) * a ** 6 / 720)),
  m.FE + K0 * n * (a + (1 - T + C) * a ** 3 / 6 + (5 - 18 * T + T * T + 72 * C - 58 * Ep2) * a ** 5 / 120)];
}

export function theaterBnd(box) {
  const c = [];
  for (const [x, z] of [[box.X0, box.Z0], [box.X0, box.Z1], [box.X1, box.Z0], [box.X1, box.Z1]]) {
    const p = toLL(x, z, S.Map);                                        // [lat, lon]
    if (Number.isFinite(p[0]) && Number.isFinite(p[1])) c.push(p);
  }
  const lat = c.map(p => p[0]), lon = c.map(p => p[1]);
  return [[Math.min(...lon), Math.min(...lat)], [Math.max(...lon), Math.max(...lat)]];   // MapLibre: lon first
}
/// Clip the global border dataset (web/borders.geojson, Natural Earth, public domain) to this theater's
/// frame plus a margin: only vertex runs inside the box survive, so one file serves every map, hand-made or auto.
export function clipBorders(fc, margin) {
  let [[w0, s0], [w1, s1]] = theaterBnd(S.Terrain);
  w0 -= margin; s0 -= margin; w1 += margin; s1 += margin;
  const feats = [];
  for (const f of fc.features) {
    const b = f.bbox;                                       // Natural Earth ships a bbox per feature: cheap reject before walking vertices
    if (b && (b[2] < w0 || b[0] > w1 || b[3] < s0 || b[1] > s1)) continue;
    const g = f.geometry;
    const lines = g?.type === 'MultiLineString' ? g.coordinates : g?.type === 'LineString' ? [g.coordinates] : [];
    const out = [];
    for (const line of lines) {
      let run = [];
      for (const p of line) {
        if (p[0] >= w0 && p[0] <= w1 && p[1] >= s0 && p[1] <= s1) run.push(p);
        else { if (run.length > 1) out.push(run); run = []; }
      }
      if (run.length > 1) out.push(run);
    }
    if (out.length) feats.push({ type: 'Feature', properties: {}, geometry: g?.type === 'LineString' && out.length === 1 ? { type: 'LineString', coordinates: out[0] } : { type: 'MultiLineString', coordinates: out } });
  }
  return { type: 'FeatureCollection', features: feats };
}

export function clipToFrame(ring, q) {
  let r = ring;
  for (let i = 0; i < q.length; i++) {
    const a = q[i], b = q[(i + 1) % q.length];
    const side = p => (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);   // inside = left of a counter-clockwise edge
    const out = [];
    for (let j = 0; j < r.length; j++) {
      const cur = r[j], prev = r[(j + r.length - 1) % r.length];
      const sc = side(cur), sp = side(prev);
      if ((sc >= 0) !== (sp >= 0)) { const t = sp / (sp - sc); out.push([prev[0] + t * (cur[0] - prev[0]), prev[1] + t * (cur[1] - prev[1])]); }
      if (sc >= 0) out.push(cur);
    }
    r = out;
    if (!r.length) return null;                 // country outside the frame: no label
  }
  return r;
}
/// Distance from a point to a segment, squared (lon/lat plane).
export function segDist2(x, y, a, b) {
  const dx = b[0] - a[0], dy = b[1] - a[1];
  const t = dx || dy ? Math.max(0, Math.min(1, ((x - a[0]) * dx + (y - a[1]) * dy) / (dx * dx + dy * dy))) : 0;
  return (x - a[0] - t * dx) ** 2 + (y - a[1] - t * dy) ** 2;
}
/// Polylabel (Mapbox): pole of inaccessibility of a ring — the centre of the largest circle that still fits
/// inside it — plus a cartographer's refinement: the raw pole of a crescent-shaped country can hug one cape,
/// so among every sampled centre that keeps at least 72 % of the widest margin we take the one closest to the
/// centre of the piece: names stay clear of all borders AND still read central. ~3 km resolution.
export function polylabel(ring) {
  let w0 = Infinity, w1 = -Infinity, s0 = Infinity, s1 = -Infinity;
  for (const p of ring) { w0 = Math.min(w0, p[0]); w1 = Math.max(w1, p[0]); s0 = Math.min(s0, p[1]); s1 = Math.max(s1, p[1]); }
  const cover = (x, y) => {                                   // signed: inside = min distance to the border, outside = negative
    let d2 = Infinity, inr = false;
    for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
      const a = ring[j], b = ring[i];
      d2 = Math.min(d2, segDist2(x, y, a, b));
      if ((b[1] > y) != (a[1] > y) && x < (a[0] - b[0]) * (y - b[1]) / (a[1] - b[1]) + b[0]) inr = !inr;
    }
    return (inr ? 1 : -1) * Math.sqrt(d2);
  };
  const h = Math.max(w1 - w0, s1 - s0) / 2;
  const bx = (w0 + w1) / 2, by = (s0 + s1) / 2;               // centre of the visible piece: the visual target
  let best = { x: bx, y: by, d: cover(bx, by) };
  const cand = [best];
  const q = [{ x: w0 + h, y: s0 + h, h, d: cover(w0 + h, s0 + h) }];
  while (q.length) {
    q.sort((a, b) => (a.d + a.h) - (b.d + b.h));              // ascending: pop() takes the cell with the highest potential
    const c = q.pop();
    if (c.d + c.h - best.d < 0.03) break;                     // no remaining square can beat the best centre by > ~3 km
    const nh = c.h / 2;
    for (const [dx, dy] of [[-1, -1], [1, -1], [-1, 1], [1, 1]]) {
      const x = c.x + dx * nh, y = c.y + dy * nh, d = cover(x, y);
      const p = { x, y, d };
      if (d > best.d) best = p;
      cand.push(p);                                           // every centre ever tested is a legal label spot
      q.push({ x, y, h: nh, d });
    }
  }
  const lim = best.d * 0.72;                                  // a margin this wide still counts as roomy
  let sel = best, cd = Infinity;
  for (const p of cand) {
    if (p.d < lim) continue;
    const dd = (p.x - bx) ** 2 + (p.y - by) ** 2;
    if (dd < cd) { cd = dd; sel = p; }
  }
  return sel;
}

export function bboxArea(poly) { const r = poly[0], xs = r.map(v => v[0]), ys = r.map(v => v[1]); return (Math.max(...xs) - Math.min(...xs)) * (Math.max(...ys) - Math.min(...ys)); }
