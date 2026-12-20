// Offline mock of the DcsFront server: serves web/ plus two captured endpoints from a fixture,
// stubs every POST, so the browser UI runs without DCS, without Windows and without a war.
//   node web/dev/mock.mjs [fixtureName]        (port: MOCK_PORT env, default 8645)
// Fixtures live in web/dev/fixtures/<name>/{state.json,static.json}, captured from /api/state and /api/static.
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

export const server = createServer(async (req, res) => {
  const url = new URL(req.url, 'http://localhost');
  const p = url.pathname;
  if (p === '/api/state') return file(res, join(fixtures, fixture, 'state.json'));
  if (p === '/api/static') return file(res, join(fixtures, fixture, 'static.json'));
  if (p === '/api/saves') return send(res, 200, JSON.stringify(names.map(n => ({ File: n + '.json', Name: n, Setup: 'Caucasus', Day: 1, T: '2026-12-20T00:00:00', Current: n === fixture }))));
  if (req.method === 'POST') return send(res, 200, '{"ok":true}');            // writes are stubs: the fixture is read-only
  if (p.startsWith('/tiles/')) return send(res, 404, '');                     // no tile pyramid offline: the map falls back to its background
  if (p.startsWith('/api/')) return send(res, 404, '{}');
  if (p === '/') return file(res, join(web, 'index.html'));
  file(res, join(web, p));
}).listen(port, () => console.log(`mock on http://localhost:${port}/ with fixture ${fixture} (${names.join(', ')})`));