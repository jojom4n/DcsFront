import { bboxArea, clipToFrame, polylabel, toLL } from './geo.js';
import { tplus } from './../main.js';
import { HB, bnd, cw, ch, focus, kk, label, loadImg, map, mpp, padBox, pt, redraw, vis } from './map.js';
import { edFlight, mapHover } from './../ui/route-edit.js';
import { FT, MONO, NM, PAL, S, T, TASKC, W, assess, api, baseOf, item, join, lay, now, own, replay, riskColor, rt, sel, st, toast, up } from './../state.js';
// ---------- Layer state (written here) ----------
export let sea = null, terr = null, terrKey = '';                // water mask, the territory GeoJSON source, its cache key
export let CNAT = null;                                          // web/countries.geojson: name anchor per country (centroid of its largest ring)

export const seaAt = (x, z) => {
  if (!sea) return null;
  const c = Math.floor((z - S.Terrain.Z0) / sea.cell), r = Math.floor((S.Terrain.X1 - x) / sea.cell);
  if (r < 0 || c < 0 || r >= sea.h || c >= sea.w) return null;
  return sea.d[(r * sea.w + c) * 4] > 128;
};
export const isSea = (x, z) => seaAt(x, z) ?? true;                            // outside the grid: no territory

export const TERR_C = { 1: 'Red', 2: 'Blue' };   // Side enum: 1 = Red, 2 = Blue - keys into PAL, read at draw time (the import graph is cyclic)
export function resetTerritory() { terr = null; terrKey = ''; }   // a theme switch: the fill colours are baked into the GeoJSON features
/// Territory: every cell belongs to the owner of the nearest town; the front is the zero line of
/// (distance to the nearest blue town − distance to the nearest red town). Recomputed only when ownership changes.
/// The grid runs in DCS metres (true ground distances); the fill leaves as GeoJSON whose edges are sampled
/// every 20 km, because a TM edge is curved on Mercator and a corner-to-corner straight line would be
/// kilometres off. The front line stays on the canvas: its points are projected individually.
export function territory() {
  const key = W.Owners.join('');
  if (terr && key === terrKey) return;
  terrKey = key;
  const N = S.Nodes, T = S.Terrain, PAD = 60000;
  let x0 = Infinity, x1 = -Infinity, z0 = Infinity, z1 = -Infinity;
  for (const n of N) { if (n.X < x0) x0 = n.X; if (n.X > x1) x1 = n.X; if (n.Z < z0) z0 = n.Z; if (n.Z > z1) z1 = n.Z; }
  x0 = Math.max(x0 - PAD, T.X0); x1 = Math.min(x1 + PAD, T.X1);
  z0 = Math.max(z0 - PAD, T.Z0); z1 = Math.min(z1 + PAD, T.Z1);
  const C = Math.max(1200, Math.sqrt((x1 - x0) * (z1 - z0) * N.length / 3e7) / 2);   // 1.2 km cells: fine enough that the traced edge needs no heroic smoothing
  const cols = Math.ceil((z1 - z0) / C), rows = Math.ceil((x1 - x0) / C);
  const ow = W.Owners, own = new Uint8Array(cols * rows), D = new Float32Array(cols * rows).fill(NaN);
  for (let r = 0; r < rows; r++) {
    const x = x1 - (r + 0.5) * C;
    for (let k = 0; k < cols; k++) {
      const z = z0 + (k + 0.5) * C;
      let best = 2.1e9, o = 0, bb = Infinity, br = Infinity;
      for (let i = 0; i < N.length; i++) {
        const dx = N[i].X - x, dz = N[i].Z - z, q = dx * dx + dz * dz;
        if (q < best) { best = q; o = ow[i]; }
        if (ow[i] === 2) { if (q < bb) bb = q; } else if (ow[i] === 1 && q < br) br = q;
      }
      // The water mask eats the cell of a coastal town and leaves a bare notch around it:
      // within 6 km of a town the town wins over the sea.
      if (isSea(x, z) && best > 3.6e7) continue;
      if (Math.min(bb, br) < 1.6e9) D[r * cols + k] = Math.sqrt(bb) - Math.sqrt(br);   // front only within 40 km of a town
      if (o && best <= 3.6e9) own[r * cols + k] = o;                                   // > 60 km from the nearest town: no territory
    }
  }
  const seg = [], P = (r, k) => [x1 - (r + 0.5) * C, z0 + (k + 0.5) * C];
  for (let r = 0; r < rows - 1; r++) for (let k = 0; k < cols - 1; k++) {
    const v = [D[r * cols + k], D[r * cols + k + 1], D[(r + 1) * cols + k + 1], D[(r + 1) * cols + k]];
    if (!v.every(Number.isFinite)) continue;                                // sea or a side with no towns
    const q = [P(r, k), P(r, k + 1), P(r + 1, k + 1), P(r + 1, k)];
    for (let e = 0; e < 4; e++) {
      const a = v[e], b = v[(e + 1) % 4], A = q[e], B = q[(e + 1) % 4], t = a / (a - b);
      if ((a < 0) !== (b < 0)) seg.push(A[0] + (B[0] - A[0]) * t, A[1] + (B[1] - A[1]) * t);
    }
  }
  terr = { seg, geo: terrGeo(own, cols, rows, C, x1, z0) };
  map?.getSource('terr')?.setData(terr.geo);
}

