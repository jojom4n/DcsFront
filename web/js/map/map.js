import { clipBorders, D2R, R2D, theaterBnd, toLL, toXZ } from './geo.js';
import { CNAT, convoys, countries, flights, front, fronts, loadNames, loadSea, objs, radar, rails, roads, routes, scale, selPos, supply, terr, territory, threats, towns, units } from './layers.js';
import { $, C, COL, FONT, MONO, S, W, ctx, lay, load, mapEl, now, ov, ruler, toast } from './../state.js';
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
/// One frame for every basemap: the height grid's box. All basemap layers are tiles of that box, so the
/// viewport clamp and the zoom floor cannot drift between basemaps and no basemap shows ground another one lacks.
export function frame() {
  bnd = theaterBnd(S.Terrain);
  zFit = fitZoom(bnd);
  return { bounds: bnd, minZoom: Math.max(0, S.Tiles.dem.MinZoom), maxZoom: 19 };
}
/// Padding of fit(): the free map area between the panels, so "whole front" centres the front between them
export function fitPad() {
  const w = cw(), h = ch();
  let top = 52, right = 10;
  for (const d of document.querySelectorAll('#wins > *')) {
    const r = d.getBoundingClientRect();
    if (r.width > 300 && r.height > 200) { top = Math.max(top, r.top); right = Math.max(right, w - r.left); }
  }
  return [top, right, 10, 150];
}
export function fit() { map.fitBounds(bnd, { padding: fitPad() }); }
/// Entry view: centred on where the action is — the ground units — with a local span, not the theatre's
/// middle. fitBounds (not a centre jump): at the whole-front zoom the viewport is wider than maxBounds,
/// and MapLibre then locks the centre to the bounds' middle, so the entry zoom must sit inside the box.
export function actionFit() {
  const us = W?.Units;
  if (!us?.length) { fit(); return; }
  let w0 = 1e9, s0 = 1e9, w1 = -1e9, s1 = -1e9;
  for (const u of us) { const [la, lo] = toLL(u.X, u.Z, S.Map); w0 = Math.min(w0, lo); s0 = Math.min(s0, la); w1 = Math.max(w1, lo); s1 = Math.max(s1, la); }
  const lat = (s0 + s1) / 2, lon = (w0 + w1) / 2;
  const hw = Math.max((w1 - w0) * 0.6, 1.2), hh = Math.max((s1 - s0) * 0.6, 0.8);   // margin, with a floor so a handful of units is not a city view
  map.fitBounds([[lon - hw, lat - hh], [lon + hw, lat + hh]], { padding: fitPad() });
}
export function center(o) {   // at the target centre + minimal zoom (as before)
  if (!o || !map) return;
  const [la, lo] = toLL(o.X, o.Z, S.Map);
  map.jumpTo({ center: [lo, la], zoom: kk() < 1.6 ? zFit + Math.log2(1.6) : map.getZoom() });
}

/// Collect the labels and place them at the end by priority; whatever overlaps is dropped (priority >= 9 always).
export let LQ = [];
export const LP = { scale: 10, wp: 9, fr: 8, ab: 6, cnat: 5, key: 5, '': 4, thr: 3, dim: 1 };   // country names beat unit/threat tags: on a map the country name always reads
let LSt = null;                                                   // label styles, built on the first draw: the fonts and colours live in state.js, and the import graph is cyclic so state.js may not be evaluated yet when this module runs
function LS() { return LSt ??= { '': ['500 10.5px', '#b9c0c7', FONT, .07], key: ['600 11px', C.text, FONT, .07], ab: ['600 10.5px', C.text, FONT, .07], dim: ['500 10.5px', C.faint, FONT, .07],
  cnat: ['700 13px', '#dfe3e7', FONT, .14], fr: ['700 11px', C.front, FONT, .12], thr: ['500 10px', COL.Red, MONO, 0], wp: ['600 10px', C.text, MONO, 0], scale: ['10px', C.dim, MONO, 0] }; }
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
    g.lineWidth = 3; g.strokeStyle = C.sym; g.strokeText(l.t, l.x, l.y); g.fillStyle = col; g.fillText(l.t, l.x, l.y);
  }
  g.letterSpacing = '0px';
  LQ = [];
}
/// Basemaps: DCS = the DCS picture over the hillshade · Relief = hillshade + water tint · Satellite = Esri
/// tiles online, the DCS picture offline. #attr (the Esri ©) shows only while Esri tiles paint the map.

