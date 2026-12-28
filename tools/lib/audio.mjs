// Measure a guitar recording with code (ffmpeg decode + FFT), so any model gets numbers instead of guessing by ear.
import { spawnSync } from 'node:child_process';
import { basename } from 'node:path';

export const RATE = 22050;
const FRAME = 2048;
const HOP = 1024;
const MAX_FRAMES = 1500;
const SILENCE_DB = -60;
export const BANDS = [
  ['low 80-250 Hz', 80, 250],
  ['lowMid 250-800 Hz', 250, 800],
  ['mid 800 Hz-2 kHz', 800, 2000],
  ['highMid 2-5 kHz', 2000, 5000],
  ['high 5-10 kHz', 5000, 10000],
];

/** "1:30-2:10" or "90-130" -> { start, end } in seconds. */
export function parseSection(text) {
  const time = (t) => {
    const m = /^(?:(\d+):)?(\d+(?:\.\d+)?)$/.exec(t.trim());
    return m ? Number(m[1] ?? 0) * 60 + Number(m[2]) : NaN;
  };
  const [a, b, extra] = String(text).split('-');
  const start = time(a ?? '');
  const end = time(b ?? '');
  if (extra !== undefined || !(start >= 0) || !(end > start)) throw new Error('--section must look like 1:30-2:10 with start before end');
  return { start, end };
}

function ffmpeg(path, section, format) {
  const args = ['-v', 'error', '-nostdin'];
  if (section) args.push('-ss', String(section.start), '-to', String(section.end));
  args.push('-i', path, '-vn', '-ac', '1', '-ar', String(RATE), '-f', format, '-');
  const r = spawnSync('ffmpeg', args, { maxBuffer: 1024 * 1024 * 1024 });
  if (r.error?.code === 'ENOENT') throw new Error('ffmpeg is required to read audio (brew install ffmpeg)');
  if (r.status !== 0 || r.stdout.length === 0) throw new Error(`could not decode ${basename(path)}`);
  return r.stdout;
}

/** Decode a file (or a section of it) to mono float samples at RATE. */
export function decodeAudio(path, section = null) {
  const raw = ffmpeg(path, section, 'f32le');
  return new Float32Array(raw.buffer, raw.byteOffset, Math.floor(raw.length / 4));
}

/** The same section as a mono 16-bit WAV, for models that listen to audio. */
export function sectionWav(path, section = null) {
  return ffmpeg(path, section, 'wav');
}

function fft(re, im) {
  const n = re.length;
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) {
      [re[i], re[j]] = [re[j], re[i]];
      [im[i], im[j]] = [im[j], im[i]];
    }
  }
  for (let len = 2; len <= n; len <<= 1) {
    const ang = (-2 * Math.PI) / len;
    for (let i = 0; i < n; i += len) {
      for (let k = 0; k < len / 2; k++) {
        const wr = Math.cos(ang * k);
        const wi = Math.sin(ang * k);
        const ar = re[i + k + len / 2] * wr - im[i + k + len / 2] * wi;
        const ai = re[i + k + len / 2] * wi + im[i + k + len / 2] * wr;
        re[i + k + len / 2] = re[i + k] - ar;
        im[i + k + len / 2] = im[i + k] - ai;
        re[i + k] += ar;
        im[i + k] += ai;
      }
    }
  }
}

const db = (power) => 10 * Math.log10(Math.max(power, 1e-20));
const round1 = (v) => Math.round(v * 10) / 10;

/**
 * Level, crest factor and spectral balance of a recording:
 * - rmsDb / peakDb in dBFS; crestDb = peak - RMS (low values mean compression or heavy distortion);
 * - centroidHz: brightness; bandsDb: energy per band relative to the total of the five bands.
 */
export function measureAudio(samples, rate = RATE) {
  let sum = 0;
  let peak = 0;
  for (const s of samples) {
    sum += s * s;
    peak = Math.max(peak, Math.abs(s));
  }
  const rmsDb = db(sum / Math.max(samples.length, 1));
  if (samples.length < FRAME || rmsDb < SILENCE_DB) throw new Error('the selected audio is silent');

  const spectrum = new Float64Array(FRAME / 2);
  const window = Float64Array.from({ length: FRAME }, (_, i) => 0.5 - 0.5 * Math.cos((2 * Math.PI * i) / (FRAME - 1)));
  const frames = Math.floor((samples.length - FRAME) / HOP) + 1;
  const step = Math.max(1, Math.ceil(frames / MAX_FRAMES));
  for (let f = 0; f < frames; f += step) {
    const re = new Float64Array(FRAME);
    const im = new Float64Array(FRAME);
    for (let i = 0; i < FRAME; i++) re[i] = samples[f * HOP + i] * window[i];
    fft(re, im);
    for (let k = 0; k < FRAME / 2; k++) spectrum[k] += re[k] * re[k] + im[k] * im[k];
  }
  const hz = (k) => (k * rate) / FRAME;
  let weighted = 0;
  let total = 0;
  for (let k = 1; k < spectrum.length; k++) {
    weighted += hz(k) * spectrum[k];
    total += spectrum[k];
  }
  const energy = BANDS.map(([, lo, hi]) => {
    let e = 0;
    for (let k = 1; k < spectrum.length; k++) if (hz(k) >= lo && hz(k) < hi) e += spectrum[k];
    return e;
  });
  const bandTotal = energy.reduce((a, b) => a + b, 0);
  return {
    durationSec: round1(samples.length / rate * 100) / 100,
    rmsDb: round1(rmsDb),
    peakDb: round1(db(peak * peak)),
    crestDb: round1(db(peak * peak) - rmsDb),
    centroidHz: Math.round(weighted / total),
    bandsDb: Object.fromEntries(BANDS.map(([name], i) => [name, round1(db(energy[i]) - db(bandTotal))])),
  };
}

/** Text block for the prompt: the numbers plus how to read them. */
export function describeFeatures(f, section) {
  return [
    `Measured from the recording by code${section ? ` (section ${section})` : ''}, not by listening:`,
    `- duration: ${f.durationSec} s; level: ${f.rmsDb} dBFS RMS, peak ${f.peakDb} dBFS; crest factor: ${f.crestDb} dB`,
    `- spectral centroid: ${f.centroidHz} Hz`,
    `- band balance (dB relative to the 80 Hz-10 kHz total): ${Object.entries(f.bandsDb).map(([k, v]) => `${k} ${v}`).join(', ')}`,
    'How to read it: a crest factor under about 10 dB points to heavy compression or distortion, 15 dB or more to a clean, dynamic part;',
    'a centroid under about 1.2 kHz is dark, over about 2.5 kHz bright; use the band balance to set the amp and EQ tone controls.',
    'It is a full-mix measurement unless the recording is an isolated guitar: bass, drums and vocals also move these numbers.',
  ].join('\n');
}