/// Cells -> polygons per owner: 3x3 majority filter first (the nearest-town grid leaves
/// single-cell speckles), then each owner's union boundary is traced as cell edges,
/// holes hang off the ring containing them, rings are Chaikin-smoothed and projected vertex by
/// vertex (a TM edge is curved on Mercator), edges sampled every 20 km.
export function terrGeo(own, cols, rows, C, x1, z0) {
  const g = majority(own, cols, rows);
  const feats = [];
  for (const o of [1, 2]) {
    const loops = traceLoops(g, cols, rows, o);
    // outer vs hole by nesting depth, not by ring sign: the trace direction is arbitrary
    const depth = loops.map(L => loops.filter(O => O !== L && inRing(L.ring[0], O.ring)).length);
    const polys = loops.filter((L, i) => depth[i] % 2 === 0).map(L => ({ ring: L.ring, area: Math.abs(L.area), hole: [] }));
    loops.forEach((L, i) => {
      if (depth[i] % 2 !== 1) return;
      let host = null;
      for (const O of polys) if (inRing(L.ring[0], O.ring) && (!host || O.area > host.area)) host = O;
      if (host) host.hole.push(L.ring);                                   // a hole with no host: dropped, it renders as nothing either way
    });
    for (const O of polys)
      feats.push({ type: 'Feature', properties: { c: PAL[TERR_C[o]] },
        geometry: { type: 'Polygon', coordinates: [ringLL(O.ring, C, x1, z0), ...O.hole.map(h => ringLL(h, C, x1, z0))] } });
  }
  return { type: 'FeatureCollection', features: feats };
}
/// Corner ring (cell corners) -> lat/lon: Chaikin x3 to take the stair step out, then every edge
/// sampled at <= 20 km so the TM curvature survives the projection.
function ringLL(ring, C, x1, z0) {
  let pts = ring.map(([k, r]) => [x1 - r * C, z0 + k * C]);
  for (let it = 0; it < 4; it++) {
    const q = [];
    for (let i = 0; i < pts.length; i++) {
      const a = pts[i], b = pts[(i + 1) % pts.length];
      q.push([a[0] + (b[0] - a[0]) / 4, a[1] + (b[1] - a[1]) / 4], [a[0] + 3 * (b[0] - a[0]) / 4, a[1] + 3 * (b[1] - a[1]) / 4]);
    }
    pts = q;
  }
  const out = [];
  for (let i = 0; i < pts.length; i++) {
    const a = pts[i], b = pts[(i + 1) % pts.length];
    const n = Math.max(1, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / 20000));
    for (let j = 0; j < n; j++) { const t = j / n, [la, lo] = toLL(a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, S.Map); out.push([lo, la]); }
  }
  return out;
}
/// 3x3 majority vote: an owned cell survives only if it is not outnumbered by the other side and
/// has at least one owned neighbour - a lone cell or a diagonal-only spur is a grid artefact, not territory.
function majority(own, cols, rows) {
  const g = new Uint8Array(cols * rows);
  for (let r = 0; r < rows; r++) for (let k = 0; k < cols; k++) {
    const o = own[r * cols + k];
    if (!o) continue;
    let n = 1, m = 0;
    for (let dr = -1; dr <= 1; dr++) for (let dk = -1; dk <= 1; dk++) {
      const rr = r + dr, kk = k + dk;
      if (rr < 0 || kk < 0 || rr >= rows || kk >= cols) continue;
      const v = own[rr * cols + kk];
      if (v === o) { if (!dr || !dk) n++; }                                // diagonals do not connect for survival
      else if (v) m++;
    }
    if (n >= 2 && n >= m) g[r * cols + k] = o;
  }
  return g;
}
/// Boundary of the owner-o union as closed corner rings [k, r] (cell corners), plus shoelace area.
function traceLoops(g, cols, rows, o) {
  const at = (r, k) => r >= 0 && k >= 0 && r < rows && k < cols && g[r * cols + k] === o;
  const key = (k, r) => k * 10000 + r, ek = (a, b) => a < b ? a * 1e8 + b : b * 1e8 + a;
  const adj = new Map();
  const link = (a, b) => { if (!adj.has(a)) adj.set(a, []); if (!adj.has(b)) adj.set(b, []); adj.get(a).push(b); adj.get(b).push(a); };
  for (let r = 0; r < rows; r++) for (let k = 0; k < cols; k++) {
    if (!at(r, k)) continue;
    if (!at(r - 1, k)) link(key(k + 1, r), key(k, r));                    // top
    if (!at(r + 1, k)) link(key(k, r + 1), key(k + 1, r + 1));            // bottom
    if (!at(r, k - 1)) link(key(k, r + 1), key(k, r));                    // left
    if (!at(r, k + 1)) link(key(k + 1, r), key(k + 1, r + 1));            // right
  }
  const used = new Set(), loops = [];
  for (const s0 of [...adj.keys()]) {
    if (!adj.get(s0).some(b => !used.has(ek(s0, b)))) continue;
    const ring = [];
    let cur = s0, prev = -1, closed = false;
    for (;;) {
      ring.push(cur);
      const cands = adj.get(cur).filter(b => b !== prev && !used.has(ek(cur, b)));
      if (!cands.length) break;
      // at a diagonal pinch (four edges at one corner) continue straight: that keeps two blobs
      // touching at a corner in one loop instead of splitting the smaller one off as a hole
      const dk = prev < 0 ? 0 : Math.floor(cur / 10000) - Math.floor(prev / 10000), dx = prev < 0 ? 0 : cur % 10000 - prev % 10000;
      const nx = cands.find(b => Math.floor(b / 10000) - Math.floor(cur / 10000) === dk && b % 10000 - cur % 10000 === dx) ?? cands[0];
      used.add(ek(cur, nx));
      prev = cur;
      if (nx === s0) { closed = true; break; }
      cur = nx;
    }
    if (!closed) continue;                                                 // stuck at a pinch: skip, the neighbour loop covers the blob
    const pts = ring.map(c => [Math.floor(c / 10000), c % 10000]);
    loops.push({ ring: pts, area: shoelace(pts) });
  }
  return loops;
}
const shoelace = (ring) => {
  let s = 0;
  for (let i = 0; i < ring.length; i++) { const [ak, ar] = ring[i], [bk, br] = ring[(i + 1) % ring.length]; s += ak * br - bk * ar; }
  return s / 2;
};
const inRing = ([k, r], ring) => {
  let inn = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const [ki, ri] = ring[i], [kj, rj] = ring[j];
    if ((ri > r) !== (rj > r) && k < (kj - ki) * (r - ri) / (rj - ri) + ki) inn = !inn;
  }
  return inn;
};

export function front(g) {
  const s = terr.seg, k = kk();
  g.beginPath();
  for (let i = 0; i < s.length; i += 4) { g.moveTo(...pt(s[i], s[i + 1])); g.lineTo(...pt(s[i + 2], s[i + 3])); }
  g.lineCap = g.lineJoin = 'round'; g.globalAlpha = 0.7; g.strokeStyle = PAL.sym; g.lineWidth = 5; g.stroke();
  g.globalAlpha = 1; g.strokeStyle = PAL.front; g.lineWidth = k < .8 ? 1.4 : 1.8; g.stroke();
  if (k < .8) { g.lineCap = 'butt'; return; }                 // low zoom: the front is a polyline, not a field of ticks
  // hachures: short ticks on the defender's side, every 26 px - the front reads as a line with an owner
  g.lineWidth = 1.2; g.globalAlpha = 0.55; g.beginPath();
  for (let i = 0, d = 13; i < s.length - 4; i += 4) {
    const [ax, ay] = pt(s[i], s[i + 1]), [bx, by] = pt(s[i + 2], s[i + 3]), len = Math.hypot(bx - ax, by - ay);
    if (!len) continue;
    const nx = -(by - ay) / len, ny = (bx - ax) / len;                       // perpendicular, toward the blue rear
    for (; d < len; d += 26) {
      const px = ax + (bx - ax) * (d / len), py = ay + (by - ay) * (d / len);
      g.moveTo(px, py); g.lineTo(px + nx * 6, py + ny * 6);
    }
    d -= len;
  }
  g.stroke(); g.globalAlpha = 1; g.lineCap = 'butt';
}

/// Tracks: dark line with light cross ties (rail signature), under the symbols
export function rails(g) {
  g.beginPath();
  for (const e of S.Edges) if (e.Rail) { const a = S.Nodes[e.A], b = S.Nodes[e.B]; g.moveTo(...pt(a.X, a.Z)); g.lineTo(...pt(b.X, b.Z)); }
  g.strokeStyle = 'rgba(5,7,12,.9)'; g.lineWidth = 3; g.stroke();
  g.setLineDash([5, 5]); g.strokeStyle = PAL.dim; g.globalAlpha = 0.75; g.lineWidth = 1.2; g.stroke(); g.setLineDash([]); g.globalAlpha = 1;
}

