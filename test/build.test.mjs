import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { decodePreset } from '../tools/lib/prst.mjs';

const cli = fileURLToPath(new URL('../tools/build.mjs', import.meta.url));
const spec = fileURLToPath(new URL('../songs/the-1975.json', import.meta.url));

function run(...args) {
  return spawnSync(process.execPath, [cli, ...args], { encoding: 'utf8' });
}

test('builds every song of the spec into valid presets plus a guide', () => {
  const out = mkdtempSync(join(tmpdir(), 'gp200-'));
  const res = run(spec, '--out', out);
  assert.equal(res.status, 0, res.stderr);
  assert.equal(res.stderr, '');
  assert.equal(res.stdout, `Wrote 12 presets and README.md to ${out}\n`);
  const songs = JSON.parse(readFileSync(spec, 'utf8')).songs;
  const files = readdirSync(out).filter((f) => f.endsWith('.prst')).sort();
  assert.deepEqual(files, songs.map((s) => `${s.file}.prst`).sort());
  for (const song of songs) {
    const decoded = decodePreset(readFileSync(join(out, `${song.file}.prst`)));
    assert.equal(decoded.checksumOk, true);
    assert.equal(decoded.name, song.name);
    assert.equal(decoded.author, 'gp200-presets');
    for (const b of decoded.blocks) {
      assert.equal(b.effect, song.blocks[b.module].effect);
      assert.equal(b.on, song.blocks[b.module].on);
    }
  }
  const guide = readFileSync(join(out, 'README.md'), 'utf8');
  assert.match(guide, /^# The 1975 - GP-200 presets/);
  assert.match(guide, /## Scenes \(Custom firmware 0\.8\.4\)[\s\S]*A-H plus the saved BASE preset/);
  assert.match(guide, /## Chocolate[\s\S]*\| AMP \| J-120 CL \| on \| Gain 40/);
  assert.deepEqual(
    [...guide.matchAll(/^- Scene ([A-H]):/gm)].map((match) => match[1]),
    songs.flatMap((song) => Object.keys(song.scenes)),
  );
});

test('an invalid song fails with exit 1, a clear message and writes nothing', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-'));
  const bad = JSON.parse(readFileSync(spec, 'utf8'));
  bad.songs[1].blocks.AMP.params.Gain = 150;
  const badSpec = join(dir, 'bad.json');
  writeFileSync(badSpec, JSON.stringify(bad));
  const out = join(dir, 'out');
  const res = run(badSpec, '--out', out);
  assert.equal(res.status, 1);
  assert.equal(res.stdout, '');
  assert.equal(
    res.stderr,
    'error: 02-The-Sound: AMP J-120 CL: Gain=150 outside 0..100\nUsage: node tools/build.mjs <spec.json> [--out <dir>]\n',
  );
  assert.equal(existsSync(out), false);
});

test('missing spec argument prints usage and exits 1', () => {
  const res = run();
  assert.equal(res.status, 1);
  assert.equal(res.stderr, 'error: missing <spec.json>\nUsage: node tools/build.mjs <spec.json> [--out <dir>]\n');
});
