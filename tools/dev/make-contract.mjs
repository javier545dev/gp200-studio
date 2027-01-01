#!/usr/bin/env node
// Regenerate fixtures/ai/*.json, the golden vectors that the JS tools and the C# port must both satisfy.
// Run only when a rule changes on purpose: node tools/dev/make-contract.mjs [songs|drafts|prompts|audio|drums ...]
// (the arguments regenerate only those files, so a rule change in one area does not rewrite the others).
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { buildSong, routingContract } from '../lib/song.mjs';
import { check } from '../lib/draft.mjs';
import { checkDrumPattern } from '../lib/drums.mjs';
import { accepted, rejected, validPattern } from '../test/helpers/drum-cases.mjs';
import { decodeAudio, describeFeatures, measureAudio, parseSection } from '../lib/audio.mjs';
import { basePrompt, CLAUDE_SCHEMA, DRAFT_SCHEMA, refinePrompt, repairPrompt, toDraft } from '../lib/prompt.mjs';

const root = new URL('../../', import.meta.url);
const template = readFileSync(new URL('tools/data/template.prst', root));
const songs = JSON.parse(readFileSync(new URL('presets/songs/the-1975.json', root), 'utf8')).songs;
const base = songs[0];
const clone = (v) => structuredClone(v);
const only = process.argv.slice(2);
if (only.some((name) => !['songs', 'drafts', 'prompts', 'audio', 'drums'].includes(name))) throw new Error('usage: make-contract.mjs [songs|drafts|prompts|audio|drums ...]');
const wanted = (name) => only.length === 0 || only.includes(name);
const outcome = (fn) => {
  try {
    return { ok: true, ...fn() };
  } catch (err) {
    return { ok: false, error: err.message };
  }
};