export function roads(g) {
  for (const pass of [false, true]) {
    g.beginPath();
    for (const e of S.Edges) {
      if (e.Pass !== pass || e.Rail) continue;
      const a = S.Nodes[e.A], b = S.Nodes[e.B];
      g.moveTo(...pt(a.X, a.Z)); g.lineTo(...pt(b.X, b.Z));
    }
    g.setLineDash(pass ? [4, 4] : []); g.strokeStyle = pass ? 'rgba(240,192,79,.45)' : 'rgba(143,160,175,.28)'; g.lineWidth = 1; g.stroke();
  }
  if (W.Wx.Snow) {                                                          // snow: pass closed
    g.beginPath();
    for (const e of S.Edges) if (e.Snow) { const a = S.Nodes[e.A], b = S.Nodes[e.B]; g.moveTo(...pt(a.X, a.Z)); g.lineTo(...pt(b.X, b.Z)); }
    g.setLineDash([2, 3]); g.strokeStyle = '#cfe8ff'; g.lineWidth = 3; g.stroke();
  }
  g.setLineDash([]);
}

export function towns(g) {
  const k = kk(), ab = lay.objs ? W.Objs.filter(o => o.Kind === 'Airbase') : [];
  for (const n of S.Nodes) {
    const [x, y] = pt(n.X, n.Z);
    if (!vis(x, y)) continue;
    const key = n.Key === n.Id;                                              // key place (axes, targets)
    if (k > 1.4 || key) { g.fillStyle = PAL.faint; g.fillRect(x - 1.5, y - 1.5, 3, 3); }
    if ((key ? k >= 0.9 : k > 2.2) && !ab.some(o => Math.abs(o.X - n.X) < 9000 && Math.abs(o.Z - n.Z) < 9000)) label(n.Name, x + 5, y - 4, key ? 'key' : 'dim');
  }
}

/// Clip a ring to a convex frame (Sutherland-Hodgman, one half-plane per edge): the part of a country
/// this map actually paints. The frame is the picture's four lon/lat corners — the DCS picture is
/// axis-aligned in map metres, so in lon/lat it is a skewed quadrilateral, never a bounding box.

/// Country names from geometry (web/countries.geojson, Natural Earth): one FIXED anchor per country and
/// frame. The country is clipped to the painted frame (the piece actually visible on this map), and the
/// anchor is the visual polylabel of the widest clipped piece: the name sits clear of every border, near
/// the middle of the widest open territory, never in a corner, on a border or over a bay. Projected live
/// every frame: panning and zooming can never move or detach a name.
export let CNATC = null;                                   // [frameKey, [{t, a, d}]]: a = label anchor lon/lat, d = inscribed radius deg
export function countries() {
  const fb = S.Tiles.img?.Bnd ? S.Tiles.img.Bnd : [bnd[0], [bnd[1][0], bnd[0][1]], bnd[1], [bnd[0][0], bnd[1][1]]];   // CCW corners of the painted picture, else of the scenario box: one label set on every basemap
  const key = String(fb);                                       // anchors depend on the frame only, never on the view
  if (!CNATC || CNATC[0] !== key) {
    CNATC = [key, CNAT.features.filter(f => f.properties.name).map(f => {
      const polys = (f.geometry.type === 'MultiPolygon' ? f.geometry.coordinates : [f.geometry.coordinates])
        .sort((p, q) => bboxArea(q) - bboxArea(p));           // main landmass first
      let best = null;
      for (const poly of polys) {                             // every piece that meets the frame: the widest one wins
        const clipped = clipToFrame(poly[0], fb);
        if (!clipped) continue;
        const p = polylabel(clipped);
        if (!best || p.d > best.d) best = { t: f.properties.name, a: [p.x, p.y], d: p.d };
      }
      return best;
    }).filter(Boolean)];
  }
  const lp = document.getElementById('layers');
  const lr = lp && !lp.hidden ? lp.getBoundingClientRect() : null;
  for (const e of CNATC[1]) {
    const p = map.project(e.a);                                        // live: the name is glued to its geo point
    const f = e.d > 2 ? 21 : e.d > 0.9 ? 17 : 15;                    // like on real maps: the roomier the country, the bigger its name
    const w = e.t.length * f * 0.82;             // approximate label width with the 0.14em tracking
    if (lr && p.y > lr.top - 20 && p.y < lr.bottom + 20 &&
        Math.min(p.x + w / 2, lr.right) - Math.max(p.x - w / 2, lr.left) > w * 0.5) continue;   // label would sit under the panel
    label(e.t, p.x, p.y, 'cnat', f);
  }
}



/// Focal points: one cross per axis between the front places
export function fronts(g) {
  const k = kk();
  W.Fronts.forEach((f, i) => {
    if (!f) return;
    const a = S.Nodes[f[0]], b = S.Nodes[f[1]], pa = pt(a.X, a.Z), pb = pt(b.X, b.Z), x = (pa[0] + pb[0]) / 2, y = (pa[1] + pb[1]) / 2;
    g.strokeStyle = PAL.front; g.lineWidth = 2.4; g.lineCap = 'square';
    g.beginPath(); g.moveTo(x - 7, y - 7); g.lineTo(x + 7, y + 7); g.moveTo(x + 7, y - 7); g.lineTo(x - 7, y + 7); g.stroke();
    g.lineCap = 'butt';
    if (k > 0.8 && S.Axes?.[i]) label(S.Axes[i].Name, x + 11, y + 15, 'fr');   // a front can sit on an axis the map defines no name for
  });
}

