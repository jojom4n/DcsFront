// Screenshot smoke for the offline UI, dependency-free: drives a headless Edge/Chrome over CDP
// (needs node >= 21 or bun for the global WebSocket) against web/dev/mock.mjs and writes reference
// shots per screen into web/dev/shots/<fixture>/.
//   node web/dev/smoke.mjs [fixtureName]        (port: MOCK_PORT env, default 8645)
import { mkdirSync, existsSync, readdirSync, writeFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import { spawn, execSync } from 'node:child_process';

const here = fileURLToPath(new URL('.', import.meta.url));
const fixtures = join(here, 'fixtures');
const names = readdirSync(fixtures).filter(n => existsSync(join(fixtures, n, 'state.json')));
const fixture = process.argv[2] && names.includes(process.argv[2]) ? process.argv[2] : names[0];
const port = Number(process.env.MOCK_PORT || 8645);                             // same default as web/dev/mock.mjs
const url = process.env.MOCK_URL || `http://localhost:${port}/`;
const debugPort = Number(process.env.SMOKE_DEBUG_PORT || 9333 + Math.floor(Math.random() * 400));   // a zombie browser on a fixed port would steal the connection
const profile = join(tmpdir(), 'dcsfront-smoke-' + process.pid + '-' + debugPort);

function findBrowser() {
  if (process.env.SMOKE_BROWSER) return process.env.SMOKE_BROWSER;
  const c = [
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
  ];
  return c.find(existsSync);
}

const sleep = ms => new Promise(r => setTimeout(r, ms));
const browser = spawn(findBrowser(), ['--headless=new', '--no-sandbox', '--disable-gpu', `--remote-debugging-port=${debugPort}`, '--user-data-dir=' + profile, 'about:blank'], { stdio: 'ignore', detached: true });
browser.unref();
for (let i = 0; i < 50; i++) { try { await fetch(`http://127.0.0.1:${debugPort}/json/version`); break; } catch { await sleep(200); } }
const targets = await (await fetch(`http://127.0.0.1:${debugPort}/json/list`)).json();
const ws = new WebSocket(targets.find(t => t.type === 'page').webSocketDebuggerUrl);
await new Promise(r => ws.onopen = r);
let id = 0;
const pending = new Map();
ws.onmessage = m => { const r = JSON.parse(m.data); if (r.id && pending.has(r.id)) { pending.get(r.id)(r); pending.delete(r.id); } };
const send = (method, params = {}) => new Promise(res => { const i = ++id; pending.set(i, res); ws.send(JSON.stringify({ id: i, method, params })); });
const evaluate = async expression => (await send('Runtime.evaluate', { expression, returnByValue: true })).result?.result?.value;

await send('Page.enable');
await send('Emulation.setDeviceMetricsOverride', { width: 1365, height: 768, deviceScaleFactor: 1, mobile: false });
await send('Page.navigate', { url });
for (let i = 0; i < 60; i++) { if (await evaluate(`!!document.querySelector('canvas')`)) break; await sleep(300); }
if (!await evaluate(`!!document.querySelector('canvas')`)) throw new Error('the UI did not render at ' + url);
await sleep(5000);                                   // state poll, canvases, layer sources

const shots = join(here, 'shots', fixture);
mkdirSync(shots, { recursive: true });
const shot = async name => {
  const r = await send('Page.captureScreenshot', { format: 'png' });
  writeFileSync(join(shots, name + '.png'), Buffer.from(r.result.data, 'base64'));
};
const hoverRow = sel => evaluate(`(() => { const el = document.querySelector(${JSON.stringify(sel)}); if (!el) return false; el.dispatchEvent(new MouseEvent('mouseover', { bubbles: true })); return true; })()`);   // CDP input does not reach the page reliably here: drive the same listeners with DOM events
const clickRow = sel => evaluate(`(() => { const el = document.querySelector(${JSON.stringify(sel)}); if (!el) return false; el.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true })); el.click(); return true; })()`);   // pointerdown lights the window frame, click runs the row action
const clickText = t => evaluate(`(() => { const k = ${JSON.stringify(t.toLowerCase())}; const els = [...document.querySelectorAll('*')].filter(e => e.textContent.trim().toLowerCase() === k); const el = els[els.length - 1]; (el?.closest('button, [data-act], .card') || el)?.click(); return !!el; })()`);
const clickSel = sel => evaluate(`(() => { const el = document.querySelector(${JSON.stringify(sel)}); if (!el) return false; el.click(); return true; })()`);   // rail buttons carry their key digit in the textContent, so their labels never match clickText
const clickChip = i => evaluate(`(() => { const el = document.querySelectorAll('.fchip')[${i}]; if (!el) return false; el.click(); return true; })()`);
const setSelect = (k, values) => evaluate(`(() => { const s = document.querySelector('.fadb [data-k="${k}"]'); if (!s) return false; const wanted = ${JSON.stringify(values)}; for (const o of s.options) o.selected = wanted.includes(o.value); s.dispatchEvent(new Event('change', { bubbles: true })); return true; })()`);

await shot('home');                                                       // landing: continue, new campaign, load save
await clickText('Continue');
for (let i = 0; i < 60 && !(await evaluate(`!!document.getElementById('map')?.offsetParent`)); i++) await sleep(500);   // the map builds asynchronously: wait for the canvas to be on screen
await shot('map');                                                       // clean board: entering the campaign leaves every panel closed
await clickSel('[data-act="win"][data-id="frag"]');
await clickSel('[data-act="ftab"][data-v="list"]');                       // the dock opens on the Plan step when a flight is already yours; the list is the first tab
for (let i = 0; i < 20 && !(await evaluate(`!!document.querySelector('[data-pkg]')`)); i++) await sleep(500);   // the dock renders on the 1 s poll: wait for the rows, don't race them
const b4 = await evaluate(`(() => { const q = s => document.querySelector(s), first = q('[data-pkg]'), tools = q('.ftools'); return { play: q('.fplay input')?.checked, chips: document.querySelectorAll('.fchip').length, adv: q('[data-act="ofadv"]')?.textContent, legend: !!q('.flegend'), gap: first && tools ? Math.round(first.getBoundingClientRect().top - tools.getBoundingClientRect().bottom) : -1, clamp: !!q('.fnote .clamp'), note: !!q('[data-act="fnote"]') }; })()`);
if (!b4.play) throw new Error('Frag does not default to playable squadrons');
if (!b4.chips) throw new Error('Frag has no mission-family chips');
if (!/Filtri avanzati \(0\)/.test(b4.adv || '')) throw new Error('advanced filters do not start at (0): ' + b4.adv);
if (!b4.legend) throw new Error('the difficulty/route-risk legend is not visible');
if (b4.gap < 0 || b4.gap > 120) throw new Error('the first package is not within 120px of the filter header: ' + b4.gap);
if (!b4.clamp || !b4.note) throw new Error('the long note is not clamped with a ? button');
await clickChip(0); await sleep(300);
await clickChip(1); await sleep(300);
if (!await evaluate(`document.querySelectorAll('.fchip.on').length === 2`)) throw new Error('two family chips did not stay active together');
await clickSel('[data-act="oclear"]'); await sleep(300);
await clickSel('[data-act="ofadv"]'); await sleep(300);
if (!await evaluate(`!!document.querySelector('.fadb')`)) throw new Error('the advanced filters did not open');
if (!await evaluate(`document.querySelector('.fadb [data-k="sort"]')?.multiple === false`)) throw new Error('sort must remain a single-select filter');
await setSelect('task', ['CAP', 'CAS']); await sleep(300);
if (!await evaluate(`(() => { const s = document.querySelector('.fadb [data-k="task"]'), v = s ? [...s.selectedOptions].map(o => o.value) : []; return v.length === 2 && ['CAP', 'CAS'].every(x => v.includes(x)); })()`)) throw new Error('CAP and CAS did not stay selected together');
if (!/Filtri avanzati \(2\)/.test(await evaluate(`document.querySelector('[data-act="ofadv"]').textContent`))) throw new Error('two mission-type selections were not counted');
if (!await evaluate(`(() => { const rows = [...document.querySelectorAll('tr.pk')]; return rows.length > 0 && rows.every(r => /(CAP|CAS)/.test(r.textContent)); })()`)) throw new Error('mission-type filter did not reduce packages to CAP or CAS');
await setSelect('dif', ['2', '3']); await sleep(300);
if (!/Filtri avanzati \(4\)/.test(await evaluate(`document.querySelector('[data-act="ofadv"]').textContent`))) throw new Error('mission type and difficulty did not combine as separate active filters');
if (!await evaluate(`(() => { const rows = [...document.querySelectorAll('tr.pk')]; return rows.every(r => /(CAP|CAS)/.test(r.textContent) && [2, 3].includes((r.textContent.match(/★/g) || []).length)); })()`)) throw new Error('task and difficulty filters did not combine with AND');
await clickSel('[data-act="oclear"]'); await sleep(300);
if (!await evaluate(`document.querySelectorAll('.fchip.on').length === 0 && document.querySelector('.fadb [data-k="task"]')?.selectedOptions.length === 0`)) throw new Error('reset did not clear multi-select filters');
await clickSel('[data-act="ofadv"]'); await sleep(300);
await clickSel('[data-act="fnote"]'); await sleep(300);
if (await evaluate(`!!document.querySelector('.fnote .clamp')`)) throw new Error('the ? button did not expand the note');
await clickSel('[data-act="fnote"]'); await sleep(300);
if (await evaluate(`!!document.querySelector('[data-pkg]')`)) {
  await hoverRow('[data-pkg]'); await sleep(900);
  await shot('frag');                                                     // hover: the routes preview
  await clickRow('[data-pkg]'); await sleep(1200);                        // ▸ opens the package's elements
  if (!await evaluate(`!!document.querySelector('#w-frag.act')`)) throw new Error('the Frag window did not take the gold frame on selection');
  await clickSel('[data-act="ftab"][data-v="plan"]');                     // the Plan step: the Frag order's second tab, enabled because a flight is already yours
  for (let i = 0; i < 20 && !(await evaluate(`!!document.querySelector('.fhead')`)); i++) await sleep(500);   // the Plan step renders the flight's plan card
  await send('Emulation.setDeviceMetricsOverride', { width: 1920, height: 1080, deviceScaleFactor: 1, mobile: false });
  for (let i = 0; i < 20 && !(await evaluate(`!!document.querySelector('.check-entry')`)); i++) await sleep(500);
  const b5 = await evaluate(`(() => { const q = s => document.querySelector(s), first = q('.wpt tr:nth-child(2)'), win = q('.win-b'), bar = q('.wnav'), input = q('.wpt input[type=number]'), r = first?.getBoundingClientRect(), wr = win?.getBoundingClientRect(), br = bar?.getBoundingClientRect(); return { timeline: !!q('.ptimeline'), options: !!q('.optbar'), check: !!q('.checkbar'), visible: !!r && !!wr && r.top >= wr.top && r.bottom <= (br?.top || wr.bottom), hdg: (q('.wpt tr:nth-child(3) td:nth-child(4)')?.textContent || '').includes('°'), fuel: !!q('.wpt .fuel')?.textContent.trim(), km: /\\bkm\\b/i.test(q('#w-frag')?.textContent || ''), spinners: input ? getComputedStyle(input).appearance : 'missing' }; })()`);
  if (!b5.timeline || !b5.options || !b5.check) throw new Error('Plan v2 is missing the package timeline, collapsed options or sticky CHECK');
  if (!b5.visible) throw new Error('the first waypoint is not visible without scrolling at 1080p');
  if (!b5.hdg || !b5.fuel) throw new Error('the waypoint table has no HDG/DST or engine fuel');
  if (b5.km) throw new Error('the Plan still contains km units');
  if (b5.spinners !== 'textfield') throw new Error('waypoint number inputs still have native spinners: ' + b5.spinners);
  await shot('plan');
  await clickSel('[data-act="popts"]'); await sleep(200);
  if (!await evaluate(`!!document.querySelector('.plan-form')`)) throw new Error('Plan options did not expand');
  await clickSel('[data-act="popts"]');
  await clickSel('[data-act="palt"][data-v="msl"]'); await sleep(200);
  if (!await evaluate(`document.querySelector('.wpt input')?.dataset.alt === 'msl'`)) throw new Error('AGL/MSL toggle did not switch the editor to MSL');
  await clickSel('[data-act="palt"][data-v="agl"]');
  await clickSel('[data-act="popts"]'); await sleep(200);
  const totBefore = await evaluate(`document.querySelector('input.hm')?.value`);
  await evaluate(`(() => { const t = document.querySelector('input.hm'); t?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true, cancelable: true })); })()`);
  if (!totBefore || await evaluate(`document.querySelector('input.hm')?.value`) === totBefore) throw new Error('TOT ArrowUp did not edit the Zulu time');
  await sleep(300);
  await clickSel('.check-entry'); await sleep(200);
  if (!await evaluate(`!document.getElementById('dlg').hidden && document.getElementById('dlg').textContent.includes('Check')`)) throw new Error('CHECK entries did not open the check dialog');
  await clickSel('[data-act="dlgclose"]');
  await send('Emulation.setDeviceMetricsOverride', { width: 1365, height: 768, deviceScaleFactor: 1, mobile: false });
}
await clickSel('[data-act="win"][data-id="ato"]'); await sleep(1200);     // open the ATO drawer
if (!await evaluate(`document.querySelector('.afilt input')?.checked`)) throw new Error('the ATO playable flag is not shared with Frag');
await shot('ato');
await clickSel('[data-act="layt"]'); await sleep(600);                            // open the Layers panel: the theme switcher lives there
if (await evaluate(`document.querySelector('[data-bm]')?.value`) !== 'sat') throw new Error('the map does not default to Satellite');
const setTheme = v => evaluate(`(() => { const s = document.querySelector('[data-chg="theme"]'); if (!s) return false; s.value = ${JSON.stringify(v)}; s.dispatchEvent(new Event('change', { bubbles: true })); return true; })()`);
for (const th of ['day', 'red', 'night']) {                                      // every theme: the canvas palette must follow the tokens
  if (await setTheme(th)) { await sleep(1500); await shot(th); }
}
await clickSel('[data-act="theme"]'); await sleep(400);   // the rail button cycles Night → Day → Red-night → Night, icon and label follow
const compact = await evaluate(`['hidepanels', 'ruler', 'theme', 'zin', 'zout', 'zfit'].map(a => { const b = document.querySelector('[data-act="' + a + '"]'); return b && b.classList.contains('z'); })`);
if (compact.some(v => !v)) throw new Error('Hide, Ruler, Theme, +, -, box are not all in the compact zoom group');
const railOrder = await evaluate(`[...document.querySelectorAll('#rail [data-act]')].map(b => b.dataset.act).join(',')`);
if (!railOrder.includes('hidepanels,ruler,theme,zin,zout,zfit')) throw new Error('the compact rail group is out of order: ' + railOrder);
const themeNow = () => evaluate(`document.documentElement.dataset.theme || 'night'`);
if (await themeNow() !== 'day') throw new Error('the rail theme button did not switch to Day');
await clickSel('[data-act="theme"]'); await sleep(400);
if (await themeNow() !== 'red') throw new Error('the rail theme button did not switch to Red-night');
await clickSel('[data-act="theme"]'); await sleep(400);
if (await themeNow() !== 'night') throw new Error('the rail theme button did not switch back to Night');
await shot('rail-theme');
const key = k => evaluate(`dispatchEvent(new KeyboardEvent('keydown', { key: ${JSON.stringify(k)}, bubbles: true }))`);   // same listener the real keyboard hits
const middle = () => evaluate(`(() => { const m = document.getElementById('map'), b = m.getBoundingClientRect(), o = { button: 1, bubbles: true, cancelable: true, clientX: b.left + b.width / 2, clientY: b.top + b.height / 2 }; m.dispatchEvent(new MouseEvent('mousedown', o)); m.dispatchEvent(new MouseEvent('mouseup', o)); return true; })()`);   // a full click: route-edit's capture listener clears down on mouseup, or put() would skip the rail refresh
const rulerOn = () => evaluate(`document.getElementById('map').classList.contains('ruler-on')`);
await key('r'); await sleep(300);
if (!await rulerOn()) throw new Error('the R hotkey did not switch the ruler on');
await shot('ruler');
await key('r'); await sleep(300);
if (await rulerOn()) throw new Error('the R hotkey did not switch the ruler off');
await middle(); await sleep(300);                         // middle click opens the ruler and starts it from the clicked point
if (!await rulerOn()) throw new Error('the middle click did not open the ruler');
await middle(); await sleep(300);                         // middle click also fixes the end; the measurement stays visible
if (!await rulerOn()) throw new Error('the middle click did not fix the end of the ruler');
await middle(); await sleep(300);                         // a further middle click closes the complete measurement
if (await rulerOn()) throw new Error('the middle click did not close the completed ruler');
await clickSel('[data-act="hidepanels"]'); await sleep(400);   // H: panels are hidden, not closed
if (await evaluate(`document.getElementById('wins').style.display`) !== 'none') throw new Error('Hide all panels did not hide the windows');
const hideState = await evaluate(`(() => { const b = document.querySelector('[data-act="hidepanels"]'); return b ? b.title + '|' + b.className : 'MISSING'; })()`);
if (!hideState.includes('Show all panels') || !hideState.includes('on')) throw new Error('the rail button does not show the hidden state: ' + hideState);
await shot('panels-hidden');
await key('h'); await sleep(400);                         // H brings them back, every open window keeps its state
if (await evaluate(`document.getElementById('wins').style.display`) === 'none') throw new Error('the H hotkey did not bring the panels back');
if (!await evaluate(`!!document.querySelector('#w-frag')`)) throw new Error('hiding the panels closed a window instead of hiding it');
ws.close();
try { execSync(`taskkill /pid ${browser.pid} /t /f`, { stdio: 'ignore' }); } catch { browser.kill(); }
rmSync(profile, { recursive: true, force: true });