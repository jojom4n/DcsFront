import { clipBorders, D2R, R2D, theaterBnd, toLL, toXZ } from './geo.js';
import { CNAT, convoys, countries, flights, front, fronts, loadNames, loadSea, objs, radar, rails, roads, routes, scale, selPos, sortieEvents, supply, terr, territory, threats, towns, units } from './layers.js';
import { $, FONT, MONO, PAL, S, W, ctx, lay, load, mapEl, now, ov, ruler, toast } from './../state.js';
import { bindMap } from '../ui/route-edit.js';
// ---------- Map state (written here, read by the layers) ----------
export let map = null, zFit = 0, bnd = null;                    // the MapLibre map, the whole-map zoom and its frame
export let netOn = true, tileErrs = [];                          // network for the satellite tiles, recent tile errors
export let HB = [];                                              // symbols drawn last [kind, id, x, y], for clicks

// ---------- Map ----------

export const cw = () => ov.clientWidth, ch = () => ov.clientHeight;   // D2R comes from geo.js
export const pt = (x, z) => { const [la, lo] = toLL(x, z, S.Map); const p = map.project([lo, la]); return [p.x, p.y]; };   // DCS metres -> container pixels (MapLibre wants [lng, lat])
export const inv = (X, Y) => { const l = map.unproject([X, Y]); return toXZ(l.lat, l.lng, S.Map); };   // container pixels -> [x, z]
export const mpp = () => 78271.51696 * Math.cos(map.getCenter().lat * D2R) / 2 ** map.getZoom();   // metres per pixel; MapLibre's world is 512·2^z px, not the 256 px tile convention
export const vis = (x, y, m = 40) => x > -m && y > -m && x < cw() + m && y < ch() + m;
export const kk = () => 2 ** (map.getZoom() - zFit);                                // zoom relative to the whole map
export let raf = 0;
export const redraw = () => { if (!raf) raf = requestAnimationFrame(() => { raf = 0; draw(); }); };

/// DCS box -> MapLibre frame [[west, south], [east, north]]: the hull of the box's four corners. A TM
/// rectangle is a curved patch on Mercator, so the hull holds a little ground the patch never painted;
/// it is only the viewport clamp — every basemap layer is a tile of the patch itself.