let threatBuf = null;
const rgba = (hex, a) => {
  const m = /^#([\da-f]{6})$/i.exec(hex);
  if (!m) return hex;
  const n = parseInt(m[1], 16);
  return `rgba(${n >> 16 & 255},${n >> 8 & 255},${n & 255},${a})`;
};
/// A hot ring is a tinted disc, never a white core: the overlay is a transparent canvas over MapLibre,
/// so an opaque centre would cover the site, its label and the terrain below. The buffer unions the rings,
/// then one source-over pass tints them at most 25 % over the basemap.
function threatGradients(g, rings) {
  if (!rings.length) return;
  const w = cw(), h = ch(), r = devicePixelRatio || 1;
  threatBuf ??= document.createElement('canvas');
  const b = threatBuf, x = b.getContext('2d');
  if (b.width !== Math.round(w * r) || b.height !== Math.round(h * r)) { b.width = Math.round(w * r); b.height = Math.round(h * r); }
  x.setTransform(r, 0, 0, r, 0, 0); x.globalCompositeOperation = 'source-over'; x.globalAlpha = 1; x.clearRect(0, 0, w, h);
  for (const q of rings) {
    const gr = x.createRadialGradient(q.x, q.y, q.r * .45, q.x, q.y, q.r);
    gr.addColorStop(0, rgba(q.color, 0)); gr.addColorStop(.62, rgba(q.color, .07)); gr.addColorStop(1, rgba(q.color, .25));
    x.beginPath(); x.arc(q.x, q.y, q.r, 0, 7); x.fillStyle = gr; x.fill();
  }
  g.save(); g.setTransform(1, 0, 0, 1, 0, 0); g.globalCompositeOperation = 'source-over'; g.globalAlpha = 1; g.drawImage(b, 0, 0); g.restore();
}
export function threats(g) {
  const layerAgl = lay.alt * FT, gradients = [], draws = [], exposed = new Set(), ids = new Set(), routeLines = [], routePoints = [];
  const addFlight = id => {
    if (!id || !W.fl.has(id)) return;
    const f = W.fl.get(id); ids.add(id);
    const r = rt(f); if (r?.length) routeLines.push(r);       // never join two different sorties into one polyline
  };
  if (sel?.t === 'f') addFlight(sel.id); else if (W.pf) addFlight(W.pf.Id);
  for (const id of hovFlights(hov)) addFlight(id);
  if (hov?.[0] === 'q') routePoints.push(...hovPts(hov, true));       // offered package: every base-to-target hop
  for (const id of ids) if (assess.id === id) {
    const data = assess.lines.find(l => l.id === 'airdefense')?.data;
    for (const leg of data?.legs ?? []) for (const s of leg.sites ?? []) exposed.add(s.name);
  }
  const nearRoute = (x, z, R) => {
    for (const p of routePoints) if (Math.hypot(p.X - x, p.Z - z) < R) return true;
    for (const r of routeLines) {
      if (r.length === 1 && Math.hypot(r[0].X - x, r[0].Z - z) < R) return true;
      for (let i = 1; i < r.length; i++) {
        const a = r[i - 1], b = r[i], dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
        const t = l2 ? Math.max(0, Math.min(1, ((x - a.X) * dx + (z - a.Z) * dz) / l2)) : 0;
        if (Math.hypot(x - (a.X + t * dx), z - (a.Z + t * dz)) < R) return true;
      }
    }
    return false;
  };
  const keys = new Set();
  for (const s of [sel, mapHover]) if (s && ['o', 'u', 'c'].includes(s.t)) keys.add(s.t + s.id);
  const ring = (x, z, r, enemy, name, key) => {
    const [X, Y] = pt(x, z), R = r / mpp();
    if (!vis(X, Y, R + 20)) return;
    const hot = enemy && (keys.has(key) || (!!name && exposed.has(name)) || nearRoute(x, z, r));
    if (hot) gradients.push({ x: X, y: Y, r: R, color: PAL.Red });
    draws.push({ X, Y, R, enemy, name, hot });
  };
  for (const o of W.Objs)
    if (o.Kind === 'Sam' && o.Health > 0.3 && o.Missiles !== 0) {
      const R = (layerAgl > o.MaxAlt || layerAgl < o.MinAlt) ? 0 : o.Range;
      if (R > 0) ring(o.X, o.Z, R, !own(o), o.Sys, 'o' + o.Id);
    }
  if (layerAgl < 3800) for (const u of W.Units) if (u.Kind === 'Shorad' && !own(u)) ring(u.X, u.Z, 9000, true, '', 'u' + u.Id);
  for (const c of W.Convoys) if (c.Navy && c.Range) ring(c.X, c.Z, c.Range, !own(c), c.What, 'c' + c.Id);
  threatGradients(g, gradients);
  g.globalAlpha = 1;
  for (const q of draws) {
    if (q.enemy) { g.setLineDash(q.hot ? [2, 3] : [5, 4]); g.strokeStyle = PAL.Red; }
    else { g.setLineDash([1, 4]); g.strokeStyle = PAL.Blue; g.globalAlpha = 0.5; }
    g.beginPath(); g.arc(q.X, q.Y, q.R, 0, 7); g.lineWidth = q.hot ? 1.8 : 1; g.stroke(); g.setLineDash([]); g.globalAlpha = 1;
    if (q.enemy && q.name && q.R > 34) label(q.name, q.X - 14, q.Y - q.R + 13, 'thr');
  }
}

/// Early-warning radars: range up to the radar horizon 4120·(sqrt(30) + sqrt(altitude)) m like Sim.Radar.
// ponytail: horizon from layer height above ground - terrain shadowing is missing in the browser.
export function radar(g) {
  const hor = 4120 * (Math.sqrt(30) + Math.sqrt(lay.alt * FT));
  for (const o of W.Objs) {
    if (o.Kind !== 'Ewr' || o.Health <= 0.3) continue;
    const [X, Y] = pt(o.X, o.Z), R = Math.min(o.Range, hor) / mpp();
    if (!vis(X, Y, R + 20)) continue;
    g.beginPath(); g.arc(X, Y, R, 0, 7);
    g.globalAlpha = 0.55; g.setLineDash([10, 6]); g.strokeStyle = own(o) ? PAL.Blue : PAL.warn; g.lineWidth = 1; g.stroke(); g.setLineDash([]); g.globalAlpha = 1;
  }
}

/// Supply routes: own formations -> the depot supplying them (colour = supply), remaining route of the convoys (enemy: position only).
export function supply(g) {
  g.lineWidth = 1; g.globalAlpha = 0.55;
  for (const u of W.Units) {
    const d = W.ob.get(u.Dp);
    if (!d) continue;
    g.strokeStyle = u.Supply < 0.35 ? PAL.red : u.Supply < 0.7 ? PAL.warn : PAL.ok;
    g.beginPath(); g.moveTo(...pt(u.X, u.Z)); g.lineTo(...pt(d.X, d.Z)); g.stroke();
  }
  g.setLineDash([4, 4]); g.lineWidth = 1.3; g.globalAlpha = 0.75;
  for (const c of W.Convoys) {
    const port = c.Ship && !c.Navy && W.Objs.find(o => o.Name === c.To);
    if (!c.Path.length && !port) continue;
    g.beginPath(); g.moveTo(...pt(c.X, c.Z));
    if (port) g.lineTo(...pt(port.X, port.Z));                              // sea route to the port
    for (const n of c.Path) g.lineTo(...pt(S.Nodes[n].X, S.Nodes[n].Z));
    g.strokeStyle = PAL[c.Side]; g.stroke();
  }
  g.setLineDash([]); g.globalAlpha = 1;
}

export function glyph(g, k, x, y, r) {
  g.beginPath();
  switch (k) {
    case 'Sam': g.moveTo(x, y - r); g.lineTo(x + r, y + r * 0.8); g.lineTo(x - r, y + r * 0.8); g.closePath(); break;
    case 'Ewr': g.moveTo(x - r, y + r * 0.5); g.arc(x, y + r * 0.5, r, Math.PI, 0); g.closePath(); break;
    case 'Depot': g.rect(x - r, y - r, 2 * r, 2 * r); break;
    case 'Factory': g.moveTo(x - r, y + r); g.lineTo(x - r, y - r * 0.2); g.lineTo(x, y - r); g.lineTo(x + r, y - r * 0.2); g.lineTo(x + r, y + r); g.closePath(); break;
    case 'Port': g.moveTo(x - r, y - r * 0.3); g.lineTo(x + r, y - r * 0.3); g.lineTo(x + r * 0.6, y + r); g.lineTo(x - r * 0.6, y + r); g.closePath(); break;
    case 'Bridge': g.rect(x - r * 1.2, y - r * 0.45, r * 2.4, r * 0.9); break;
    case 'Cp': g.moveTo(x - r * 0.7, y + r); g.lineTo(x - r * 0.7, y - r); g.lineTo(x + r, y - r * 0.4); g.lineTo(x - r * 0.7, y + r * 0.2); g.closePath(); break;
    default: g.arc(x, y, r, 0, 7);
  }
}