export const TILES = 'https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}';
export const ATTR = '© Esri, Maxar, Earthstar Geographics';
export const BMN = { game: 'DCS', sat: 'Satellite', relief: 'Relief' };
export const esriTile = (lat, lon, z) => TILES.replace('{z}', z).replace('{y}', Math.floor((1 - Math.asinh(Math.sin(lat * D2R)) / Math.PI) / 2 * 2 ** z)).replace('{x}', Math.floor((lon + 180) / 360 * 2 ** z));
export function basemap() {
  if (!map) return;
  const online = lay.bm === 'sat' && netOn;
  const vis2 = (id, v) => { if (map.getLayer(id)) map.setLayoutProperty(id, 'visibility', v); };   // layer may be absent (map without nodesMap): do not throw
  vis2('img', lay.bm === 'game' || lay.bm === 'sat' && !netOn ? 'visible' : 'none');
  vis2('esri', online ? 'visible' : 'none');
  vis2('sea', lay.bm === 'relief' ? 'visible' : 'none');
  const a = $('#attr'); a.hidden = !online; a.textContent = online ? `${ATTR} · MapLibre` : '';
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
  routes(g);
  if (lay.air) flights(g);
  const p = selPos();
  if (p) { g.strokeStyle = C.accent; g.lineWidth = 1.5; g.setLineDash([4, 3]); g.beginPath(); g.arc(p[0], p[1], 15, 0, 7); g.stroke(); g.setLineDash([]); }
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
  g.strokeStyle = C.accent; g.lineWidth = 1.5; g.setLineDash([6, 4]);
  g.beginPath(); g.moveTo(ax, ay); g.lineTo(bx, by); g.stroke();
  g.setLineDash([]);
  if (Math.abs(bx - ax) + Math.abs(by - ay) > 4) {                    // no info text while the line has zero length
    const t = `${String(Math.round(brg) % 360).padStart(3, '0')}° · ${nm.toFixed(1)} NM`;
    g.font = `700 11px ${MONO}`; g.textAlign = 'center'; g.lineWidth = 3; g.strokeStyle = C.sym; g.fillStyle = C.text;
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
      { id: 'borders', type: 'line', source: 'borders', paint: { 'line-color': C.text, 'line-width': ['interpolate', ['linear'], ['zoom'], 5, 1.6, 9, 2.6], 'line-opacity': 0.92 }, layout: { visibility: lay.borders ? 'visible' : 'none' } },
    ] : []),
  ];
  const pol = frame();                                                    // bnd and zFit are set here; the constructor gets the same frame fit() and basemap() use
  map = new mgl.Map({
    container: mapEl,
    style: { version: 8, sources: srcs, layers },
    bounds: pol.bounds,                                                   // framed like fit(), refined by fit() once the panels are open
    minZoom: pol.minZoom, maxZoom: pol.maxZoom,                           // minZoom = coverage floor: no zoom-out can show void beside the tiles
    maxBounds: pol.bounds,                                                // no slack: the viewport clamp can never expose void beside the tiles
    attributionControl: false,                                            // we draw our own attribution (#attr)
  });
  map.on('error', onMapError);                                            // before load: count init errors too
  await new Promise((ok, fail) => { const t = setTimeout(() => fail(new Error('basemap did not initialize – F12 → Console')), 10000); map.once('load', () => { clearTimeout(t); ok(); }); });
  basemap();
  fit();
  bindMap();
  addEventListener('online', () => { clearTimeout(probe.h); probe.h = setTimeout(probe, 1500); });
  probe();
  loadNames();                                                 // country name anchors, fetched alongside the first tiles
}