/// Lowest zoom at which b fits the window; also anchors kk() (zoom relative to the whole map).
export function fitZoom(b) {
  const [[w0, s0], [w1, s1]] = b, lat = (s0 + s1) / 2, cos = Math.cos(lat * D2R);
  const w = Math.max(200, innerWidth - 160), h = Math.max(200, innerHeight - 110);
  return Math.ceil(Math.log2(2 * cos * Math.max(h * 180 / (256 * (s1 - s0)), w * 180 / (256 * (w1 - w0) * cos))));
}
/// Web Mercator y of a latitude, as a fraction of the world (y = 0 at the north edge).
const myr = la => 0.5 - Math.log(Math.tan(Math.PI / 4 + la * D2R / 2)) / (2 * Math.PI);
/// The zoom floor, two bounds on the same decision. frontZoom: the campaign's width exactly fills what the
/// panels leave free - under it the war shrinks to a band and the panels eat its edges again, and a front is
/// wider than it is deep, so the width is the dimension the panels steal. latZoom: the zoom at which the
/// window is no taller than the map itself - below it MapLibre pins the camera's latitude to the middle of
/// the map, and on the Caucasus that middle is open Black Sea: the campaign would sit at the bottom edge,
/// under the panels, no matter what was asked for.
function frontZoom(fr, w) { return Math.log2(w / (512 * (fr[1][0] - fr[0][0]) / 360)); }
function latZoom(b, h) { return Math.log2(h / (512 * (myr(b[0][1]) - myr(b[1][1])))); }
/// The map's two frames. bnd = the height grid's box: every basemap layer is tiles of that box, and the pan
/// clamp is that box grown by half a viewport, so the camera is never squeezed by a box smaller than the
/// window (MapLibre answers that by zooming in on its own and sliding the front under a panel) and any point of
/// the map can be brought to the middle of the screen - a hovered route near the map's edge is centred there
/// instead of being held against the edge by the clamp. The camera itself obeys the campaign: fit() and
/// focus() centre frontBnd in what the panels leave free, and the zoom floor keeps the front's width across
/// that free area - the war can be pushed aside to look at a corner of it, but it cannot shrink to a band
/// between the panels or sit under one.
export function frame() {
  bnd = theaterBnd(S.Terrain);
  zFit = fitZoom(bnd);
  const fr = frontBnd(), f = free();
  const g = slack(bnd, cw() / 2, ch() / 2, 512 * 2 ** zFit);
  return { bounds: fr, minZoom: Math.max(0, frontZoom(fr, f.w), latZoom(bnd, ch())), maxZoom: 19, boundsSlack: g };
}
/// [top, right, bottom, left] of the map area the panels leave free, in canvas pixels: the top bar and the
/// rail are always there, the window docks, the layer box and the target box only while they are open.
export function padBox() {
  const m = mapEl.getBoundingClientRect(), mid = (m.left + m.right) / 2;
  let t = 0, r = 0, b = 0, l = 0;
  for (const d of document.querySelectorAll('#dock-L, #dock-R, #layers, #info')) {
    const q = d.getBoundingClientRect();
    if (q.width < 40 || q.height < 40) continue;                              // an empty dock is display:none
    if ((q.left + q.right) / 2 < mid) l = Math.max(l, q.right - m.left); else r = Math.max(r, m.right - q.left);
    t = Math.max(t, q.top - m.top); b = Math.max(b, m.bottom - q.bottom);
  }
  const dB = document.getElementById('dock-B');                               // the drawer spans the bottom edge: it hands over its own height
  if (dB && !dB.hidden) { const q = dB.getBoundingClientRect(); b = Math.max(b, m.bottom - q.top); }
  // The altitude profile is a bottom strip too: keep the camera and the scale bar above it.
  const profile = document.getElementById('route-profile');
  if (profile && !profile.hidden) {
    const q = profile.getBoundingClientRect();
    if (q.width >= 40 && q.height >= 40) b = Math.max(b, m.bottom - q.top);
  }
  // Past a share of the window the panels stop handing their ground to the camera and simply overlap the map:
  // with the Frag order, the layer box and a target card open on a 1365x768 screen they took 1259 of 1365 px,
  // and a camera with no room left neither frames the front nor answers fitBounds at all (MapLibre moves
  // nothing when the padding eats the canvas) - a hovered package stopped showing up on the map.
  const limW = Math.max(0, m.width * 0.66 - 72), limH = Math.max(0, m.height * 0.66 - 60);
  if (l + r > limW) { const k = limW / (l + r); l *= k; r *= k; }
  // Keep the drawer and route profile clear; when space is tight the top yields to the command bar instead.
  if (t + b > limH) t = Math.max(80, limH - b);
  return [Math.max(80, t), Math.max(8, r), Math.max(8, b), Math.max(64, l)];   // the command bar, the ticker and the rail are always there
}
export function free() { const [t, r, b, l] = padBox(); return { w: Math.max(200, cw() - l - r), h: Math.max(200, ch() - t - b) }; }
/// fr grown by dx/dy world pixels: the biggest viewport that still holds the free area. The latitude grows
/// by the stretch of the frame's own north edge, the worst case, so the margin never opens a gap there.
function slack(fr, dx, dy, px) {
  const dLon = dx / px * 360, dLat = dy / px * 2 * Math.PI * Math.cos(fr[1][1] * D2R) / D2R;
  return [[fr[0][0] - dLon, Math.max(-85, fr[0][1] - dLat)], [fr[1][0] + dLon, Math.min(85, fr[1][1] + dLat)]];
}
/// The frame the war is fought in: the front line grown by a share of its own size, so the air war behind the
/// line (bases, depots, staging) and the ground ahead of it are in view too. The terrain box of a DCS map is
/// not the campaign – on the Caucasus most of it is open Black Sea – so framing the whole box pushed the front
/// under the right-hand panel and left the view centred on water. The terrain box stays behind as the pan and
/// zoom clamp (bnd): the sea is still there to look at, it is just not what the map opens on.
///
/// The line, not the union of every unit, objective and convoy: one freighter west of Crimea or a single unit
/// at the edge of the map drags such a union to the whole terrain box, and with it the centre of the picture -
/// the front ends up against the right-hand panel again, which is the thing this frame exists to prevent.
/// What falls outside is still reachable: the pan clamp is the terrain box and a hovered route frames itself.
export function frontBnd() {
  let w0 = 1e9, s0 = 1e9, w1 = -1e9, s1 = -1e9, n = 0;
  const add = (x, z) => { const [la, lo] = toLL(x, z, S.Map); if (!isFinite(lo) || !isFinite(la)) return; w0 = Math.min(w0, lo); s0 = Math.min(s0, la); w1 = Math.max(w1, lo); s1 = Math.max(s1, la); n++; };
  for (const p of W?.Line ?? []) add(p.X, p.Z);
  if (!n) { for (const o of W?.Objs ?? []) add(o.X, o.Z); for (const u of W?.Units ?? []) add(u.X, u.Z); }
  if (!n) return bnd;                                                 // a war with no line and no target yet: the map itself
  const gw = Math.max((w1 - w0) * 0.45, 1.2), gh = Math.max((s1 - s0) * 0.45, 0.9);
  w0 -= gw; s0 -= gh; w1 += gw; s1 += gh;
  const [[wb, sb], [eb, nb]] = bnd;
  w0 = Math.max(wb, w0); s0 = Math.max(sb, s0); w1 = Math.min(eb, w1); s1 = Math.min(nb, s1);   // never ask for ground the map does not have
  return [[w0, s0], [w1, s1]];
}
/// Hand the panels their share of the window over to MapLibre: the camera centre becomes the centre of the
/// free area, and the frame clamp is loosened by exactly the surplus, so the picture stays over that area at
/// every zoom and the player can still pan it clear of a panel. Called whenever the panels change or the zoom
/// settles (the clamp is measured in world pixels of the current zoom).
let padKey = '', routeFocus = false, routeCamera = false;
let camBefore = null;                                                    // the view before the last select/click framing; Esc eases back to it
const camNow = () => map ? { center: map.getCenter(), zoom: map.getZoom(), bearing: map.getBearing(), pitch: map.getPitch() } : null;

