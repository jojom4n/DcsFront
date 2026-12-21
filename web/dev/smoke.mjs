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

await shot('home');                                                       // landing: continue, new campaign, load save
await clickText('Continue');
for (let i = 0; i < 60 && !(await evaluate(`!!document.getElementById('map')?.offsetParent`)); i++) await sleep(500);   // the map builds asynchronously: wait for the canvas to be on screen
await shot('map');                                                       // clean board: entering the campaign leaves every panel closed
await clickSel('[data-act="win"][data-id="frag"]');
await clickSel('[data-act="ftab"][data-v="list"]');                       // the dock opens on the Plan step when a flight is already yours; the list is the first tab
for (let i = 0; i < 20 && !(await evaluate(`!!document.querySelector('[data-pkg]')`)); i++) await sleep(500);   // the dock renders on the 1 s poll: wait for the rows, don't race them
if (await evaluate(`!!document.querySelector('[data-pkg]')`)) {
  await hoverRow('[data-pkg]'); await sleep(900);
  await shot('frag');                                                     // hover: the routes preview
  await clickRow('[data-pkg]'); await sleep(1200);                        // ▸ opens the package's elements
  if (!await evaluate(`!!document.querySelector('#w-frag.act')`)) throw new Error('the Frag window did not take the gold frame on selection');
  await clickSel('[data-act="ftab"][data-v="plan"]');                     // the Plan step: the Frag order's second tab, enabled because a flight is already yours
  for (let i = 0; i < 20 && !(await evaluate(`!!document.querySelector('.fhead')`)); i++) await sleep(500);   // the Plan step renders the flight's plan card
  await shot('plan');
}
await clickSel('[data-act="win"][data-id="ato"]'); await sleep(1200);     // open the ATO drawer
await shot('ato');
await clickSel('[data-act="layt"]'); await sleep(600);                            // open the Layers panel: the theme switcher lives there
const setTheme = v => evaluate(`(() => { const s = document.querySelector('[data-chg="theme"]'); if (!s) return false; s.value = ${JSON.stringify(v)}; s.dispatchEvent(new Event('change', { bubbles: true })); return true; })()`);
for (const th of ['day', 'red', 'night']) {                                      // every theme: the canvas palette must follow the tokens
  if (await setTheme(th)) { await sleep(1500); await shot(th); }
}
ws.close();
try { execSync(`taskkill /pid ${browser.pid} /t /f`, { stdio: 'ignore' }); } catch { browser.kill(); }
rmSync(profile, { recursive: true, force: true });