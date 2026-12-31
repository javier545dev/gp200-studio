// roadmap-songs-live S8a: the optional per-song `drums` object ({ pattern, bpm }) of the song spec.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildSong, DRUM_PATTERNS, resolveDrums } from '../lib/song.mjs';

const template = readFileSync(new URL('../data/template.prst', import.meta.url));
const specPath = fileURLToPath(new URL('../../presets/songs/the-1975.json', import.meta.url));
const spec = JSON.parse(readFileSync(specPath, 'utf8'));
const base = spec.songs[0];
const withDrums = (drums, edit = () => {}) => {
  const song = structuredClone(base);
  delete song.drums;
  if (drums !== undefined) song.drums = drums;
  edit(song);
  return song;
};
const build = (song) => buildSong(song, { template, author: 'gp200-presets' });
const message = (song) => {
  try {
    build(song);
  } catch (err) {
    return err.message;
  }
  return assert.fail('expected the build to throw');
};

test('the stock pattern names are the 100 names of the pedal (DeviceSettings.DrumPatterns), unique', () => {
  assert.equal(DRUM_PATTERNS.length, 100);
  assert.equal(new Set(DRUM_PATTERNS.map((n) => n.toLowerCase())).size, 100);
  assert.equal(DRUM_PATTERNS[0], 'Classic Rock 1');
  assert.equal(DRUM_PATTERNS[47], 'Pop 1');
  assert.equal(DRUM_PATTERNS[99], '9/8');
});

test('a song without drums builds as before and resolves to null', () => {
  const song = withDrums(undefined);
  assert.equal(resolveDrums(song), null);
  assert.equal(build(song).drums, null);
});

test('drums by name resolve to the 1-based pattern, its stock name and the tempo', () => {
  const built = build(withDrums({ pattern: 'Pop 1', bpm: 96 }));
  assert.deepEqual(built.drums, { pattern: 48, name: 'Pop 1', bpm: 96 });
});

test('the name is matched ignoring case and outer spaces; a number 1-100 is the same pattern', () => {
  assert.deepEqual(resolveDrums(withDrums({ pattern: '  pop 1 ', bpm: 100 })), { pattern: 48, name: 'Pop 1', bpm: 100 });
  assert.deepEqual(resolveDrums(withDrums({ pattern: 48, bpm: 100 })), { pattern: 48, name: 'Pop 1', bpm: 100 });
  assert.deepEqual(resolveDrums(withDrums({ pattern: 1, bpm: 40 })), { pattern: 1, name: 'Classic Rock 1', bpm: 40 });
  assert.deepEqual(resolveDrums(withDrums({ pattern: 100, bpm: 250 })), { pattern: 100, name: '9/8', bpm: 250 });
});

test('without bpm the drums take the song bpm', () => {
  assert.deepEqual(resolveDrums(withDrums({ pattern: 'Pop 1' })), { pattern: 48, name: 'Pop 1', bpm: base.bpm });
  assert.equal(message(withDrums({ pattern: 'Pop 1' }, (s) => { delete s.bpm; })), 'drums: bpm is required (the song has no bpm)');
});

test('invalid drums are refused with exact texts', () => {
  const cases = [
    ['not an object', 'Pop 1', 'drums: expected { pattern, bpm }'],
    ['array', [], 'drums: expected { pattern, bpm }'],
    ['null', null, 'drums: expected { pattern, bpm }'],
    ['no pattern', { bpm: 100 }, 'drums: pattern is required (a number 1-100 or a name such as "Pop 1")'],
    ['unknown field', { pattern: 1, bpm: 100, volume: 5 }, 'drums: unknown field "volume"'],
    ['unknown name', { pattern: 'Polka Metal', bpm: 100 }, 'drums: unknown pattern "Polka Metal" (a number 1-100 or a name such as "Pop 1")'],
    ['pattern 0', { pattern: 0, bpm: 100 }, 'drums: pattern 0 outside 1..100'],
    ['pattern 101', { pattern: 101, bpm: 100 }, 'drums: pattern 101 outside 1..100'],
    ['pattern fraction', { pattern: 2.5, bpm: 100 }, 'drums: pattern must be a whole number 1..100'],
    ['pattern boolean', { pattern: true, bpm: 100 }, 'drums: pattern must be a name or a number 1..100'],
    ['bpm 39', { pattern: 1, bpm: 39 }, 'drums: bpm 39 outside 40..250'],
    ['bpm 251', { pattern: 1, bpm: 251 }, 'drums: bpm 251 outside 40..250'],
    ['bpm fraction', { pattern: 1, bpm: 100.5 }, 'drums: bpm must be a whole number 40..250'],
    ['bpm text', { pattern: 1, bpm: '100' }, 'drums: bpm must be a number'],
  ];
  for (const [name, drums, expected] of cases) assert.equal(message(withDrums(drums)), expected, name);
});

test('the song bpm is range-checked when the drums inherit it', () => {
  assert.equal(message(withDrums({ pattern: 1 }, (s) => { s.bpm = 30; })), 'drums: bpm 30 outside 40..250');
});

test('drums are validated after the blocks: a block error wins', () => {
  const song = withDrums({ pattern: 0 }, (s) => { s.blocks.AMP.params.Gain = 150; });
  assert.match(message(song), /AMP J-120 CL: Gain=150 outside 0\.\.100/);
});

test('build.mjs refuses a song with invalid drums and writes nothing', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-drums-'));
  const bad = structuredClone(spec);
  bad.songs[0].drums = { pattern: 101, bpm: 100 };
  const file = join(dir, 'bad.json');
  writeFileSync(file, JSON.stringify(bad));
  const out = join(dir, 'out');
  const res = spawnSync(process.execPath, [fileURLToPath(new URL('../build.mjs', import.meta.url)), file, '--out', out], { encoding: 'utf8' });
  assert.equal(res.status, 1);
  assert.match(res.stderr, /^error: 01-Chocolate: drums: pattern 101 outside 1\.\.100\n/);
  assert.equal(res.stdout, '');
});

test('the 1975 spec: 01-Chocolate carries stock Pop 1 at its own 100 BPM and every song still builds', () => {
  const chocolate = spec.songs.find((s) => s.file === '01-Chocolate');
  assert.deepEqual(resolveDrums(chocolate), { pattern: 48, name: 'Pop 1', bpm: 100 });
  for (const song of spec.songs) assert.doesNotThrow(() => build(song), song.file);
});