function releaseRouteFocus() {
  if (!routeFocus) return;
  routeFocus = false; padKey = '';
  setPad();
}

export function setPad() {
  if (!map || !bnd) return;
  const [t, r, b, l] = padBox(), f = free();
  const key = `${t}|${r}|${b}|${l}|${f.w}|${f.h}|${Math.round(map.getZoom() * 100)}`;   // the same layout and zoom: nothing to hand over
  if (key === padKey) return;
  const fr = frontBnd();
  map.setPadding({ top: t, right: r, bottom: b, left: l });
  if (routeCamera && routeFocus) return;           // a long-route camera must not be clamped by its own zoomend
  padKey = key;
  map.setMaxBounds(routeFocus ? null : slack(bnd, cw() / 2, ch() / 2, 512 * 2 ** map.getZoom()));
  map.setMinZoom(routeFocus ? map.getMinZoom() : Math.max(0, frontZoom(fr, f.w), latZoom(bnd, ch())));   // never so far out that the panels cut into the front, or the map's own height pins the front to the bottom edge
}
/// Whole front, and the view you land in: fitBounds (not a centre jump) after the panels have handed their
/// share over, so the front sits in the middle of what they leave free instead of under the right-hand column.
export function fit() { camBefore = null; routeFocus = false; padKey = ''; setPad(); map.fitBounds(frontBnd()); }
export const actionFit = fit;                                       // entering the map shows the campaign, not the sea
export function center(o) {   // at the target centre + minimal zoom (as before)
  if (!o || !map) return;
  camBefore ??= camNow();
  routeFocus = false; padKey = ''; setPad();
  const [la, lo] = toLL(o.X, o.Z, S.Map);
  map.jumpTo({ center: [lo, la], zoom: kk() < 1.6 ? zFit + Math.log2(1.6) : map.getZoom() });
}
/// The view the frag order asks for while a line is under the pointer. Package previews use the task part
/// of those routes; a single flight (`whole`) includes takeoff, landing and every waypoint, and its bounds
/// are never capped: the camera must be able to zoom out until the complete route is visible. Centred in what
/// the panels leave free, not in the window.
export function focus(pts, whole = false) {
  if (!map || !W || !pts?.length) return;
  camBefore ??= camNow();
  let w0 = 1e9, s0 = 1e9, w1 = -1e9, s1 = -1e9, n = 0;
  for (const p of pts) {
    const [la, lo] = toLL(p.X, p.Z, S.Map);
    if (!isFinite(lo) || !isFinite(la)) continue;
    w0 = Math.min(w0, lo); s0 = Math.min(s0, la); w1 = Math.max(w1, lo); s1 = Math.max(s1, la); n++;
  }
  if (!n) return;
  // A single point needs a neighbourhood; a multi-point route keeps its true bounds so the fit does not zoom out unnecessarily.
  const minSpan = whole && n > 1 ? .001 : .05, margin = whole && n > 1 ? .05 : .3;
  if (w1 - w0 < minSpan) { w0 -= margin; w1 += margin; }
  if (s1 - s0 < minSpan) { s0 -= margin; s1 += margin; }
  if (!whole) {
    const [[wb, sb], [eb, nb]] = frontBnd();
    const capW = (eb - wb) * 0.8, capS = (nb - sb) * 0.8;
    if (w1 - w0 > capW || s1 - s0 > capS) { const cx = (w0 + w1) / 2, cy = (s0 + s1) / 2; w0 = cx - capW / 2; w1 = cx + capW / 2; s0 = cy - capS / 2; s1 = cy + capS / 2; }
  }
  routeFocus = false; padKey = '';
  setPad();
  // fitBounds' padding is added to what setPad already handed to the panels, and MapLibre answers a padding
  // that eats the whole canvas by not moving at all - a hovered package would then do nothing. Keep the
  // breathing room only as large as the free area allows (a wide Frag order over a small window leaves little).
  const q = map.getPadding();
  const p = Math.max(0, Math.min(70, (cw() - q.left - q.right) / 4, (ch() - q.top - q.bottom) / 4)), bounds = [[w0, s0], [w1, s1]], options = { padding: { top: p, right: p, bottom: p, left: p }, maxZoom: zFit + 1 };
  // A whole-route preview jumps to its computed camera: an animated fit can be interrupted by the next
  // render and leave the route at the zoom floor instead of showing the complete sortie.
  const camera = whole ? map.cameraForBounds(bounds, options) : null;
  if (camera) {
    routeFocus = camera.zoom < map.getMinZoom();   // a long sortie may need ground outside the normal front frame
    routeCamera = true;
    if (routeFocus) { map.setMinZoom(camera.zoom); map.setMaxBounds(null); }
    map.jumpTo(camera);
    routeCamera = false;
  } else map.fitBounds(bounds, options);
}