export function objs(g) {
  const k = kk();
  for (const o of W.Objs) {
    const [x, y] = pt(o.X, o.Z), ab = o.Kind === 'Airbase';
    if (!vis(x, y) || (!ab && k < 0.9 && o.Kind !== 'Sam' && o.Kind !== 'Ewr')) continue;
    const dead = o.Health < 0.3, r = ab ? 7.5 : 5.5;
    HB.push(['o', o.Id, x, y]);
    g.globalAlpha = dead ? 0.55 : o.Seen && now() - T(o.Seen) > 6 * 3600e3 ? 0.6 : 1;
    glyph(g, o.Kind, x, y, r);
    g.fillStyle = PAL[o.Side] || PAL.None; g.fill(); g.strokeStyle = PAL.sym; g.lineWidth = 1.3; g.stroke();
    if (ab) {
      const b = S.Bases.find(b => b.Id === o.BaseId), a = (b?.RwyHdg ?? 0) * Math.PI / 180;
      g.lineWidth = 2.4; g.beginPath();
      g.moveTo(x - Math.sin(a) * 6, y + Math.cos(a) * 6); g.lineTo(x + Math.sin(a) * 6, y - Math.cos(a) * 6); g.stroke();
    }
    if (dead) { g.strokeStyle = PAL.red; g.lineWidth = 2; g.beginPath(); g.moveTo(x - r, y - r); g.lineTo(x + r, y + r); g.moveTo(x + r, y - r); g.lineTo(x - r, y + r); g.stroke(); }
    g.globalAlpha = 1;
    if (ab ? k > 0.75 : k > 2.4) label(o.Name, x + r + 3, y + 4, ab ? 'ab' : '');
  }
}

export function convoys(g) {
  for (const c of W.Convoys) {
    const [x, y] = pt(c.X, c.Z);
    if (!vis(x, y)) continue;
    HB.push(['c', c.Id, x, y]);
    g.fillStyle = PAL[c.Side]; g.strokeStyle = PAL.sym; g.lineWidth = 1;
    if (c.Ship) {                                                           // Rumpf + Aufbau
      g.beginPath(); g.moveTo(x - 9, y - 2); g.lineTo(x + 9, y - 2); g.lineTo(x + 6, y + 4); g.lineTo(x - 6, y + 4); g.closePath(); g.fill(); g.stroke();
      g.beginPath(); g.rect(x - 2, y - 7, 5, 5); g.fill(); g.stroke();
      if (kk() > 1.3) label(c.Navy ? c.What : `Freighter → ${c.To}`, x + 12, y + 4);
    } else if (c.Rail) { g.beginPath(); g.rect(x - 9, y - 3, 18, 6); g.fill(); g.stroke(); for (const d of [-3, 3]) { g.beginPath(); g.moveTo(x + d, y - 3); g.lineTo(x + d, y + 3); g.stroke(); } }
    else for (const d of [-5, 0, 5]) { g.beginPath(); g.rect(x + d - 2, y - 2, 4, 4); g.fill(); g.stroke(); }
  }
}

/// Formations: own a rectangle, enemy a diamond, echelon (II battalion, III regiment, X brigade) above it, strength below
export function units(g) {
  const occ = {}, sp = S.Nodes, k = kk();
  const security = (p, x, y) => {
    g.beginPath();
    if (own(p)) g.rect(x - 5, y - 3.5, 10, 7); else { g.moveTo(x, y - 5.5); g.lineTo(x + 6, y); g.lineTo(x, y + 5.5); g.lineTo(x - 6, y); g.closePath(); }
    g.fillStyle = PAL[p.Side]; g.fill(); g.strokeStyle = PAL.sym; g.lineWidth = 1; g.stroke();
  };
  if (k < 1.4) {                                               // low zoom: numbered platoon clusters, stable in world space
    const cells = new Map(), cell = 34 * mpp();
    for (const p of W.Line || []) {
      const [x, y] = pt(p.X, p.Z); if (!vis(x, y)) continue;
      const key = `${p.Side}|${Math.floor(p.X / cell)},${Math.floor(p.Z / cell)}`;
      if (!cells.has(key)) cells.set(key, []);
      cells.get(key).push({ p, x, y });
    }
    for (const group of cells.values()) {
      if (group.length === 1) { const { p, x, y } = group[0]; security(p, x, y); continue; }
      const x = group.reduce((n, q) => n + q.x, 0) / group.length, y = group.reduce((n, q) => n + q.y, 0) / group.length, p = group[0].p;
      g.save(); g.beginPath(); g.arc(x, y, 10, 0, 7); g.fillStyle = 'rgba(5,7,12,.88)'; g.fill(); g.strokeStyle = PAL[p.Side]; g.lineWidth = 1.4; g.stroke();
      g.fillStyle = PAL.text; g.font = `700 10px ${MONO}`; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText(String(group.length), x, y + .5); g.restore();
    }
  } else for (const p of W.Line || []) {                         // high zoom: every road platoon is visible
    const [x, y] = pt(p.X, p.Z); if (vis(x, y)) security(p, x, y);
  }
  for (const u of W.Units) {
    const [ux, uy] = pt(u.X, u.Z);
    let x = ux, y = uy;
    if (!vis(x, y)) continue;
    const key = Math.round(u.Z / mpp() / 22) + ',' + Math.round(-u.X / mpp() / 22), n = occ[key] = (occ[key] || 0) + 1;   // grid in world coordinates: stacks stay put while panning
    y += (n - 1) * 20;
    HB.push(['u', u.Id, x, y]);
    const mine = own(u), yb = y + (mine ? 9 : 12);
    if (mine && u.Path.length && k > 1.1) {                                   // march target
      const t = sp[u.Path[0]];
      g.strokeStyle = u.Order === 'attack' ? PAL.front : PAL.faint; g.lineWidth = 1.2; g.setLineDash([2, 3]);
      g.beginPath(); g.moveTo(x, y); g.lineTo(...pt(t.X, t.Z)); g.stroke(); g.setLineDash([]);
    }
    g.globalAlpha = !mine && u.Seen && now() - T(u.Seen) > 2 * 3600e3 ? 0.5 : 1;
    g.beginPath();
    if (mine) g.rect(x - 10, y - 7, 20, 14); else { g.moveTo(x, y - 10); g.lineTo(x + 11, y); g.lineTo(x, y + 10); g.lineTo(x - 11, y); g.closePath(); }
    // APP-6 lite: ink plate, faction frame, faction weapon sign - the frame carries the side, so the
    // symbol stays legible over the DCS picture at every zoom
    g.fillStyle = 'rgba(5,7,12,.82)'; g.fill();
    g.strokeStyle = PAL[u.Side]; g.lineWidth = 1.6; g.stroke();
    g.strokeStyle = PAL[u.Side]; g.lineWidth = 1.2; g.beginPath();
    const X = (a, b) => { g.moveTo(x - a, y - b); g.lineTo(x + a, y + b); g.moveTo(x + a, y - b); g.lineTo(x - a, y + b); };
    switch (u.Kind) {
      case 'Armor': g.ellipse(x, y, 5.5, 3, 0, 0, 7); break;
      case 'Mech': g.ellipse(x, y, 5.5, 3, 0, 0, 7); X(5, 3.5); break;
      case 'Motor': X(5, 3.5); g.moveTo(x, y - 4); g.lineTo(x, y + 4); break;
      case 'Art': g.arc(x, y, 2.2, 0, 7); g.fillStyle = PAL[u.Side]; g.fill(); break;
      case 'Shorad': g.moveTo(x - 4.5, y + 3); g.arc(x, y + 3, 4.5, Math.PI, 0); break;
      default: g.moveTo(x - 4, y + 3); g.lineTo(x, y - 3); g.lineTo(x + 4, y + 3);   // unarmoured: open triangle
    }
    g.stroke();
    const ech = /Rgt\b/.test(u.Name) ? 'III' : /Brigade|Brig\./.test(u.Name) && !/Btl|Abt/.test(u.Name) ? 'X' : 'II';
    g.font = `700 8.5px ${MONO}`; g.textAlign = 'center'; g.lineWidth = 2.5; g.strokeStyle = PAL.sym; g.fillStyle = PAL.text;
    g.strokeText(ech, x, y - (mine ? 9 : 12)); g.fillText(ech, x, y - (mine ? 9 : 12)); g.textAlign = 'start';
    if (u.Str >= 0) { g.globalAlpha *= 0.85; g.fillStyle = PAL.sym; g.fillRect(x - 10, yb, 20, 2.5); g.globalAlpha /= 0.85; g.fillStyle = u.Str < 0.35 ? PAL.red : u.Str < 0.7 ? PAL.warn : PAL.ok; g.fillRect(x - 10, yb, 20 * Math.min(1, u.Str), 2.5); }
    g.globalAlpha = 1;
    if (k > 2.6) label(u.Name.replace(/\s*\(.*?\)/, ''), x + 12, y + 4, 'dim');
  }
}

