// Frame-time smoke for the largest offline UI fixture.
//   node web/dev/perf.mjs [fixtureName]
//   PERF_BUDGET_MS=50 PERF_ITERATIONS=64 node web/dev/perf.mjs
// Needs node >= 21 (or bun) for the global WebSocket and a local Edge/Chrome.
import { existsSync, readdirSync, statSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import { spawn, execSync } from 'node:child_process';

const here = fileURLToPath(new URL('.', import.meta.url));
const fixtures = join(here, 'fixtures');
const names = readdirSync(fixtures).filter(n => existsSync(join(fixtures, n, 'state.json')));
if (!names.length) throw new Error('no UI fixtures found');
const largest = names.sort((a, b) => statSync(join(fixtures, b, 'state.json')).size - statSync(join(fixtures, a, 'state.json')).size)[0];
const fixture = process.argv[2] && names.includes(process.argv[2]) ? process.argv[2] : largest;
const port = Number(process.env.MOCK_PORT || 8646);
const url = process.env.MOCK_URL || `http://127.0.0.1:${port}/`;
const debugPort = Number(process.env.PERF_DEBUG_PORT || 9733 + Math.floor(Math.random() * 400));
const profile = join(tmpdir(), 'dcsfront-perf-' + process.pid + '-' + debugPort);
const iterations = Number(process.env.PERF_ITERATIONS || 64);
const budget = Number(process.env.PERF_BUDGET_MS || 50);
const sleep = ms => new Promise(r => setTimeout(r, ms));

function findBrowser() {
  if (process.env.PERF_BROWSER) return process.env.PERF_BROWSER;
  const candidates = [
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
  ];
  return candidates.find(existsSync);
}

let mock, browser, ws;
try {
  if (!process.env.MOCK_URL) {
    mock = spawn(process.execPath, [join(here, 'mock.mjs'), fixture], { env: { ...process.env, MOCK_PORT: String(port) }, stdio: 'ignore' });
  }
  const executable = findBrowser();
  if (!executable) throw new Error('set PERF_BROWSER to a local Edge/Chrome executable');
  browser = spawn(executable, ['--headless=new', '--no-sandbox', '--disable-gpu', `--remote-debugging-port=${debugPort}`, '--user-data-dir=' + profile, 'about:blank'], { stdio: 'ignore', detached: true });
  let ready = false;
  for (let i = 0; i < 75; i++) {
    try { await fetch(`http://127.0.0.1:${debugPort}/json/version`); ready = true; break; } catch { await sleep(200); }
  }
  if (!ready) throw new Error('headless browser did not start');
  if (!process.env.MOCK_URL) {
    let online = false;
    for (let i = 0; i < 50; i++) {
      try { await fetch(url); online = true; break; } catch { await sleep(200); }
    }
    if (!online) throw new Error('offline fixture server did not start');
  }
  const targets = await (await fetch(`http://127.0.0.1:${debugPort}/json/list`)).json();
  ws = new WebSocket(targets.find(t => t.type === 'page').webSocketDebuggerUrl);
  await new Promise(r => ws.onopen = r);
  let id = 0;
  const pending = new Map();
  ws.onmessage = m => {
    const r = JSON.parse(m.data);
    if (r.id && pending.has(r.id)) { const p = pending.get(r.id); pending.delete(r.id); r.error ? p.reject(r.error) : p.resolve(r); }
  };
  const send = (method, params = {}) => new Promise((resolve, reject) => { const i = ++id; pending.set(i, { resolve, reject }); ws.send(JSON.stringify({ id: i, method, params })); });
  const evaluate = async expression => {
    const r = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (r.result?.exceptionDetails) throw new Error(r.result.exceptionDetails.text || 'page evaluation failed');
    return r.result?.result?.value;
  };
  const waitFor = async (expression, timeout = 30000) => {
    for (let i = 0; i < timeout / 250; i++) {
      try { if (await evaluate(expression)) return; } catch { }
      await sleep(250);
    }
    throw new Error('timed out waiting for: ' + expression);
  };
  await send('Page.enable');
  await send('Emulation.setDeviceMetricsOverride', { width: 1365, height: 768, deviceScaleFactor: 1, mobile: false });
  await send('Page.navigate', { url });
  await waitFor(`document.querySelector('#screen')?.textContent.includes('Continue') || document.querySelector('#map')?.offsetParent`);
  if (!await evaluate(`!!document.querySelector('#map')?.offsetParent`)) {
    await evaluate(`(() => { const e = [...document.querySelectorAll('button, [data-act]')].find(x => x.textContent.trim() === 'Continue'); e?.click(); return !!e; })()`);
  }
  await waitFor(`(async () => { const m = await import('/js/map/map.js'); return !!m.map; })()`);
  await evaluate(`(async () => { const m = await import('/js/map/map.js'); window.__dcsfrontPerfMap = m.map; window.__dcsfrontPerf = { times: [], on: true }; const tick = ts => { if (!window.__dcsfrontPerf.on) return; window.__dcsfrontPerf.times.push(ts); requestAnimationFrame(tick); }; requestAnimationFrame(tick); return true; })()`);
  await evaluate(`(() => { window.__dcsfrontPerf.times = []; return true; })()`);
  for (let i = 0; i < iterations; i++) {
    const moved = await evaluate(`(() => { const m = window.__dcsfrontPerfMap; if (!m) return false; m.panBy([${i % 2 ? 18 : -18}, ${i % 3 ? 8 : -8}], { duration: 0 }); if (${i % 2}) m.zoomOut({ duration: 0 }); else m.zoomIn({ duration: 0 }); return true; })()`);
    if (!moved) throw new Error('the map is not available during the pan/zoom run');
    await sleep(40);
  }
  await sleep(250);
  const stats = await evaluate(`(() => { const p = window.__dcsfrontPerf; p.on = false; const d = p.times.slice(1).map((t, i) => t - p.times[i]).filter(x => x >= 0).sort((a, b) => a - b); return { frames: d.length, avg: d.length ? d.reduce((a, b) => a + b, 0) / d.length : 0, p95: d.length ? d[Math.min(d.length - 1, Math.floor(d.length * .95))] : 0 }; })()`);
  if (stats.frames < 2) throw new Error('no animation frames were measured');
  console.log(`${fixture}: ${iterations} pan/zoom steps, ${stats.frames} frames, avg ${stats.avg.toFixed(1)} ms, p95 ${stats.p95.toFixed(1)} ms (budget ${budget} ms)`);
  if (stats.p95 > budget) { console.error(`frame-time budget exceeded: p95 ${stats.p95.toFixed(1)} ms > ${budget} ms`); process.exitCode = 1; }
} catch (e) {
  console.error(e.stack || e.message || e);
  process.exitCode = 1;
} finally {
  ws?.close();
  mock?.kill();
  if (browser) {
    try { if (process.platform === 'win32') execSync(`taskkill /pid ${browser.pid} /t /f`, { stdio: 'ignore' }); else browser.kill(); }
    catch { browser.kill(); }
  }
  rmSync(profile, { recursive: true, force: true });
}