/// Esc: ease back to the view captured before the last select/click framing, releasing the route-focus clamp. false when there is nothing stored.
export function restoreCam() {
  if (!map || !camBefore) return false;
  const c = camBefore; camBefore = null;
  routeFocus = false; routeCamera = false; padKey = '';
  map.setMaxBounds(null);
  map.easeTo({ center: c.center, zoom: c.zoom, bearing: c.bearing, pitch: c.pitch, duration: 300 });
  return true;
}

/// Collect the labels and place them at the end by priority; whatever overlaps is dropped (priority >= 9 always).
export let LQ = [];
export const LP = { scale: 10, wp: 9, fr: 8, leg: 7, ab: 6, cnat: 5, key: 5, '': 4, thr: 3, dim: 1 };   // country names beat unit/threat tags: on a map the country name always reads
let LSt = null;                                                   // label styles, built on the first draw: the fonts and colours live in state.js, and the import graph is cyclic so state.js may not be evaluated yet when this module runs
function LS() { return LSt ??= { '': ['500 10.5px', PAL.dim, FONT, .07], key: ['600 11px', PAL.text, FONT, .07], ab: ['600 10.5px', PAL.text, FONT, .07], dim: ['500 10.5px', PAL.faint, FONT, .07],
  cnat: ['700 13px', PAL.text, FONT, .14], fr: ['700 11px', PAL.front, FONT, .12], thr: ['500 10.5px', PAL.Red, MONO, 0], wp: ['600 10.5px', PAL.text, MONO, 0], leg: ['500 9px', PAL.dim, MONO, 0], scale: ['10.5px', PAL.dim, MONO, 0] }; }
