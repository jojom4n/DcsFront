// DcsFront - the command palette: one key, one box, and from it everything the shell can
// do - open a window, set the clock, frame the front - and any named thing in the war:
// a town, an airfield, a SAM site, a formation, a convoy, a flight, a package. Typing a
// name is how a commander finds something he knows the name of but not the place of.
import { center, focus } from './../map/map.js';
import { hovPts } from './../map/layers.js';
import { ACT } from './../main.js';
import { openWin, render } from './shell.js';
import { S, W, WINS, esc, item, put, sel, setSel, st, typ } from './../state.js';

const MAX = 14;
let on = false, q = '', cur = 0, ret = null;

const cmd = (t, k, run) => ({ t, k, run });

/// Commands first, then the named things of the war that match.
function find() {
  const s = q.trim().toLowerCase(), has = x => !s || x.toLowerCase().includes(s);
  const r = [];
  for (const [id, [t, key]] of Object.entries(WINS)) if (has(t)) r.push(cmd(t + ' window', 'key ' + key, () => openWin(id, !st.wins[id]?.open)));
  if (W.Cmd.Set && has('phase')) r.push(cmd('phase: auto (AI decides)', 'situation', () => ACT.phase({ v: '0' })));
  S.Phases.slice(1).forEach((n, i) => { if (has('phase ' + n)) r.push(cmd(`phase: ${n}`, 'situation', () => ACT.phase({ v: String(i + 1) }))); });
  if (has('run') || has('pause')) r.push(cmd(W.Speed && !W.Mission ? 'pause the clock' : 'run the clock', 'space', () => ACT.play()));
  if (has('layers')) r.push(cmd('layers', 'e', () => ACT.layt()));
  if (has('ruler')) r.push(cmd('measure ruler', '', () => ACT.ruler()));
  if (has('fit') || has('front')) r.push(cmd('frame the front', '', () => ACT.zfit()));
  if (has('menu')) r.push(cmd('main menu', '', () => ACT.menu()));
  const add = (t, k, run) => r.length < 40 && has(t) && r.push(cmd(t, k, run));
  for (const o of W.Objs) add(o.Name, kind(o.Kind), () => pick('o', o.Id));
  for (const u of W.Units) add(u.Name, kind(u.Kind), () => pick('u', u.Id));
  for (const c of W.Convoys) add(c.What + (c.To ? ' → ' + c.To : ''), 'transport', () => pick('c', c.Id));
  for (const f of W.Flights) add(`${f.Callsign} ${typ(f.Type)}`, f.Task, () => pick('f', f.Id));
  for (const p of W.Pkgs) add(`#${p.Code} ${p.Name ?? ''}`, 'package', () => pick('p', p.Id));
  for (const n of S.Nodes) add(n.Name, 'place', () => center(n));
  return r.slice(0, MAX);
}

const kind = k => ({ Airbase: 'airfield', Sam: 'SAM site', Ewr: 'EW radar', Depot: 'depot', Factory: 'factory', Port: 'port', Bridge: 'bridge', Cp: 'command post', Tel: 'launcher', Armor: 'armor', Mech: 'mechanized', Motor: 'motorized', Art: 'artillery', Shorad: 'SHORAD' }[k] || k || '');

/// A named thing: select it, and the map moves onto it - the same path a click on the map takes.
function pick(t, id) {
  setSel({ t, id });
  if (t === 'f') focus(hovPts('f' + id), true); else if (t === 'p') focus(hovPts('p' + id));
  else { const o = item(sel); if (o) center(o); }
  render();
}

function draw() {
  const r = find();
  if (cur >= r.length) cur = 0;
  put(el.querySelector('.pal-l'), r.length
    ? r.map((x, i) => `<div class="pal-r${i === cur ? ' on' : ''}" id="pal-o${i}" role="option" aria-selected="${i === cur}" data-i="${i}"><b>${esc(x.t)}</b><span>${esc(x.k)}</span></div>`).join('')
    : '<div class="pal-r dim" id="pal-o0" role="option" aria-selected="true">nothing of this name in the war</div>');
  el._r = r;
  const i = el.querySelector('.pal-t');
  if (i) i.setAttribute('aria-activedescendant', r.length ? 'pal-o' + cur : 'pal-o0');
}

const el = document.createElement('div');
el.id = 'pal';
el.hidden = true;
el.setAttribute('role', 'dialog');
el.setAttribute('aria-label', 'Command palette');
document.body.append(el);

export function palOpen(v) {
  on = v; el.hidden = !v;
  if (!v) { if (ret) { ret.focus?.(); ret = null; } q = ''; cur = 0; return; }
  ret ??= document.activeElement;
  el.innerHTML = `<input class="pal-t" role="combobox" aria-expanded="true" aria-controls="pal-list" aria-autocomplete="list" aria-label="Find a window, place, ship, flight or package" placeholder="find: window, town, airfield, SAM, flight, package, speed …" maxlength="40" autocomplete="off"><div class="pal-l" id="pal-list" role="listbox" aria-label="Matches"></div>`;
  const i = el.querySelector('.pal-t');
  i.value = q;
  i.oninput = () => { q = i.value; cur = 0; draw(); };
  i.onkeydown = e => {
    const r = el._r || [];
    if (e.key === 'Tab') { e.preventDefault(); i.focus(); }
    else if (e.key === 'ArrowDown') { cur = Math.min(r.length - 1, cur + 1); draw(); }
    else if (e.key === 'ArrowUp') { cur = Math.max(0, cur - 1); draw(); }
    else if (e.key === 'Enter') { const x = r[cur]; palClose(); x?.run(); }
    else if (e.key === 'Escape') palClose();
    else return;
    e.preventDefault();
  };
  el.onclick = e => { const b = e.target.closest('[data-i]'); if (!b) return; const x = (el._r || [])[+b.dataset.i]; palClose(); x?.run(); };
  draw();
  i.focus();
}

export const palShown = () => on;
export function palClose() { palOpen(false); }

/// Ctrl+K (and Cmd+K): the palette, only over the map - the menu has its own keys.
export function palKey(e) {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); if (st.screen === 'map' && !W.Nowar) palOpen(!on); return true; }
  if (on && e.key === 'Escape') { palClose(); return true; }
  return false;
}
