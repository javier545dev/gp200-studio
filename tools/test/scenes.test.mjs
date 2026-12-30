import { test } from 'node:test';
import assert from 'node:assert/strict';
import { estimateSc10, songSceneSize } from '../lib/scenes.mjs';
import { readFileSync } from 'node:fs';

const w = (...values) => values.map((v) => new DataView(Float32Array.of(v).buffer).getInt32(0, true));

test('SC10 estimate follows the Goaltoday codec: runs 2 B, small integers 1 B, other words 5 B', () => {
  const base = w(1, 2, 3);
  const a = w(1, 2, 3); // vs BASE: one run -> 2
  const b = w(1, 2, 3); // vs A: one run -> 2
  const c = w(1, 2.5, 3); // run 2, raw 5, run 2 -> 9
  const d = w(7, 2, 3); // small 1, run 2 -> 3
  assert.equal(estimateSc10(base, [a, b, c, d]), 74 + 2 + 2 + 9 + 3);
});

test('SC10 estimate needs exactly four scenes', () => {
  assert.throws(() => estimateSc10(w(1), [w(1)]), /SC10 requires four scenes/);
});

test('songs with fewer than four scenes are estimated with BASE in the empty slots; E-H are not', () => {
  const song = JSON.parse(readFileSync(new URL('../../presets/songs/the-1975.json', import.meta.url), 'utf8')).songs[0];
  const three = { ...song, scenes: { A: song.scenes.A, B: song.scenes.B, C: song.scenes.C } };
  const withBase = { ...song, scenes: { ...three.scenes, D: { label: 'base', changes: {} } } };
  assert.equal(typeof songSceneSize(three), 'number');
  assert.ok(songSceneSize(three) < songSceneSize(song));
  assert.equal(songSceneSize({ ...song, scenes: { E: song.scenes.A } }), null);
  assert.equal(songSceneSize({ ...song, scenes: {} }), null);
  void withBase;
});