export const label = (t, x, y, c = '', fs) => LQ.push({ t: String(t).toUpperCase(), x, y, c, p: LP[c], fs });
export function labels(g) {
  const done = [];
  g.lineJoin = 'round';
  for (const l of LQ.sort((a, b) => b.p - a.p)) {
    const [f, col, fam, lsp] = LS()[l.c];
    g.font = `${l.fs ? f.replace(/[\d.]+px/, l.fs + 'px') : f} ${fam}`; g.letterSpacing = (lsp * (l.fs ? l.fs / 13 : 1)) + 'em';
    const tw = g.measureText(l.t).width, ctr = l.c === 'cnat', x0 = ctr ? l.x - tw / 2 : l.x;
    const r = [x0 - 2, l.y - 11, x0 + tw + 2, l.y + 3];
    if (l.p < 9 && done.some(d => r[0] < d[2] && r[2] > d[0] && r[1] < d[3] && r[3] > d[1])) continue;
    done.push(r);
    g.textAlign = ctr ? 'center' : 'left';
    g.lineWidth = 3; g.strokeStyle = PAL.sym; g.strokeText(l.t, l.x, l.y); g.fillStyle = col; g.fillText(l.t, l.x, l.y);
  }
  g.letterSpacing = '0px';
  LQ = [];
}
/// Basemaps: DCS = the DCS picture over the hillshade · Relief = hillshade + water tint · Satellite = Esri
/// tiles online, the DCS picture offline. #attr names what draws the map: the tile source while Esri paints it,
/// MapLibre alone over the DCS picture or the relief - the renderer has to be credited whatever the basemap is.

export const TILES = 'https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}';
export const ATTR = '© Esri, Maxar, Earthstar Geographics';
export const BMN = { game: 'DCS', sat: 'Satellite', relief: 'Relief' };
export const esriTile = (lat, lon, z) => TILES.replace('{z}', z).replace('{y}', Math.floor((1 - Math.asinh(Math.sin(lat * D2R)) / Math.PI) / 2 * 2 ** z)).replace('{x}', Math.floor((lon + 180) / 360 * 2 ** z));
export function applyTheme() {           // a theme switch: label styles and the MapLibre paints that read PAL
  LSt = null;
  if (!map) return;
  const t = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
  const set = (id, prop, v) => { if (map.getLayer(id)) map.setPaintProperty(id, prop, v); };
  set('borders', 'line-color', t('--text'));
  set('borders-case', 'line-color', t('--sym'));
  set('borders-case', 'line-opacity', .55);
}

export function basemap() {
  if (!map) return;
  const online = lay.bm === 'sat' && netOn;
  const vis2 = (id, v) => { if (map.getLayer(id)) map.setLayoutProperty(id, 'visibility', v); };   // layer may be absent (map without nodesMap): do not throw
  vis2('img', lay.bm === 'game' || lay.bm === 'sat' && !netOn ? 'visible' : 'none');
  vis2('esri', online ? 'visible' : 'none');
  vis2('sea', lay.bm === 'relief' ? 'visible' : 'none');
  const a = $('#attr'); a.hidden = false; a.textContent = online ? `MapLibre | ${ATTR}` : 'MapLibre';
}
export async function probe() {   // Is Esri reachable? (startup, retry after 'online')
  const [lat, lon] = toLL((S.Terrain.X0 + S.Terrain.X1) / 2, (S.Terrain.Z0 + S.Terrain.Z1) / 2, S.Map);
  const was = netOn;
  try {
    const c = new AbortController(); setTimeout(() => c.abort(), 5000);
    netOn = (await fetch(esriTile(lat, lon, 8), { signal: c.signal, cache: 'no-store' })).ok;
  } catch { netOn = false; }
  if (netOn !== was) { basemap(); if (lay.bm === 'sat') toast(netOn ? 'Back online – satellite tiles' : 'No network – local basemap', netOn); }
}
export function onMapError(e) {   // several tile errors in a short time = network gone -> local fallback
  if (!/tile|fetch|load|image/i.test(String(e.error?.message || e.error || ''))) return;
  const t = Date.now();
  tileErrs = [t, ...tileErrs.filter(x => t - x < 10000)];
  if (tileErrs.length >= 5 && netOn) { netOn = false; basemap(); toast('No network – local basemap'); }
}

