// The JS tools must satisfy fixtures/ai/*.json, the same golden vectors the C# port is tested against.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { buildSong } from '../tools/lib/song.mjs';
import { check } from '../tools/lib/draft.mjs';
import { decodeAudio, measureAudio, parseSection } from '../tools/lib/audio.mjs';

const fixture = (name) => JSON.parse(readFileSync(new URL(`../fixtures/ai/${name}`, import.meta.url), 'utf8'));
const template = readFileSync(new URL('../tools/data/template.prst', import.meta.url));
const outcome = (fn) => {
  try {
    return { ok: true, ...fn() };
  } catch (err) {
    return { ok: false, error: err.message };
  }
};

for (const v of fixture('songs.json')) {
  test(`contract song: ${v.name}`, () => {
    const got = outcome(() => {
      const { buf, sceneBytes } = buildSong(v.song, { template, author: 'gp200-presets' });
      return { prstBase64: buf.toString('base64'), sceneBytes };
    });
    assert.deepEqual(got, v.expect);
  });
}

for (const v of fixture('drafts.json')) {
  test(`contract draft: ${v.name}`, () => {
    assert.deepEqual(JSON.parse(JSON.stringify(outcome(() => ({ song: check(v.text, template) })))), v.expect);
  });
}

const audio = fixture('audio.json');
for (const v of audio.cases) {
  test(`contract audio: ${v.name}`, () => {
    const file = join(mkdtempSync(join(tmpdir(), 'gp200-contract-')), 'tone.wav');
    const r = spawnSync('ffmpeg', ['-v', 'error', '-y', ...v.ffmpeg, '-ac', '1', file]);
    assert.equal(r.status, 0, String(r.stderr));
    const got = measureAudio(decodeAudio(file, v.section ? parseSection(v.section) : null));
    const { db, centroidRatio, durationSec } = audio.tolerance;
    assert.ok(Math.abs(got.durationSec - v.expect.durationSec) <= durationSec, `duration ${got.durationSec}`);
    assert.ok(Math.abs(got.centroidHz - v.expect.centroidHz) <= v.expect.centroidHz * centroidRatio, `centroid ${got.centroidHz}`);
    for (const k of ['rmsDb', 'peakDb', 'crestDb']) assert.ok(Math.abs(got[k] - v.expect[k]) <= db, `${k} ${got[k]}`);
    for (const [band, value] of Object.entries(v.expect.bandsDb)) {
      // Bands far below the dominant one are numerically noisy; compare only the meaningful ones.
      if (value > -40) assert.ok(Math.abs(got.bandsDb[band] - value) <= db, `${band} ${got.bandsDb[band]}`);
    }
  });
}