export function heading(f) {
  const t = now(), n = f.Route.find(r => T(r.T) > t);
  return n ? Math.atan2(n.Z - f.Z, n.X - f.X) : 0;
}

/// Planned position of an own flight at time t from the waypoint times (like Air.PosAt); null = not airborne.
export function posAt(f, t) {
  const r = f.Route;
  if (!r.length || t < T(r[0].T) || t > T(r[r.length - 1].T)) return null;
  for (let i = 1; i < r.length; i++) {
    const a = r[i - 1], b = r[i], tb = T(b.T);
    if (t > tb) continue;
    const k = b.Kind === 'orbit2' ? 0 : (t - T(a.T)) / Math.max(1000, tb - T(a.T));
    return { X: a.X + (b.X - a.X) * k, Z: a.Z + (b.Z - a.Z) * k, h: Math.atan2(b.Z - a.Z, b.X - a.X) };
  }
  return null;
}

export function flights(g) {
  const s = sel?.t === 'f' ? sel.id : -1, t = now() + tplus * 60e3, k = kk();
  for (const f of W.Flights) {
    let p = f, hd;
    if (tplus) { if (f.Src || /landed|lost/.test(f.Status) || !(p = posAt(f, t))) continue; hd = p.h; }   // time slider: plan instead of situation
    else { if (!up(f) || f.Status === 'landed') continue; const q = !f.InDcs && posAt(f, t); if (q) { p = q; hd = q.h; } else hd = heading(f); }   // abstract: route as in Air.PosAt, smooth
    const [x, y] = pt(p.X, p.Z);
    if (!vis(x, y)) continue;
    HB.push(['f', f.Id, x, y]);
    if (f.Player) { g.globalAlpha = .5; g.strokeStyle = PAL.accent; g.lineWidth = 1.2; g.beginPath(); g.arc(x, y, 13, 0, 7); g.stroke(); g.globalAlpha = 1; }
    g.save(); g.translate(x, y); g.rotate(hd); g.globalAlpha = tplus ? 0.55 : 1;
    g.beginPath(); g.moveTo(0, -10); g.lineTo(7, 7); g.lineTo(0, 3.5); g.lineTo(-7, 7); g.closePath();
    g.fillStyle = f.Src ? PAL.Red : f.Player ? PAL.accent : PAL[f.Side]; g.fill(); g.strokeStyle = PAL.sym; g.lineWidth = f.Player ? 1.2 : 1; g.stroke(); g.restore();
    const me = f.Player || f.Id === s;
    if (f.Src) label(`${f.N}× ?`, x + 10, y - 6, 'thr');
    else if (k > 0.9 || me) label(f.Callsign, x + 10, y - 6, f.Player ? 'key' : '');
  }
}

/// Line under the pointer (package, flight or new tasking) -> those routes on the map, and the view moves to
/// show them: the frag order and the map are read together, and a package whose routes are never in view is
/// not a package the player can judge.
export let hov = null;

// Offered proposals have no Flight records until they are ordered. Fetch their engine-built routes only
// for the hovered proposal/elements; the key changes when the proposal or one of its elements changes.
const previewRoutes = new Map(), previewLoads = new Map();
const proposal = h => {
  const m = /^q(\d+)(?:e(\d+))?$/.exec(h ?? '');
  if (!m) return null;
  const q = (W.Proposals ?? [])[+m[1]], element = m[2] === undefined ? null : +m[2];
  return q && (element === null || q.El[element]) ? { q, element } : null;
};
const previewKey = (q, i) => {
  const e = q.El[i];
  return `${W.Save}|${q.Code}|${i}|${e.Sqn}|${e.Task}|${e.Tot}|${q.X}|${q.Z}`;
};
const previewRoute = (q, i) => previewRoutes.get(previewKey(q, i));
function loadPreview(q, i) {
  const key = previewKey(q, i);
  if (previewRoutes.has(key)) return Promise.resolve(previewRoutes.get(key));
  if (previewLoads.has(key)) return previewLoads.get(key);
  const p = api('preview', { Off: q.Off, Code: q.Code, Element: i })
    .then(r => { previewRoutes.set(key, r); return r; })
    .catch(e => { toast(e.message); return null; })
    .finally(() => previewLoads.delete(key));
  previewLoads.set(key, p);
  return p;
}
function loadPreviews(h, x) {
  if (!x) return;
  const { q, element } = x, indices = element === null ? q.El.map((_, i) => i) : [element];
  const center = map?.getCenter(), zoom = map?.getZoom();
  Promise.all(indices.map(i => loadPreview(q, i))).then(() => {
    if (hov !== h) return;                                           // a newer hover owns the map now
    const c = map?.getCenter();
    // Do not fight a pan or zoom made while the engine route was in flight.
    if (lay.hoverFrames && map && center && c && c.lng === center.lng && c.lat === center.lat && map.getZoom() === zoom) focus(hovPts(h, true), true);
    redraw();
  });
}
export const hovFlights = h => !h ? [] : h[0] === 'p' ? W.Flights.filter(f => f.Pkg === +h.slice(1)).map(f => f.Id)
  : h[0] === 'f' ? [+h.slice(1)] : [];
