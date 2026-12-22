import { HB, inv, focus, map, pt, redraw } from './../map/map.js';
import { hovPts } from './../map/layers.js';
import { S, T, W, api, assess, editable, form, iso, item, mapEl, rt, ruler, run, sel, setAssess, setSel, toast } from './../state.js';
import { render } from './shell.js';
// ---------- Pointer state on the map (written here, read by put() and the windows) ----------
export let down = false, drag = null, pending = null, panning = false, clickGuard = false;
export let mapHover = null;                                       // object under the pointer; threat rings use it for hover emphasis

// ---------- Clicks on the map ----------

export function edFlight() {
  const f = sel?.t === 'f' ? W.fl.get(sel.id) : W.pf;
  return editable(f) ? f : null;
}
export function hitWp(X, Y) {
  const f = edFlight();
  if (!f) return -1;
  const r = rt(f);
  for (let i = r.length - 2; i > 0; i--) { const [wx, wy] = pt(r[i].X, r[i].Z); if ((wx - X) ** 2 + (wy - Y) ** 2 < 100) return i; }
  return -1;
}
export function hit(X, Y) {
  let best = null, bd = 14 * 14;
  const test = (t, id, x, y) => { const d = (x - X) ** 2 + (y - Y) ** 2; if (d < bd) { bd = d; best = { t, id }; } };
  for (const t of 'fuoc') for (const b of HB) if (b[0] === t) test(...b);
  if (!best) for (const n of S.Nodes) test('n', n.Id, ...pt(n.X, n.Z));
  return best;
}
export function segDist(x, y, ax, ay, bx, by) {
  const dx = bx - ax, dy = by - ay, l = dx * dx + dy * dy, t = l ? Math.max(0, Math.min(1, ((x - ax) * dx + (y - ay) * dy) / l)) : 0;
  return Math.hypot(x - ax - t * dx, y - ay - t * dy);
}

export async function sendRoute(f, r) {
  pending = { id: f.Id, r };
  redraw();
  await run(async () => {
    const wps = r.slice(1, -1).map(p => ({ Name: p.Name, Kind: p.Kind, X: p.X, Z: p.Z, Alt: p.Alt, Spd: p.Spd }));
    setAssess({ id: f.Id, key: '', lines: await api('flight', { Flight: f.Id, Wps: wps }), busy: false });
  });
  pending = null;
  redraw();
}

export function insertWp(f, X, Y) {
  const r = structuredClone(rt(f));
  let bi = -1, bd = 15;
  for (let i = 1; i < r.length; i++) {
    if (r[i].Kind === 'orbit2') continue;                                   // do not fly into the station
    const d = segDist(X, Y, ...pt(r[i - 1].X, r[i - 1].Z), ...pt(r[i].X, r[i].Z));
    if (d < bd) { bd = d; bi = i; }
  }
  if (bi < 0) return toast('Alt+click directly on a route leg to insert a waypoint there.');
  const a = r[bi - 1], b = r[bi];
  const [x, z] = inv(X, Y);
  r.splice(bi, 0, { Name: '', Kind: 'nav', X: x, Z: z, Alt: a.Kind === 'start' ? b.Alt : a.Alt, Spd: a.Spd || b.Spd, T: a.T });
  sendRoute(f, r);
}

