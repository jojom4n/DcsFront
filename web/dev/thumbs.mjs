// Regenerate the new-campaign wizard thumbnails (web/img/thumbs/<scenario>.png) from the DCS
// installation: the DCS picture crop plus the scenario's opening front. Builds Release first when the
// exe is missing; every thumbnail is rendered by DcsFront.exe --thumbs, so no browser or tile server is needed.
//   node web/dev/thumbs.mjs
import { spawnSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = fileURLToPath(new URL('.', import.meta.url));
const root = resolve(here, '../..');
const exe = join(root, 'src/DcsFront/bin/Release/net8.0-windows/DcsFront.exe');
const out = join(root, 'web/img/thumbs');
if (!existsSync(exe)) {
  const build = spawnSync('dotnet', ['build', '-c', 'Release', join(root, 'src/DcsFront/DcsFront.csproj')], { stdio: 'inherit' });
  if (build.status !== 0) process.exit(build.status ?? 1);
}
const run = spawnSync(exe, ['--thumbs', out], { stdio: 'inherit' });
process.exit(run.status ?? 1);
