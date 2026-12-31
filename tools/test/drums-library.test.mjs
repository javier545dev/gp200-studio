// roadmap-songs-live S8d: the drum pattern library (presets/drums/*.json) and its validator (tools/lib/drums.mjs).
// The pattern JSON is the argument set of the gateway's build_drum_pattern plus library metadata; app/Ai mirrors the validator
// (fixtures/ai/drums.json is the shared contract).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { checkDrumPattern, INSTRUMENTS } from '../lib/drums.mjs';
import { accepted, edit, rejected, validPattern as valid } from './helpers/drum-cases.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));
const message = (value) => {
  try {
    checkDrumPattern(value);
  } catch (err) {
    return err.message;
  }
  return assert.fail('expected the validator to throw');
};
const list = INSTRUMENTS.join(', ');

test('a valid pattern is normalized to hits sorted by step and instrument row', () => {
  const got = checkDrumPattern(valid());
  assert.deepEqual(INSTRUMENTS, ['E-Kick', 'Kick', 'Rim / Snare', 'E-Snare', 'Clap', 'Snare', 'Closed Hi-Hat', 'Open Hi-Hat', 'Ride']);
  assert.equal(got.name, 'Rock 8ths');
  assert.equal(got.meter, '4/4');
  assert.equal(got.beats, 4);
  assert.equal(got.unit, 4);
  assert.equal(got.bars, 1);
  assert.equal(got.bpm, 110);
  assert.deepEqual(got.genre, ['rock', 'pop-rock']);
  assert.equal(got.source, 'ai-draft');
  assert.equal(got.stepsPerBar, 16);
  assert.equal(got.steps, 16);
  assert.equal(got.hits.length, 13);
  assert.deepEqual(got.hits.slice(0, 3), [
    { step: 0, instrument: 'Kick', velocity: 100 },
    { step: 0, instrument: 'Closed Hi-Hat', velocity: 100 },
    { step: 2, instrument: 'Closed Hi-Hat', velocity: 100 },
  ]);
  // 2 bytes per hit, 2 per distinct tick after the first, 6 for the tail, end marker and meter word.
  assert.equal(got.bytes, 2 * 13 + 2 * 7 + 6);
});

test('the optional fields may be left out', () => {
  const minimal = { name: 'Min', meter: '4/4', bars: 1, bpm: 100, genre: ['rock'], source: 'user', steps: { Kick: 'x' } };
  const got = checkDrumPattern(minimal);
  assert.equal(got.source, 'user');
  assert.equal(got.hits.length, 1);
});

test('step forms: grid characters, number lists and {step, velocity} lists', () => {
  const got = checkDrumPattern(edit((p) => {
    p.steps = { Kick: 'X..O | -... x...', ' closed hi-hat ': [2, { step: 6, velocity: 127 }, { step: 10 }] };
  }));
  assert.deepEqual(got.hits, [
    { step: 0, instrument: 'Kick', velocity: 127 },
    { step: 2, instrument: 'Closed Hi-Hat', velocity: 100 },
    { step: 3, instrument: 'Kick', velocity: 60 },
    { step: 6, instrument: 'Closed Hi-Hat', velocity: 127 },
    { step: 8, instrument: 'Kick', velocity: 100 },
    { step: 10, instrument: 'Closed Hi-Hat', velocity: 100 },
  ]);
});

test('sixteenths per bar follow the meter and the bars', () => {
  for (const [meter, bars, perBar] of [['3/4', 2, 12], ['6/8', 1, 12], ['12/8', 1, 24], ['12/4', 16, 48], ['1/4', 1, 4]]) {
    const got = checkDrumPattern(edit((p) => { p.meter = meter; p.bars = bars; p.steps = { Kick: 'x' }; }));
    assert.equal(got.stepsPerBar, perBar, meter);
    assert.equal(got.steps, perBar * bars, meter);
  }
  assert.equal(checkDrumPattern(edit((p) => { p.meter = ' 6/8 '; p.steps = { Kick: 'x' }; })).meter, '6/8');
});

for (const [title, value, expected] of rejected) {
  test(`rejects ${title}`, () => {
    assert.equal(message(value), expected);
  });
}

test('the shared contract vectors in fixtures/ai/drums.json cover every rejection above', () => {
  const vectors = JSON.parse(readFileSync(join(root, 'fixtures/ai/drums.json'), 'utf8'));
  const errors = new Set(vectors.filter((v) => !v.expect.ok).map((v) => v.expect.error));
  for (const [, , expected] of rejected) assert.ok(errors.has(expected), `no contract vector for: ${expected}`);
});

/** Every .json under presets/drums (the library and its ai/ drafts). */
const library = (dir = join(root, 'presets/drums')) =>
  readdirSync(dir, { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? library(join(dir, e.name)) : e.name.endsWith('.json') ? [join(dir, e.name)] : []));

test('every pattern of the library validates, with unique names', () => {
  const files = library();
  assert.ok(files.length >= 4, 'the library ships a few starter patterns');
  const names = new Set();
  for (const file of files) {
    const got = checkDrumPattern(JSON.parse(readFileSync(file, 'utf8')));
    assert.ok(!names.has(got.name.toLowerCase()), `duplicate name ${got.name}`);
    names.add(got.name.toLowerCase());
  }
});