/// Input: MapLibre events + window listeners. Bind only in init() - at script start `map` does not exist yet.
/// Wheel zoom and pan are native (GPU); #ov is pointer-events:none, all events run on the container.
export function bindMap() {
  const cc = () => map.getCanvasContainer();   // the cursor sits on MapLibre's inner container
  map.on('mousedown', e => {
    if (ruler.on) {                                                            // measure mode takes its points on mousedown: a jittery real click never becomes a micro-drag and loses its point
      if (ruler.b) return;                                                     // a fixed measurement ignores left click; middle-click owns closing it
      if (e.originalEvent.button === 0) {
        if (!ruler.a || ruler.b) { ruler.a = inv(e.point.x, e.point.y); ruler.b = null; ruler.h = ruler.a; }   // first click = start, third starts a new line
        else ruler.b = inv(e.point.x, e.point.y);                             // second click = end, the line fixes
        redraw();
      }
      return;
    }
    if (e.originalEvent.button !== 0 || !W) return;   // waypoints: left clicks only
    const f = edFlight(), cp = e.point;
    if (f && e.originalEvent.altKey) { e.originalEvent.preventDefault(); clickGuard = true; insertWp(f, cp.x, cp.y); return; }   // Alt+click = insert waypoint
    const i = hitWp(cp.x, cp.y);
    if (f && i > 0 && rt(f)[i].Kind !== 'target') {   // grab own waypoint (targets are fixed)
      map.dragPan.disable();
      drag = { f, i, r: structuredClone(rt(f)), x: e.originalEvent.clientX, y: e.originalEvent.clientY, moved: false };
    }
  });
  addEventListener('mousemove', e => {   // drag waypoint (own drag; MapLibre pan is disabled)
    if (!drag?.f) return;
    const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
    if (!drag.moved && dx * dx + dy * dy < 16) return;
    drag.moved = true;
    cc().style.cursor = 'grabbing';
    const b = mapEl.getBoundingClientRect();
    const [x, z] = inv(e.clientX - b.left, e.clientY - b.top);
    drag.r[drag.i].X = x; drag.r[drag.i].Z = z;
    pending = { id: drag.f.Id, r: drag.r };
    redraw();
  });
  addEventListener('mouseup', e => {
    const d = drag;
    drag = null; cc().style.cursor = '';
    if (!d?.f) return;
    map.dragPan.enable();
    if (d.moved) { clickGuard = true; sendRoute(d.f, d.r); }   // WP gezogen = Route speichern
  });
  map.on('click', e => {   // selection (a click on your own waypoint without dragging lands here like a normal click)
    if (clickGuard) { clickGuard = false; return; }
    if (ruler.on) return;   // the ruler takes its points on mousedown; no selection while it is on
    if (!W) return;
    const h = hit(e.point.x, e.point.y);
    if (JSON.stringify(h) !== JSON.stringify(sel)) { form.task = ''; form.sqn = ''; }
    setSel(h);
    if (h?.t === 'f') focus(hovPts('f' + h.id), true);
    render();
  });
  map.on('contextmenu', e => {   // right click on your own waypoint = delete (context menu blocked)
    e.preventDefault();
    if (ruler.on) { ruler.a = ruler.b = ruler.h = null; redraw(); return; }   // right-click clears the measurement
    const f = edFlight(), i = hitWp(e.point.x, e.point.y);
    if (!f || i <= 0) return;
    const r = structuredClone(rt(f));
    if (['target', 'orbit', 'orbit2'].includes(r[i].Kind)) return toast('Target and station points cannot be deleted.');
    r.splice(i, 1);
    sendRoute(f, r);
  });
  map.on('mousemove', e => {   // Hover: pointer, name, and the object used by the threat lens
    if (drag || panning || !W) return;
    if (ruler.on) { mapHover = null; ruler.h = inv(e.point.x, e.point.y); redraw(); return; }
    const h = hit(e.point.x, e.point.y), o = item(h);
    const key = h ? h.t + h.id : '', old = mapHover ? mapHover.t + mapHover.id : '';
    if (key !== old) { mapHover = h; redraw(); }
    cc().style.cursor = o ? 'pointer' : '';
    mapEl.title = !o ? '' : h.t === 'f' ? (o.Src ? 'Contact' : `${o.Callsign} · ${o.Task}`) : h.t === 'c' ? (o.Navy ? o.What : o.Ship ? 'Freighter' : o.Rail ? 'Freight train' : 'Convoy') : o.Name;
  });
  map.on('dragstart', () => { panning = true; mapHover = null; redraw(); });
  map.on('dragend', () => panning = false);   // MapLibre takes ONE event name per on(): a space-separated pair never fires and panning stays stuck true, killing ruler hover and tooltips
  map.on('dragcancel', () => panning = false);
  map.on('move', redraw);   // pan/zoom (also animation): the overlay follows frame by frame (map.project is live)
  addEventListener('mousedown', () => down = true, true);
  addEventListener('mouseup', () => down = false, true);       // the click follows in the same task: no rebuild in between
  addEventListener('resize', () => { if (W) render(); });   // MapLibre resizes the canvas itself; the frame is the theatre's box, so a resize never changes it
}


export function editWp(i, fn) { const f = W.pf, r = structuredClone(rt(f)); fn(r[i]); sendRoute(f, r); }
export function totIso(v) {
  const old = T(W.pf.Tot), [h, m] = v.split(':').map(Number), d = new Date(old);
  d.setUTCHours(h, m, 0, 0);
  let t = d.getTime();
  if (t - old > 12 * 3600e3) t -= 864e5; else if (old - t > 12 * 3600e3) t += 864e5;     // across midnight
  return iso(t);
}
