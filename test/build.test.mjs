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

function runBadScene(mutate, mutateSong = () => {}) {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-'));
  const bad = JSON.parse(readFileSync(spec, 'utf8'));
  mutate(bad.songs[0].scenes);
  mutateSong(bad.songs[0]);
  const badSpec = join(dir, 'bad.json');
  writeFileSync(badSpec, JSON.stringify(bad));
  const out = join(dir, 'out');
  return { res: run(badSpec, '--out', out), out };
}

for (const [title, mutate, message] of [
  ['unknown block', (s) => { s.A.changes = { XYZ: { on: true } }; }, '01-Chocolate: scene A: unknown block XYZ'],
  ['unknown param', (s) => { s.A.changes = { DLY: { params: { Bogus: 1 } } }; }, '01-Chocolate: scene A: DLY Analog: unknown param "Bogus"'],
  ['value out of range', (s) => { s.D.changes = { VOL: { params: { Volume: 150 } } }; }, '01-Chocolate: scene D: VOL Volume: Volume=150 outside 0..100'],
  ['empty changes', (s) => { s.B.changes = {}; }, '01-Chocolate: scene B: no changes'],
  ['unknown change field', (s) => { s.C.changes = { MOD: { bypass: true } }; }, '01-Chocolate: scene C: MOD: unknown field "bypass"'],
  ['text-only scene', (s) => { s.A = 'Dry rhythm'; }, '01-Chocolate: scene A: expected { label, changes }'],
]) {
  test(`a scene with ${title} fails with exit 1, a clear message and writes nothing`, () => {
    const { res, out } = runBadScene(mutate);
    assert.equal(res.status, 1);
    assert.equal(res.stdout, '');
    assert.equal(res.stderr, `error: ${message}\nUsage: node tools/build.mjs <spec.json> [--out <dir>]\n`);
    assert.equal(existsSync(out), false);
  });
}

test('every scene is structured and level boosts are BASE + 10', () => {
  const songs = JSON.parse(readFileSync(spec, 'utf8')).songs;
  for (const song of songs) {
    for (const [id, scene] of Object.entries(song.scenes)) {
      assert.equal(typeof scene.label, 'string', `${song.file} ${id}`);
      assert.ok(Object.keys(scene.changes).length > 0, `${song.file} ${id}`);
      if (scene.label.includes('+10 over the base value')) {
        assert.deepEqual(scene.changes, { VOL: { params: { Volume: song.blocks.VOL.params.Volume + 10 } } });
      }
    }
  }
});

test('the guide shows each scene label verbatim', () => {
  const out = mkdtempSync(join(tmpdir(), 'gp200-'));
  assert.equal(run(spec, '--out', out).status, 0);
  const guide = readFileSync(join(out, 'README.md'), 'utf8');
  assert.match(guide, /^- Scene D: Solo\/level boost: VOL Volume \+10 over the base value\.$/m);
  assert.match(guide, /^- Scene A: Dry rhythm: MOD off, DLY Mix 8\.$/m);
});

test('scenes that exceed the estimated SC10 memory fail and write nothing', () => {
  const catalog = JSON.parse(readFileSync(new URL('../tools/data/effects.json', import.meta.url), 'utf8'));
  const knob = (module, blockSpec, name) =>
    Object.values(catalog).find((e) => e.name === blockSpec.effect && e.modules.includes(module))?.params.find((p) => p.name.trim() === name && p.type === 'knob');
  const { res, out } = runBadScene((scenes) => {}, (song) => {
    ['A', 'B', 'C', 'D'].forEach((id, k) => {
      const changes = {};
      for (const [module, blockSpec] of Object.entries(song.blocks)) {
        for (const [name, value] of Object.entries(blockSpec.params ?? {})) {
          const def = knob(module, blockSpec, name);
          if (!def) continue;
          const step = 0.1 + 0.1 * k;
          (changes[module] ??= { params: {} }).params[name] = value + step <= def.max ? value + step : value - step;
        }
      }
      song.scenes[id] = { label: `dense ${id}`, changes };
    });
  });
  assert.equal(res.status, 1);
  assert.match(res.stderr, /^error: 01-Chocolate: scene memory estimate \d+ bytes exceeds 380 \(SC10, four scenes\)\n/);
  assert.equal(existsSync(out), false);
});

test('the guide reports the scene memory estimate per song', () => {
  const out = mkdtempSync(join(tmpdir(), 'gp200-'));
  assert.equal(run(spec, '--out', out).status, 0);
  const guide = readFileSync(join(out, 'README.md'), 'utf8');
  assert.equal([...guide.matchAll(/^- Scene memory \(estimate\): \d+ of 380 bytes$/gm)].length, 12);
});

test('missing spec argument prints usage and exits 1', () => {
  const res = run();
  assert.equal(res.status, 1);
  assert.equal(res.stderr, 'error: missing <spec.json>\nUsage: node tools/build.mjs <spec.json> [--out <dir>]\n');
});
