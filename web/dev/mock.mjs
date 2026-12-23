// Offline mock of the DcsFront server: serves web/ plus two captured endpoints from a fixture,
// stubs every POST, so the browser UI runs without DCS, without Windows and without a war.
//   node web/dev/mock.mjs [fixtureName]        (port: MOCK_PORT env, default 8645)
// Fixtures live in web/dev/fixtures/<name>/{state.json,fixture.json}; the static catalogue is shared per
// scenario in web/dev/fixtures/_static/<scenario>.json (it is scenario-bound: playable types and loadouts differ).
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { existsSync, readdirSync } from 'node:fs';
import { extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = fileURLToPath(new URL('.', import.meta.url));
const web = resolve(here, '..');
const fixtures = join(here, 'fixtures');
const names = readdirSync(fixtures).filter(n => existsSync(join(fixtures, n, 'state.json')));
const fixture = process.argv[2] && names.includes(process.argv[2]) ? process.argv[2] : names[0];
const port = Number(process.env.MOCK_PORT || 8645);
const MIME = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.geojson': 'application/geo+json', '.png': 'image/png', '.svg': 'image/svg+xml', '.woff2': 'font/woff2' };

const send = (res, code, body, type = 'application/json') => { res.writeHead(code, { 'Content-Type': type, 'Cache-Control': 'no-store' }); res.end(body); };
const file = async (res, path) => {
  try { send(res, 200, await readFile(path), MIME[extname(path)] || 'application/octet-stream'); }
  catch { send(res, 404, '{}'); }
};
const assessment = f => {
  const wps = (f.Route || []).map((p, i) => ({ i, nm: i * 10, fuelLb: Math.max(0, 8000 - i * 500), minutes: Math.max(0, 120 - i * 5) }));
  return [
    { id: 'fuel', status: 'ok', text: '✓ Fuel: 120 NM of approx. 500 NM', data: { needNm: 120, reachNm: 500, fuelLb: 8000, minutes: 120, wps } },
    { id: 'conflict', status: 'ok', text: '✓ no conflicts with other friendly flights' },
    { id: 'airdefense', status: 'warn', text: '⚠ Route through known air defenses: Test-SAM' },
  ];
};
const readJson = async req => { let s = ''; for await (const c of req) s += c; return s ? JSON.parse(s) : {}; };
const staticOf = async name => {
  try { const m = JSON.parse(await readFile(join(fixtures, name, 'fixture.json'), 'utf8')); if (m.static) return join(fixtures, '_static', m.static + '.json'); } catch { }
  return join(fixtures, name, 'static.json');
};
export const server = createServer(async (req, res) => {
  const url = new URL(req.url, 'http://localhost');
  const p = url.pathname;
  if (p === '/api/state') return file(res, join(fixtures, fixture, 'state.json'));
  if (p === '/api/static') return file(res, await staticOf(fixture));
  if (p === '/api/saves') return send(res, 200, JSON.stringify(names.map(n => ({ File: n + '.json', Name: n, Setup: 'Caucasus', Day: 1, T: '2026-12-20T00:00:00', Current: n === fixture }))));
  if (p === '/api/assess') {                       // the Plan check contract, derived from the selected fixture route
    const state = JSON.parse(await readFile(join(fixtures, fixture, 'state.json'), 'utf8'));
    const f = state.Flights.find(x => x.Id === Number(url.searchParams.get('id')));
    if (!f) return send(res, 404, '{}');
    return send(res, 200, JSON.stringify(assessment(f)));
  }
  if (req.method === 'POST' && p === '/api/flight') { // writes are stubbed; return the engine's assessment contract
    const state = JSON.parse(await readFile(join(fixtures, fixture, 'state.json'), 'utf8')), j = await readJson(req);
    const f = state.Flights.find(x => x.Id === Number(j.Flight));
    if (!f) return send(res, 404, '{}');
    if (j.Tot) f.Tot = j.Tot;
    return send(res, 200, JSON.stringify(assessment(f)));
  }
  if (req.method === 'POST') return send(res, 200, '{"ok":true}');            // writes are stubs: the fixture is read-only
  if (p.startsWith('/tiles/')) return send(res, 404, '');                     // no tile pyramid offline: the map falls back to its background
  if (p.startsWith('/api/')) return send(res, 404, '{}');
  if (p === '/') return file(res, join(web, 'index.html'));
  file(res, join(web, p));
}).listen(port, () => console.log(`mock on http://localhost:${port}/ with fixture ${fixture} (${names.join(', ')})`));