import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { tone } from './helpers/tone.mjs';
import { decodeAudio, measureAudio, parseSection } from '../tools/lib/audio.mjs';

test('a section is parsed from m:ss-m:ss or seconds', () => {
  assert.deepEqual(parseSection('1:30-2:10'), { start: 90, end: 130 });
  assert.deepEqual(parseSection('12-20.5'), { start: 12, end: 20.5 });
  assert.throws(() => parseSection('2:10-1:30'), /^Error: --section must look like 1:30-2:10 with start before end$/);
  assert.throws(() => parseSection('abc'), /^Error: --section must look like 1:30-2:10 with start before end$/);
});

test('a 440 Hz tone measures low-mid energy and a centroid near 440 Hz', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-audio-'));
  const f = measureAudio(decodeAudio(tone(dir, 'a.wav', 'sine=frequency=440', 2)));
  assert.ok(Math.abs(f.durationSec - 2) < 0.05, f.durationSec);
  assert.ok(Math.abs(f.centroidHz - 440) < 60, f.centroidHz);
  assert.equal(Object.entries(f.bandsDb).sort((a, b) => b[1] - a[1])[0][0], 'lowMid 250-800 Hz');
  assert.ok(Math.abs(f.crestDb - 3) < 1, f.crestDb); // a sine wave has a 3 dB crest factor
});

test('a 3 kHz tone measures high-mid energy and a centroid near 3 kHz', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-audio-'));
  const f = measureAudio(decodeAudio(tone(dir, 'b.wav', 'sine=frequency=3000', 2)));
  assert.ok(Math.abs(f.centroidHz - 3000) < 200, f.centroidHz);
  assert.equal(Object.entries(f.bandsDb).sort((a, b) => b[1] - a[1])[0][0], 'highMid 2-5 kHz');
});

test('only the requested section is decoded', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-audio-'));
  const f = measureAudio(decodeAudio(tone(dir, 'c.wav', 'sine=frequency=440', 4), { start: 1, end: 2.5 }));
  assert.ok(Math.abs(f.durationSec - 1.5) < 0.05, f.durationSec);
});

test('silence and undecodable files fail with clear messages', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-audio-'));
  const quiet = tone(dir, 'q.wav', 'anullsrc=r=22050:cl=mono', 1);
  assert.throws(() => measureAudio(decodeAudio(quiet)), /^Error: the selected audio is silent$/);
  assert.throws(() => decodeAudio(join(dir, 'missing.mp3')), /^Error: could not decode missing\.mp3$/);
});