// 1. Song validation (song spec -> preset bytes + SC10 estimate)
/** Dual Chain of the demo preset (Start 4, Split 6, End 8, blend 50), applied to the Chocolate spec. */
const demoRouting = () => ({ mode: 'dual', pre: ['PRE', 'WAH', 'DST', 'NR'], a: ['AMP', 'CAB'], b: ['MOD', 'DLY'], post: ['EQ', 'RVB', 'VOL'], blend: 50 });
const withRouting = (edit) => { const s = clone(base); s.routing = demoRouting(); edit?.(s); return s; };
const routingCases = [
  ['routing demo equivalent', withRouting()],
  ['routing blend align inverted', withRouting((s) => Object.assign(s.routing, { blend: 33.5, align: -7, inverted: true }))],
  ['routing defaults and pan', withRouting((s) => { delete s.routing.blend; s.routing.pan = { a: -40, b: 100 }; })],
  ['routing empty pre and reordered paths', withRouting((s) => { s.routing = { mode: 'dual', pre: [], a: ['RVB', 'AMP'], b: ['DLY'], post: ['PRE', 'WAH', 'DST', 'NR', 'CAB', 'EQ', 'MOD', 'VOL'] }; })],
  ['routing scene blend align inverted', withRouting((s) => { s.scenes.B.changes.routing = { blend: 80, align: 3, inverted: true }; })],
  ['routing scene only routing', withRouting((s) => { s.scenes = { A: { label: 'Wet', changes: { routing: { blend: 100 } } } }; })],
  ['routing not an object', withRouting((s) => { s.routing = 'dual'; })],
  ['routing null', withRouting((s) => { s.routing = null; })],
  ['routing array', withRouting((s) => { s.routing = []; })],
  ['routing unknown field', withRouting((s) => { s.routing.volume = 1; })],
  ['routing no mode', withRouting((s) => { delete s.routing.mode; })],
  ['routing unknown mode', withRouting((s) => { s.routing.mode = 'parallel'; })],
  ['routing missing list', withRouting((s) => { delete s.routing.pre; })],
  ['routing list not an array', withRouting((s) => { s.routing.b = 'MOD'; })],
  ['routing unknown block', withRouting((s) => { s.routing.a = ['AMP', 'XYZ']; })],
  ['routing block not text', withRouting((s) => { s.routing.post = ['EQ', 7, 'VOL']; })],
  ['routing block twice in a list', withRouting((s) => { s.routing.a = ['AMP', 'CAB', 'AMP']; })],
  ['routing block in two lists', withRouting((s) => { s.routing.b = ['MOD', 'DLY', 'AMP']; })],
  ['routing block missing', withRouting((s) => { s.routing.post = ['EQ', 'RVB']; })],
  ['routing empty a', withRouting((s) => { s.routing.pre.push('AMP', 'CAB'); s.routing.a = []; })],
  ['routing empty b', withRouting((s) => { s.routing.post.push('MOD', 'DLY'); s.routing.b = []; })],
  ['routing blend text', withRouting((s) => { s.routing.blend = '50'; })],
  ['routing blend 101', withRouting((s) => { s.routing.blend = 101; })],
  ['routing blend -1', withRouting((s) => { s.routing.blend = -1; })],
  ['routing align text', withRouting((s) => { s.routing.align = 'x'; })],
  ['routing align fraction', withRouting((s) => { s.routing.align = 1.5; })],
  ['routing align 33', withRouting((s) => { s.routing.align = 33; })],
  ['routing align -33', withRouting((s) => { s.routing.align = -33; })],
  ['routing inverted text', withRouting((s) => { s.routing.inverted = 'yes'; })],
  ['routing pan not an object', withRouting((s) => { s.routing.pan = 10; })],
  ['routing pan unknown field', withRouting((s) => { s.routing.pan = { a: 0, b: 0, c: 1 }; })],
  ['routing pan without b', withRouting((s) => { s.routing.pan = { a: 0 }; })],
  ['routing pan text', withRouting((s) => { s.routing.pan = { a: 'left', b: 0 }; })],
  ['routing pan fraction', withRouting((s) => { s.routing.pan = { a: 0, b: 0.5 }; })],
  ['routing pan 101', withRouting((s) => { s.routing.pan = { a: 101, b: 0 }; })],
  ['routing pan -101', withRouting((s) => { s.routing.pan = { a: 0, b: -101 }; })],
  ['routing scene topology a', withRouting((s) => { s.scenes.A.changes.routing = { a: ['AMP'] }; })],
  ['routing scene topology mode', withRouting((s) => { s.scenes.A.changes.routing = { mode: 'dual' }; })],
  ['routing scene pan', withRouting((s) => { s.scenes.A.changes.routing = { pan: { a: 0, b: 0 } }; })],
  ['routing scene unknown field', withRouting((s) => { s.scenes.A.changes.routing = { volume: 1 }; })],
  ['routing scene empty', withRouting((s) => { s.scenes.A.changes.routing = {}; })],
  ['routing scene not an object', withRouting((s) => { s.scenes.A.changes.routing = 'blend'; })],
  ['routing scene blend range', withRouting((s) => { s.scenes.A.changes.routing = { blend: 101 }; })],
  ['routing scene align range', withRouting((s) => { s.scenes.A.changes.routing = { align: -40 }; })],
  ['routing scene inverted type', withRouting((s) => { s.scenes.A.changes.routing = { inverted: 1 }; })],
  ['routing scene without Dual Chain', (() => { const s = clone(base); s.scenes.A.changes.routing = { blend: 10 }; return s; })()],
];
const songCases = [
  ...songs.map((s) => ['the-1975 ' + s.file, s]),
  ['unknown param', (() => { const s = clone(base); s.blocks.AMP.params.Bogus = 1; return s; })()],
  ['value out of range', (() => { const s = clone(base); s.blocks.AMP.params.Gain = 150; return s; })()],
  ['on not boolean', (() => { const s = clone(base); s.blocks.AMP.on = 'false'; return s; })()],
  ['unknown effect', (() => { const s = clone(base); s.blocks.DST.effect = 'Nope'; return s; })()],
  ['name too long', (() => { const s = clone(base); s.name = 'X'.repeat(17); return s; })()],
  ['scene unknown block', (() => { const s = clone(base); s.scenes.A.changes = { XYZ: { on: true } }; return s; })()],
  ['scene empty', (() => { const s = clone(base); s.scenes.B.changes = {}; return s; })()],
  ['scene id I', (() => { const s = clone(base); s.scenes.I = clone(s.scenes.A); return s; })()],
  ['three scenes padded with BASE', (() => { const s = clone(base); delete s.scenes.D; return s; })()],
  ['scenes E-H not estimated', (() => { const s = clone(base); s.scenes = { E: clone(base.scenes.A) }; return s; })()],
  ['drums by name', (() => { const s = clone(base); s.drums = { pattern: 'Pop 1', bpm: 96 }; return s; })()],
  ['drums by number, song bpm', (() => { const s = clone(base); s.drums = { pattern: 100 }; return s; })()],
  ['drums name ignores case and spaces', (() => { const s = clone(base); s.drums = { pattern: '  shuffle 3/4 ', bpm: 250 }; return s; })()],
  ['drums not an object', (() => { const s = clone(base); s.drums = 'Pop 1'; return s; })()],
  ['drums without pattern', (() => { const s = clone(base); s.drums = { bpm: 100 }; return s; })()],
  ['drums unknown field', (() => { const s = clone(base); s.drums = { pattern: 1, volume: 5 }; return s; })()],
  ['drums unknown pattern name', (() => { const s = clone(base); s.drums = { pattern: 'Polka Metal' }; return s; })()],
  ['drums pattern 0', (() => { const s = clone(base); s.drums = { pattern: 0 }; return s; })()],
  ['drums pattern 101', (() => { const s = clone(base); s.drums = { pattern: 101 }; return s; })()],
  ['drums pattern fraction', (() => { const s = clone(base); s.drums = { pattern: 2.5 }; return s; })()],
  ['drums pattern boolean', (() => { const s = clone(base); s.drums = { pattern: true }; return s; })()],
  ['drums bpm 39', (() => { const s = clone(base); s.drums = { pattern: 1, bpm: 39 }; return s; })()],
  ['drums bpm 251', (() => { const s = clone(base); s.drums = { pattern: 1, bpm: 251 }; return s; })()],
  ['drums bpm fraction', (() => { const s = clone(base); s.drums = { pattern: 1, bpm: 100.5 }; return s; })()],
  ['drums bpm text', (() => { const s = clone(base); s.drums = { pattern: 1, bpm: '100' }; return s; })()],
  ['drums without bpm and song without bpm', (() => { const s = clone(base); delete s.bpm; s.drums = { pattern: 1 }; return s; })()],
  ['drums inherit an out of range song bpm', (() => { const s = clone(base); s.bpm = 30; s.drums = { pattern: 1 }; return s; })()],
  ...routingCases,
  ['dense scenes exceed SC10', (() => {
    const s = clone(base);
    ['A', 'B', 'C', 'D'].forEach((id, k) => {
      s.scenes[id] = { label: id, changes: { AMP: { params: { Gain: 40.3 + k, Bass: 40.3 + k, Middle: 55.3 + k, Treble: 65.3 + k } }, DLY: { params: { Mix: 15.3 + k, Time: 150.3 + k, Feedback: 15.3 + k } }, RVB: { params: { Mix: 20.3 + k, Decay: 35.3 + k } }, MOD: { params: { Depth: 45.3 + k, Rate: 0.83 + k / 10 } }, PRE: { params: { Sustain: 45.3 + k, Volume: 55.3 + k } }, DST: { params: { Gain: 30.3 + k, Tone: 60.3 + k, Volume: 60.3 + k } }, VOL: { params: { Volume: 85.3 + k } } } };
    });
    return s;
  })()],
];
const songVectors = songCases.map(([name, song]) => ({
  name,
  song,
  expect: outcome(() => {
    const { buf, sceneBytes, drums, routing } = buildSong(song, { template, author: 'gp200-presets' });
    return { prstBase64: buf.toString('base64'), sceneBytes, ...(drums ? { drums } : {}), ...(routing ? { routing: routingContract(routing) } : {}) };
  }),
}));