/// The points the line under the pointer belongs to, and the box the map is framed on. Hover passes
/// full=true: a flight includes start and landing, a package includes every element route, and an offered
/// package includes every engine route. Until it arrives, the cheap base-to-target hop is only a loading preview.
export const hovPts = (h, full = h?.[0] === 'f') => {
  const p = [];
  for (const id of hovFlights(h)) {
    const r = W.fl.get(id)?.Route ?? [], t = full ? r : r.filter(q => q.Kind !== 'start' && q.Kind !== 'land');
    p.push(...(t.length ? t : r));                                                  // an aborted flight with no task left still frames what it has
  }
  const x = proposal(h);
  if (x) {
    const { q, element } = x, indices = element === null ? q.El.map((_, i) => i) : [element];
    let hop = false;
    for (const i of indices) {
      const r = full ? previewRoute(q, i) : null;
      if (r?.length) p.push(...r);
      else {
        const e = q.El[i], u = baseOf(W.sq.get(e.Sqn));
        if (u) p.push({ X: u.X, Z: u.Z });
        hop = true;
      }
    }
    if (hop) p.push({ X: q.X, Z: q.Z });
  }
  return p;
};
/// What a pointer over a list line means: an ordered package, one of its flights, a flight symbol (the ATO
/// timeline and the map use data-t="f"), a single new tasking, or an offered package/element (data-prop).
const HOVS = '[data-fl], [data-t="f"][data-id], [data-prop], [data-pkg]';
const hovKey = el => !el ? null : el.dataset.fl ? 'f' + el.dataset.fl
  : el.dataset.prop ?? (el.dataset.pkg ? 'p' + el.dataset.pkg : 'f' + el.dataset.id);
let mx = 0, my = 0;                                                  // where the pointer is, for the re-resolve below
addEventListener('pointermove', e => { mx = e.clientX; my = e.clientY; });
function frameHover(h) {
  hov = h;
  if (lay.hoverFrames) focus(hovPts(h, true), true);                           // opt-in: a hovered route is framed in full; off, hover only highlights it
  redraw();
  loadPreviews(h, proposal(h));
}
addEventListener('mouseover', e => {
  const h = hovKey(e.target.closest?.(HOVS));
  if (h === hov) return;
  frameHover(h);
});
/// The lists are rebuilt on every poll, so the row under the cursor is re-resolved after every render.
/// An unchanged key never moves the camera, so polling does not fight the player's own panning.
export const rehover = () => {
  if (!mx) return;
  const h = hovKey(document.elementFromPoint(mx, my)?.closest?.(HOVS));
  if (h === hov) return;
  frameHover(h);
};

/// Routes: own flight, selected flight (+ its package), flight under the pointer. Waypoints of the editable
/// flight are larger. Every one of them is a flight the frag order lists, and an enemy contact reaches the
/// browser with an empty route (CampaignView) - so drawing what is listed shows the player's own routes and
/// cannot hand over an enemy's; gating on the player's side only lost the route of flights the list names.
export function routes(g) {
  const show = new Map();
  if (W.pf && W.pf.Status !== 'landed' && W.pf.Status !== 'lost') show.set(W.pf.Id, 2);
  const sf = sel?.t === 'f' ? W.fl.get(sel.id) : null;
  if (sf) { for (const f of W.Flights) if (f.Pkg === sf.Pkg && !show.has(f.Id)) show.set(f.Id, 1); show.set(sf.Id, 2); }
  if (sel?.t === 'p') for (const f of W.Flights) if (f.Pkg === sel.id) show.set(f.Id, 2);   // a chosen package: every element, none dimmed
  for (const id of hovFlights(hov)) if (W.fl.has(id)) show.set(id, 2);
  const x = proposal(hov);
  if (x) {                                                // offered package/element: engine route, or a hop while it loads
    const { q, element } = x, indices = element === null ? q.El.map((_, i) => i) : [element];
    const [tx, ty] = pt(q.X, q.Z);
    for (const i of indices) {
      const e = q.El[i], r = previewRoute(q, i), u = baseOf(W.sq.get(e.Sqn));
      if (!r?.length && !u) continue;
      const c = TASKC[e.Task] || PAL.dim;
      g.strokeStyle = c; g.globalAlpha = e.Core ? 0.95 : 0.55; g.lineWidth = e.Core ? 2.2 : 1.4; g.setLineDash([6, 4]);
      if (r?.length) {
        const xy = r.map(p => pt(p.X, p.Z));
        g.beginPath(); g.moveTo(...xy[0]);
        for (let j = 1; j < xy.length; j++) g.lineTo(...xy[j]);
        g.stroke();
      } else {
        const [bx, by] = pt(u.X, u.Z);
        g.beginPath(); g.moveTo(bx, by); g.lineTo(tx, ty); g.stroke();
        g.globalAlpha = e.Core ? 0.95 : 0.6; g.fillStyle = c;          // where the element lifts off
        g.beginPath(); g.arc(bx, by, 2.6, 0, 7); g.fill();
      }
      g.setLineDash([]);
    }
    g.globalAlpha = 1; g.strokeStyle = PAL.text; g.lineWidth = 1.6;
    g.beginPath(); g.rect(tx - 6, ty - 6, 12, 12); g.stroke();
  }
  const ed = edFlight();
  for (const [id, lvl] of [...show].sort((a, b) => a[1] - b[1])) {
    const f = W.fl.get(id), r0 = rt(f);
    if (!r0?.length) continue;
    // airborne flight: the line starts at the symbol and runs ahead, not back to the field it left
    const nowT = now(), live = up(f) ? posAt(f, nowT) : null;
    const r = live ? [{ ...live, Kind: 'pos', num: -1 }, ...r0.filter(p => T(p.T) > nowT).map(p => ({ ...p, num: r0.indexOf(p) }))]
      : r0.map((p, i) => ({ ...p, num: i }));
    const xy = r.map(p => pt(p.X, p.Z));
    const c = f.Player ? PAL.accent : TASKC[f.Task] || PAL.dim;   // your own flight: always the action gold; the others wear their family tint
    const data = assess.id === f.Id ? assess.lines.find(l => l.id === 'airdefense')?.data : null;
    const exposure = data?.legs?.length === r0.length - 1 ? data.legs : null;
    const baseAlpha = lvl === 2 || f.Player ? 0.95 : 0.5, width = lvl === 2 ? 2.2 : 1.3;
    g.save(); g.lineJoin = g.lineCap = 'round';
    for (let i = 1; i < r.length; i++) {
      const a = r[i - 1], b = r[i], legIndex = b.num, leg = legIndex > 0 ? exposure?.[legIndex - 1] : null;
      const egress = a.Kind === 'egress' || b.Kind === 'egress';
      g.globalAlpha = baseAlpha * (egress ? .45 : 1);
      g.strokeStyle = leg && (lvl === 2 || f.Player) ? riskColor(leg.risk || 0) : c;
      g.lineWidth = egress ? Math.max(1, width - .7) : width;
      g.setLineDash(egress ? [2, 5] : []);
      g.beginPath(); g.moveTo(...xy[i - 1]); g.lineTo(...xy[i]); g.stroke();
      if (lvl === 2 && kk() > 1.35 && !egress && Math.hypot(xy[i][0] - xy[i - 1][0], xy[i][1] - xy[i - 1][1]) > 55) {
        const dx = b.X - a.X, dz = b.Z - a.Z, hdg = (Math.atan2(dz, dx) * 180 / Math.PI + 360) % 360;
        const dst = Math.hypot(dx, dz) / NM, oa = r0[legIndex - 1], ob = r0[legIndex];
        const minutes = leg?.minutes ?? (oa && ob ? Math.max(0, (T(ob.T) - T(oa.T)) / 60000) : 0);
        label(`${Math.round(hdg) % 360}° · ${dst.toFixed(0)} NM · ${Math.round(minutes)} min`, (xy[i][0] + xy[i - 1][0]) / 2, (xy[i][1] + xy[i - 1][1]) / 2 - 5, 'leg');
      }
    }
    g.setLineDash([]); g.lineDashOffset = 0;
    if (lvl === 2) {
      // the dash runs toward the target: which way the flight goes; egress keeps its reduced style
      g.setLineDash([3, 9]); g.lineDashOffset = -(performance.now() / 45) % 12; g.strokeStyle = PAL.text; g.globalAlpha = 0.75; g.lineWidth = 1.4;
      for (let i = 1; i < r.length; i++) {
        if (r[i - 1].Kind === 'egress' || r[i].Kind === 'egress') continue;
        g.beginPath(); g.moveTo(...xy[i - 1]); g.lineTo(...xy[i]); g.stroke();
      }
      g.setLineDash([]); g.lineDashOffset = 0; g.globalAlpha = 0.95; g.strokeStyle = c;
      const placed = [];
      const fo = g.font; g.font = '600 10px ' + MONO;
      r.forEach((p, i) => {
        if (p.Kind === 'pos') return;                                          // the live position is the symbol itself
        const [x, y] = xy[i], mid = p.num > 0 && p.num < r0.length - 1, big = f === ed && mid;
        g.beginPath();
        if (p.Kind === 'target') g.rect(x - 6, y - 6, 12, 12);
        else if (p.Kind === 'ip') { g.moveTo(x, y - 7); g.lineTo(x + 6.5, y + 5); g.lineTo(x - 6.5, y + 5); g.closePath(); }
        else g.arc(x, y, big ? 6 : 4, 0, 7);
        g.fillStyle = PAL.bg; g.fill(); g.lineWidth = 1.6; g.stroke();
        if (mid) {
          // waypoint number: never over another label (first free one of the 4 offsets)
          const w = g.measureText(String(p.num)).width + 4, offs = [[8, 4], [-w - 8, 4], [8, 18], [-w - 8, -6]];
          let o = offs[0];
          for (const c of offs) if (!placed.some(d => x + c[0] - 2 < d[2] && x + c[0] + w + 2 > d[0] && y + c[1] - 11 < d[3] && y + c[1] + 3 > d[1])) { o = c; break; }
          placed.push([x + o[0] - 2, y + o[1] - 11, x + o[0] + w + 2, y + o[1] + 3]);
          label(String(p.num), x + o[0], y + o[1], 'wp');
        }
      });
      g.font = fo;
    }
    g.restore();
  }
}

