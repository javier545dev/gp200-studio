// The JS tools must satisfy fixtures/ai/*.json, the same golden vectors the C# port is tested against.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { buildSong, routingContract } from '../lib/song.mjs';
import { check } from '../lib/draft.mjs';
import { checkDrumPattern } from '../lib/drums.mjs';
import { resolveConcert } from '../lib/concert.mjs';
import { decodeAudio, measureAudio, parseSection } from '../lib/audio.mjs';

const fixture = (name) => JSON.parse(readFileSync(new URL(`../../fixtures/ai/${name}`, import.meta.url), 'utf8'));
const template = readFileSync(new URL('../data/template.prst', import.meta.url));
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
      const { buf, sceneBytes, drums, routing } = buildSong(v.song, { template, author: 'gp200-presets' });
      return { prstBase64: buf.toString('base64'), sceneBytes, ...(drums ? { drums } : {}), ...(routing ? { routing: routingContract(routing) } : {}) };
    });
    assert.deepEqual(got, v.expect);
  });
}

for (const v of fixture('drafts.json')) {
  test(`contract draft: ${v.name}`, () => {
    assert.deepEqual(JSON.parse(JSON.stringify(outcome(() => ({ song: check(v.text, template) })))), v.expect);
  });
}

// S8d: the drum pattern library validator (app/Ai DrumLibrary mirrors it).
for (const v of fixture('drums.json')) {
  test(`contract drums: ${v.name}`, () => {
    assert.deepEqual(JSON.parse(JSON.stringify(outcome(() => ({ pattern: checkDrumPattern(v.pattern) })))), v.expect);
  });
}

// Concert files (concert-mode S2): the validator and slot/song/scene resolution (app/Ai/Concert mirrors it).
for (const v of fixture('concerts.json')) {
  test(`contract concert: ${v.name}`, () => {
    const got = outcome(() => ({ concert: resolveConcert(v.concert, { loadSongsFile: (path) => v.files[path] }) }));
    assert.deepEqual(JSON.parse(JSON.stringify(got)), v.expect);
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

test('contract prompts and schemas match the JS prompt builders', async () => {
  const { basePrompt, CLAUDE_SCHEMA, DRAFT_SCHEMA, refinePrompt, repairPrompt, toDraft } = await import('../lib/prompt.mjs');
  const { describeFeatures } = await import('../lib/audio.mjs');
  const p = fixture('prompts.json');
  const song = JSON.parse(readFileSync(new URL('../../presets/songs/the-1975.json', import.meta.url), 'utf8')).songs[0];
  assert.equal(basePrompt(p.request, false, null), p.basePlain);
  assert.equal(basePrompt(p.request, true, describeFeatures(p.features, '0:01-0:02')), p.baseMeasured);
  assert.equal(basePrompt(p.request, true, 'Focus on 1:00-1:30 of the video.'), p.baseYoutubeSection);
  assert.equal(repairPrompt(p.basePlain, 'PREVIOUS ANSWER', 'AMP J-120 CL: Gain=150 outside 0..100'), p.repair);
  assert.deepEqual(toDraft(song, 'Bright clean amp.'), p.refineDraft);
  assert.equal(refinePrompt(p.basePlain, p.refineDraft, 'darker, less chorus'), p.refine);
  assert.deepEqual(DRAFT_SCHEMA, p.draftSchema);
  assert.deepEqual(CLAUDE_SCHEMA, p.claudeSchema);
});