export function draw() {
  const w = cw(), h = ch(), r = devicePixelRatio || 1;
  if (!W || W.Nowar || !w || !h || !map) return;
  if (ov.width !== Math.round(w * r) || ov.height !== Math.round(h * r)) { ov.width = Math.round(w * r); ov.height = Math.round(h * r); }
  const g = ctx;
  g.setTransform(r, 0, 0, r, 0, 0); g.clearRect(0, 0, w, h); g.textBaseline = 'alphabetic';
  HB = [];
  if (lay.roads) roads(g);
  if (lay.rail) rails(g);
  if (lay.towns) towns(g);
  if (lay.terr) { territory(); front(g); fronts(g); }   // territory() is guarded by terrKey: it only recomputes when ownership changes
  if (lay.country && CNAT) countries();
  if (lay.radar) radar(g);
  if (lay.threats) threats(g);
  if (lay.supply) supply(g);
  if (lay.objs) objs(g);
  if (lay.conv) convoys(g);
  if (lay.units) units(g);
  sortieEvents(g);
  routes(g);
  if (lay.air) flights(g);
  const p = selPos();
  if (p) { g.strokeStyle = PAL.accent; g.lineWidth = 1.5; g.setLineDash([4, 3]); g.beginPath(); g.arc(p[0], p[1], 15, 0, 7); g.stroke(); g.setLineDash([]); }
  rulerDraw(g);
  scale(g);
  labels(g);
}

/// Ruler overlay: dashed line from the first click to the live cursor (or the second click); label = true bearing in degrees and length in nautical miles.
export function rulerDraw(g) {
  if (!ruler.on || !ruler.a) return;
  const b = ruler.b || ruler.h;
  if (!b) return;
  const [ax, ay] = pt(ruler.a[0], ruler.a[1]), [bx, by] = pt(b[0], b[1]);
  const [la1, lo1] = toLL(ruler.a[0], ruler.a[1], S.Map), [la2, lo2] = toLL(b[0], b[1], S.Map);
  const p1 = la1 * D2R, p2 = la2 * D2R, dl = (lo2 - lo1) * D2R;
  const brg = (Math.atan2(Math.sin(dl) * Math.cos(p2), Math.cos(p1) * Math.sin(p2) - Math.sin(p1) * Math.cos(p2) * Math.cos(dl)) * R2D + 360) % 360;
  const hav = Math.sin((la2 - la1) * D2R / 2) ** 2 + Math.cos(p1) * Math.cos(p2) * Math.sin(dl / 2) ** 2;
  const nm = 6880.13 * Math.asin(Math.sqrt(hav));   // 2 x earth radius in nautical miles (3440.065)
  g.strokeStyle = PAL.accent; g.lineWidth = 1.5; g.setLineDash([6, 4]);
  g.beginPath(); g.moveTo(ax, ay); g.lineTo(bx, by); g.stroke();
  g.setLineDash([]);
  if (Math.abs(bx - ax) + Math.abs(by - ay) > 4) {                    // no info text while the line has zero length
    const t = `${String(Math.round(brg) % 360).padStart(3, '0')}° · ${nm.toFixed(1)} NM`;
    g.font = `700 11px ${MONO}`; g.textAlign = 'center'; g.lineWidth = 3; g.strokeStyle = PAL.sym; g.fillStyle = PAL.text;
    const mx = (ax + bx) / 2, my = (ay + by) / 2 - 8;
    g.strokeText(t, mx, my); g.fillText(t, mx, my); g.textAlign = 'left';
  }
}

/// Water or land from the server's mask (white = water): true = water, false = land, null = outside the grid

// ---------- Start ----------

/// Load a picture onto a canvas; null if it is missing or broken
export async function loadImg(src) {
  const img = new Image();
  await new Promise(ok => { img.onload = img.onerror = ok; img.src = src; });
  if (!img.naturalWidth) return null;
  const c = document.createElement('canvas'); c.width = img.naturalWidth; c.height = img.naturalHeight;
  c.getContext('2d').drawImage(img, 0, 0);
  return c;
}