// 2. AI draft conversion (model answer text -> song) and its rejections
const params = (p = {}) => Object.entries(p).map(([name, value]) => ({ name, value }));
const draftOf = (song) => ({
  file: song.file, name: song.name, song: song.song, album: song.album, bpm: song.bpm, guitar: song.guitar, notes: 'n',
  blocks: Object.fromEntries(Object.entries(song.blocks).map(([m, b]) => [m, { effect: b.effect, on: b.on, params: params(b.params) }])),
  scenes: Object.entries(song.scenes).map(([id, s]) => ({ id, label: s.label, changes: Object.entries(s.changes).map(([block, c]) => ({ block, on: c.on ?? null, params: params(c.params) })) })),
});
const draft = draftOf(base);
/** The draft shape of the demo Dual Chain (every field present, pan null). */
const dualDraftRouting = () => ({ ...demoRouting(), blend: 50, align: 0, inverted: false, pan: null });
const mut = (f) => { const d = clone(draft); f(d); return JSON.stringify(d); };
const draftCases = [
  ['valid', JSON.stringify(draft)],
  ['valid inside prose and fences', `Here:\n\`\`\`json\n${JSON.stringify(draft)}\n\`\`\``],
  ['file with a path', mut((d) => { d.file = '../../evil'; })],
  ['file with a trailing newline', mut((d) => { d.file = 'abc\n'; })],
  ['no JSON', 'sorry, I cannot'],
  ['broken JSON', '{"file": '],
  ['scene E', mut((d) => { d.scenes[0].id = 'E'; })],
  ['duplicate scene', mut((d) => { d.scenes[1].id = 'A'; })],
  ['unknown block', mut((d) => { d.blocks.XYZ = d.blocks.AMP; })],
  ['__proto__ param', mut((d) => { d.blocks.AMP.params.push({ name: '__proto__', value: 5 }); })],
  ['bpm out of range', mut((d) => { d.bpm = 5; })],
  ['name not text', mut((d) => { d.name = 7; })],
  ['invalid param value', mut((d) => { d.blocks.AMP.params.find((p) => p.name === 'Gain').value = 150; })],
  // Dual Chain `routing` (S4): optional, null = single chain; the same rules and texts as a song spec's routing.
  ['routing null', mut((d) => { d.routing = null; })],
  ['routing dual', mut((d) => { d.routing = dualDraftRouting(); })],
  ['routing dual with pan', mut((d) => { d.routing = { ...dualDraftRouting(), blend: 70, align: -4, inverted: true, pan: { a: -40, b: 40 } }; })],
  ['routing nulls are left out', mut((d) => { d.routing = { ...dualDraftRouting(), pan: null, blend: null, align: null, inverted: null }; })],
  ['routing unknown block', mut((d) => { d.routing = { ...dualDraftRouting(), a: ['AMP', 'XYZ'] }; })],
  ['routing block listed twice', mut((d) => { d.routing = { ...dualDraftRouting(), b: ['MOD', 'DLY', 'AMP'] }; })],
  ['routing block missing', mut((d) => { d.routing = { ...dualDraftRouting(), post: ['EQ', 'RVB'] }; })],
  ['routing empty path', mut((d) => { d.routing = { ...dualDraftRouting(), a: [], pre: ['PRE', 'WAH', 'DST', 'NR', 'AMP', 'CAB'] }; })],
  ['routing blend out of range', mut((d) => { d.routing = { ...dualDraftRouting(), blend: 101 }; })],
  ['routing pan out of range', mut((d) => { d.routing = { ...dualDraftRouting(), pan: { a: 101, b: 0 } }; })],
  ['routing wrong mode', mut((d) => { d.routing = { ...dualDraftRouting(), mode: 'triple' }; })],
  ['routing not an object', mut((d) => { d.routing = 'dual'; })],
  ['routing with an unknown field', mut((d) => { d.routing = { ...dualDraftRouting(), width: 3 }; })],
];
const draftVectors = draftCases.map(([name, text]) => ({
  name,
  text,
  expect: outcome(() => ({ song: check(text, template) })),
}));