export function selPos() {
  const o = item(sel);
  if (!o) return null;
  const b = HB.find(b => b[0] === sel.t && b[1] === sel.id);
  if (b) return [b[2], b[3]];
  return sel.t === 'f' && !up(o) ? null : pt(o.X, o.Z);
}

/// Scale bar at the bottom left of the free area
export function scale(g) {
  const m = 130 * mpp() / NM, steps = [1, 2, 5, 10, 20, 50, 100, 200];
  const nm = steps.findLast(s => s <= m) || 1, w = nm * NM / mpp();
  const [, , b, l] = padBox();                                           // the bottom left of the free area: out of the ticker band, above the corner credit, clear of the open docks
  const x = l + 14, y = ch() - Math.max(b, 22) - 22;
  g.strokeStyle = PAL.dim; g.lineWidth = 1.5; g.beginPath(); g.moveTo(x, y - 5); g.lineTo(x, y); g.lineTo(x + w, y); g.lineTo(x + w, y - 5); g.stroke();
  label(`${nm} NM`, x + w / 2 - 14, y - 7, 'scale');
}

/// Debrief map: kills, losses and impacts from the last mission. While the Debrief timeline scrubs
/// (replay.on with the tab on screen), only the events up to the scrub time are drawn and the
/// selected one wears an accent ring - the map replays the mission. Closing the tab lifts the filter.
export function sortieEvents(g) {
  if (!W.MapEvents || !W.MapEvents.length) return;
  const k = kk();
  if (k < 1.2) return;   // too zoomed out: skip
  const live = replay.on && st.dtab === 'deb' && st.wins.deb?.open;
  for (let i = 0; i < W.MapEvents.length; i++) {
    const e = W.MapEvents[i];
    if (live && T(e.T) > replay.t) continue;
    const [x, y] = pt(e.X, e.Z);
    if (!vis(x, y)) continue;
    HB.push(['e', i, x, y]);
    const col = e.Side === W.Player ? PAL.ok : e.Side === 'None' ? PAL.dim : PAL.red;
    g.fillStyle = col; g.strokeStyle = PAL.sym; g.lineWidth = 1.2;
    switch (e.Kind) {
      case 'kill':   // crosshair
        g.beginPath(); g.arc(x, y, 5, 0, 7); g.fill(); g.stroke();
        g.beginPath(); g.moveTo(x - 7, y); g.lineTo(x + 7, y); g.moveTo(x, y - 7); g.lineTo(x, y + 7); g.stroke();
        break;
      case 'loss':   // X mark
        g.strokeStyle = PAL.red; g.lineWidth = 2.5;
        g.beginPath(); g.moveTo(x - 6, y - 6); g.lineTo(x + 6, y + 6); g.moveTo(x + 6, y - 6); g.lineTo(x - 6, y + 6); g.stroke();
        break;
      case 'impact':   // explosion burst
        g.beginPath();
        for (let i = 0; i < 8; i++) {
          const a = (i / 8) * Math.PI * 2, r = i % 2 ? 3 : 6;
          const px = x + Math.cos(a) * r, py = y + Math.sin(a) * r;
          i === 0 ? g.moveTo(px, py) : g.lineTo(px, py);
        }
        g.closePath(); g.fill(); g.stroke();
        break;
    }
    if (live && i === replay.sel) { g.strokeStyle = PAL.accent; g.lineWidth = 1.6; g.beginPath(); g.arc(x, y, 10, 0, 7); g.stroke(); }
    if (k > 2.0) label(e.Text.split(' ')[0], x + 10, y + 4, 'dim');   // short label: first word
  }
}

// ---------- The two files the layers need, fetched once at startup ----------
/// Water mask: white = water, one pixel per height-grid cell. Never drawn - it only tells the client which
/// side of a coastline a point is on, so its DCS grid frame is all it needs.
export async function loadSea() {
  const mask = await loadImg('/bg/sea.png');
  if (!mask) return;
  const d = mask.getContext('2d').getImageData(0, 0, mask.width, mask.height).data;
  sea = { w: mask.width, h: mask.height, d: new Uint8ClampedArray(d), cell: (S.Terrain.Z1 - S.Terrain.Z0) / mask.width };
}
/// Country name anchors: web/countries.geojson, the centroid of each country's largest ring.
export async function loadNames() {
  try { const r = await fetch('/countries.geojson'); if (r.ok) CNAT = await r.json(); } catch { }
}