/// The height grid a MapLibre map needs: without a campaign /api/static returns an empty frame, and degenerate
/// bounds crash the camera matrix - no war, no map. Checked after every getStatic(), at boot and on the way in.
export const gridReady = () => S.Terrain.X1 > S.Terrain.X0 && S.Tiles.dem.MaxZoom > 0;
/// The MapLibre map: sources, layer stack, the first frame. Called once at startup, after the height grid is known.
export async function initMap() {
  await loadSea();
  const mgl = await import('../../vendor/maplibre/maplibre-gl.mjs');
  const T = S.Tile, dem = S.Tiles.dem, SEA = '#1c3854';   // SEA is Tiles.Water on the server: the background must match the tile's water, or the map edge shows a seam
  // International borders: the global Natural Earth dataset, clipped to this theater. No file → no layer.
  let bordersFC = null;
  try { const r = await fetch('/borders.geojson'); if (r.ok) bordersFC = await r.json(); } catch { }
  const srcs = {
    dem: { type: 'raster-dem', tiles: [`/tiles/dem/{z}/{x}/{y}.png`], tileSize: T, minzoom: dem.MinZoom, maxzoom: dem.MaxZoom },
    sea: { type: 'raster', tiles: [`/tiles/sea/{z}/{x}/{y}.png`], tileSize: T, minzoom: dem.MinZoom, maxzoom: dem.MaxZoom },
    terr: { type: 'geojson', data: { type: 'FeatureCollection', features: [] } },
    ...(bordersFC ? { borders: { type: 'geojson', data: clipBorders(bordersFC, 0.3) } } : {}),
    esri: { type: 'raster', tiles: [TILES], tileSize: 256, attribution: ATTR },
  };
  if (S.Tiles.img) srcs.img = { type: 'raster', tiles: [`/tiles/img/{z}/{x}/{y}.png`], tileSize: T, minzoom: S.Tiles.img.MinZoom, maxzoom: S.Tiles.img.MaxZoom };
  // Stack, bottom to top: background → hillshade → one imagery source → water tint → territory. Only one
  // imagery source is ever visible; basemap() switches between them.
  const layers = [
    { id: 'bg', type: 'background', paint: { 'background-color': SEA } },
    { id: 'hillshade', type: 'hillshade', source: 'dem', paint: { 'hillshade-exaggeration': 0.5, 'hillshade-illumination-direction': 315, 'hillshade-shadow-color': 'rgba(16,22,30,0.55)', 'hillshade-highlight-color': 'rgba(236,231,220,0.6)', 'hillshade-accent-color': 'rgba(96,134,170,0.35)' } },
    ...(S.Tiles.img ? [{ id: 'img', type: 'raster', source: 'img', layout: { visibility: 'none' } }] : []),
    { id: 'esri', type: 'raster', source: 'esri', layout: { visibility: 'none' } },
    { id: 'sea', type: 'raster', source: 'sea', layout: { visibility: 'none' } },
    { id: 'terr-fill', type: 'fill', source: 'terr', paint: { 'fill-color': ['get', 'c'], 'fill-opacity': 0.24 }, layout: { visibility: lay.terr ? 'visible' : 'none' } },
    ...(bordersFC ? [
      { id: 'borders-case', type: 'line', source: 'borders', paint: { 'line-color': 'rgba(9,11,13,0.55)', 'line-width': ['interpolate', ['linear'], ['zoom'], 5, 2.8, 9, 4.4] }, layout: { visibility: lay.borders ? 'visible' : 'none' } },
      { id: 'borders', type: 'line', source: 'borders', paint: { 'line-color': PAL.text, 'line-width': ['interpolate', ['linear'], ['zoom'], 5, 1.6, 9, 2.6], 'line-opacity': 0.92 }, layout: { visibility: lay.borders ? 'visible' : 'none' } },
    ] : []),
  ];
  const pol = frame();                                                    // bnd and zFit are set here; the constructor gets the same frame fit() and basemap() use
  map = new mgl.Map({
    container: mapEl,
    style: { version: 8, sources: srcs, layers },
    bounds: pol.bounds,                                                   // framed like fit(), refined by fit() once the panels are open
    minZoom: pol.minZoom, maxZoom: pol.maxZoom,                           // minZoom = coverage floor: no zoom-out can show void beside the tiles
    maxBounds: pol.boundsSlack,                                           // grown by the panel surplus: setPad() tightens it to the zoom in use
    attributionControl: false,                                            // we draw our own attribution (#attr)
  });
  map.on('error', onMapError);                                            // before load: count init errors too
  await new Promise((ok, fail) => { const t = setTimeout(() => fail(new Error('basemap did not initialize – F12 → Console')), 10000); map.once('load', () => { clearTimeout(t); ok(); }); });
  basemap();
  fit();                                                       // fit() hands the panels their share first
  map.on('zoomend', setPad);
  map.on('zoomstart', () => { if (!routeCamera) releaseRouteFocus(); });
  map.on('dragstart', () => { if (!routeCamera) releaseRouteFocus(); });
  addEventListener('resize', setPad);                           // the panels and the window change together
  bindMap();
  addEventListener('online', () => { clearTimeout(probe.h); probe.h = setTimeout(probe, 1500); });
  probe();
  loadNames();                                                 // country name anchors, fetched alongside the first tiles
}