// 3. Audio measurement of synthetic tones (tolerances: dB +-0.3, centroid +-3%, duration +-0.02 s)
const dir = wanted('audio') ? mkdtempSync(join(tmpdir(), 'gp200-contract-')) : null;
const audioCases = [
  ['sine 440', 'sine=frequency=440', 2, null],
  ['sine 3000', 'sine=frequency=3000', 2, null],
  ['sine 440 + 3000', 'sine=frequency=440:d=3[a];sine=frequency=3000:d=3[b];[a][b]amix', 3, null],
  ['section 1-2.5 of 4 s', 'sine=frequency=1000', 4, '1-2.5'],
];
const audioVectors = !wanted('audio') ? [] : audioCases.map(([name, source, seconds, section]) => {
  const file = join(dir, `${name.replace(/\W+/g, '-')}.wav`);
  const graph = source.includes(';') ? ['-filter_complex', source] : ['-f', 'lavfi', '-i', `${source}:d=${seconds}`];
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', ...graph, '-ac', '1', file]);
  if (r.status !== 0) throw new Error(String(r.stderr));
  return { name, ffmpeg: graph, seconds, section, expect: measureAudio(decodeAudio(file, section ? parseSection(section) : null)) };
});

// 4. Prompts and schemas sent to the models
const request = 'Chocolate - The 1975';
const features = { durationSec: 1.5, rmsDb: -3, peakDb: 0, crestDb: 3, centroidHz: 1000, bandsDb: { 'low 80-250 Hz': -40.2, 'lowMid 250-800 Hz': -20.5, 'mid 800 Hz-2 kHz': -0.1, 'highMid 2-5 kHz': -30, 'high 5-10 kHz': -55.3 } };
const plain = basePrompt(request, false, null);
const dualRefineSong = withRouting((s) => { s.routing.pan = { a: -30, b: 30 }; s.scenes.B ??= { label: 'B', changes: {} }; s.scenes.B.changes.routing = { blend: 80 }; });
const prompts = {
  request,
  features,
  basePlain: plain,
  baseMeasured: basePrompt(request, true, describeFeatures(features, '0:01-0:02')),
  baseYoutubeSection: basePrompt(request, true, 'Focus on 1:00-1:30 of the video.'),
  repair: repairPrompt(plain, 'PREVIOUS ANSWER', 'AMP J-120 CL: Gain=150 outside 0..100'),
  refineDraft: toDraft(base, 'Bright clean amp.'),
  refine: refinePrompt(plain, toDraft(base, 'Bright clean amp.'), 'darker, less chorus'),
  // A Dual Chain song back in the draft shape (defaults filled, pan set, a scene's routing change left out), so a refine keeps the routing.
  refineDual: { song: dualRefineSong, draft: toDraft(dualRefineSong, 'Wide stereo.'), prompt: refinePrompt(plain, toDraft(dualRefineSong, 'Wide stereo.'), 'narrower') },
  draftSchema: DRAFT_SCHEMA,
  claudeSchema: CLAUDE_SCHEMA,
};

// 5. Drum pattern library validation (library pattern JSON -> normalized pattern, or the exact error)
const drumCases = [['base pattern', validPattern()], ...accepted, ...rejected.map(([title, value]) => [title, value])];
const drumVectors = drumCases.map(([name, pattern]) => ({
  name,
  pattern,
  expect: outcome(() => ({ pattern: checkDrumPattern(pattern) })),
}));

const write = (name, data) => writeFileSync(new URL(`fixtures/ai/${name}`, root), `${JSON.stringify(data, null, 2)}\n`);
if (wanted('songs')) write('songs.json', songVectors);
if (wanted('drafts')) write('drafts.json', draftVectors);
if (wanted('prompts')) write('prompts.json', prompts);
if (wanted('drums')) write('drums.json', drumVectors);
if (wanted('audio')) write('audio.json', { tolerance: { db: 0.3, centroidRatio: 0.03, durationSec: 0.02 }, cases: audioVectors });
console.log(`songs ${songVectors.length}, drafts ${draftVectors.length}, audio ${audioVectors.length}, drums ${drumVectors.length}`);
