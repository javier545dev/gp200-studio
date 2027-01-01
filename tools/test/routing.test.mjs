// odd/tasks/dual-chain-songs.md T2 (S1-S3): the optional song `routing` block (Dual Chain).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildSong } from '../lib/song.mjs';
import { decodeRouting } from '../lib/prst.mjs';
import { songSceneSize } from '../lib/scenes.mjs';

const template = readFileSync(new URL('../data/template.prst', import.meta.url));
const demo = readFileSync(new URL('../../presets/the-1975/13-Dual-Chain-Demo.prst', import.meta.url));
const songs = JSON.parse(readFileSync(new URL('../../presets/songs/the-1975.json', import.meta.url), 'utf8')).songs;
const importer = fileURLToPath(new URL('../import.mjs', import.meta.url));
const builder = fileURLToPath(new URL('../build.mjs', import.meta.url));

const VOL_WORDS = 0xa0 + 10 * 72 + 12;
const clone = (v) => structuredClone(v);
/** The demo's routing: Start 4, Split 6, End 8, blend 50. */
const demoRouting = () => ({ mode: 'dual', pre: ['PRE', 'WAH', 'DST', 'NR'], a: ['AMP', 'CAB'], b: ['MOD', 'DLY'], post: ['EQ', 'RVB', 'VOL'], blend: 50 });
const dual = (edit) => {
  const song = clone(songs[0]);
  song.routing = demoRouting();
  edit?.(song);
  return song;
};
const build = (song) => buildSong(song, { template, author: 'gp200-presets' });
const message = (song) => {
  try {
    build(song);
  } catch (err) {
    return err.message;
  }
  return null;
};
const fixChecksum = (buf) => {
  let sum = 0;
  for (let i = 0; i < 0x4c6; i++) sum += buf[i];
  buf.writeUInt16BE(sum & 0xffff, 0x4c6);
  return buf;
};

test('a spec equivalent to 13-Dual-Chain-Demo reproduces its routing area, mode, send/return and VOL words 13/14', () => {
  const { buf } = build(dual());
  assert.deepEqual(buf.subarray(0x94, 0x9f), demo.subarray(0x94, 0x9f));
  assert.equal(buf[0x42], 0x86);
  assert.equal(buf[0x42], demo[0x42]);
  assert.equal(buf[0x92], 4);
  assert.equal(buf[0x93], 8);
  assert.equal(buf[0x92], demo[0x92]);
  assert.equal(buf[0x93], demo[0x93]);
  assert.equal(buf.readUInt32LE(VOL_WORDS + 13 * 4), 0x43486420);
  assert.equal(buf.readUInt32LE(VOL_WORDS + 13 * 4), demo.readUInt32LE(VOL_WORDS + 13 * 4));
  assert.equal(buf.readUInt32LE(VOL_WORDS + 14 * 4), demo.readUInt32LE(VOL_WORDS + 14 * 4));
  let sum = 0;
  for (let i = 0; i < 0x4c6; i++) sum += buf[i];
  assert.equal(buf.readUInt16BE(0x4c6), sum & 0xffff);
});

test('a song without routing keeps the identity chain, mode 0 and zero VOL words 13/14', () => {
  const { buf, routing } = build(clone(songs[0]));
  assert.equal(routing, null);
  assert.deepEqual([...buf.subarray(0x94, 0x9f)], [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
  assert.equal(buf[0x42], 0);
  assert.equal(buf.readUInt32LE(VOL_WORDS + 13 * 4), 0);
  assert.equal(buf.readUInt32LE(VOL_WORDS + 14 * 4), 0);
});

test('blend, align and inverted go into the packed CHAIN word and the BLEND float', () => {
  const { buf, routing } = build(dual((s) => Object.assign(s.routing, { blend: 33.5, align: -7, inverted: true })));
  assert.equal(buf.readUInt32LE(VOL_WORDS + 13 * 4), (0x43400000 | (8 << 16) | (6 << 12) | (4 << 8) | 128 | (-7 + 32)) >>> 0);
  assert.equal(buf.readFloatLE(VOL_WORDS + 14 * 4), 33.5);
  assert.equal(routing.align, -7);
  assert.equal(routing.inverted, true);
});

test('defaults are blend 50, align 0, not inverted; pan is carried but never written to the preset', () => {
  const song = dual((s) => { delete s.routing.blend; s.routing.pan = { a: -40, b: 100 }; });
  const { buf, routing } = build(song);
  assert.deepEqual([routing.blend, routing.align, routing.inverted, routing.pan], [50, 0, false, { a: -40, b: 100 }]);
  assert.equal(buf.readUInt32LE(VOL_WORDS + 13 * 4), 0x43486420);
  assert.deepEqual(buf, build(dual()).buf);
});

test('the chain permutation is pre ++ a ++ b ++ post and the decoder reads the same boundaries', () => {
  const song = dual((s) => { s.routing = { mode: 'dual', pre: [], a: ['RVB', 'AMP'], b: ['DLY'], post: ['PRE', 'WAH', 'DST', 'NR', 'CAB', 'EQ', 'MOD', 'VOL'] }; });
  const { buf } = build(song);
  assert.deepEqual([...buf.subarray(0x94, 0x9f)], [9, 3, 8, 0, 1, 2, 4, 5, 6, 7, 10]);
  assert.equal(buf[0x42], 0x82);
  assert.deepEqual([buf[0x92], buf[0x93]], [0, 3]);
  const decoded = decodeRouting(buf);
  assert.deepEqual([decoded.start, decoded.split, decoded.end], [0, 2, 3]);
});

const SHAPE = 'routing: expected { mode, pre, a, b, post, blend, align, inverted, pan }';
const errors = [
  ['not an object', (s) => { s.routing = 'dual'; }, SHAPE],
  ['null', (s) => { s.routing = null; }, SHAPE],
  ['an array', (s) => { s.routing = []; }, SHAPE],
  ['unknown field', (s) => { s.routing.volume = 1; }, 'routing: unknown field "volume"'],
  ['no mode', (s) => { delete s.routing.mode; }, 'routing: mode is required ("dual")'],
  ['unknown mode', (s) => { s.routing.mode = 'parallel'; }, 'routing: unknown mode "parallel" (only "dual" is supported)'],
  ['missing list', (s) => { delete s.routing.pre; }, 'routing: pre must be a list of blocks'],
  ['list not an array', (s) => { s.routing.b = 'MOD'; }, 'routing: b must be a list of blocks'],
  ['unknown block', (s) => { s.routing.a = ['AMP', 'XYZ']; }, 'routing: a: unknown block "XYZ"'],
  ['block not text', (s) => { s.routing.post = ['EQ', 7, 'VOL']; }, 'routing: post: unknown block "7"'],
  ['block twice in a list', (s) => { s.routing.a = ['AMP', 'CAB', 'AMP']; }, 'routing: block AMP is listed more than once'],
  ['block in two lists', (s) => { s.routing.b = ['MOD', 'DLY', 'AMP']; }, 'routing: block AMP is listed more than once'],
  ['block missing', (s) => { s.routing.post = ['EQ', 'RVB']; }, 'routing: block VOL is missing (pre, a, b and post must list the 11 blocks exactly once)'],
  ['empty a', (s) => { s.routing.pre.push('AMP', 'CAB'); s.routing.a = []; }, 'routing: a needs at least one block'],
  ['empty b', (s) => { s.routing.post.push('MOD', 'DLY'); s.routing.b = []; }, 'routing: b needs at least one block'],
  ['blend text', (s) => { s.routing.blend = '50'; }, 'routing: blend must be a number'],
  ['blend 101', (s) => { s.routing.blend = 101; }, 'routing: blend 101 outside 0..100'],
  ['blend -1', (s) => { s.routing.blend = -1; }, 'routing: blend -1 outside 0..100'],
  ['align text', (s) => { s.routing.align = 'x'; }, 'routing: align must be a number'],
  ['align fraction', (s) => { s.routing.align = 1.5; }, 'routing: align must be a whole number -32..32'],
  ['align 33', (s) => { s.routing.align = 33; }, 'routing: align 33 outside -32..32'],
  ['align -33', (s) => { s.routing.align = -33; }, 'routing: align -33 outside -32..32'],
  ['inverted text', (s) => { s.routing.inverted = 'yes'; }, 'routing: inverted must be true or false'],
  ['pan not an object', (s) => { s.routing.pan = 10; }, 'routing: pan must be { a, b }'],
  ['pan unknown field', (s) => { s.routing.pan = { a: 0, b: 0, c: 1 }; }, 'routing: pan: unknown field "c"'],
  ['pan without b', (s) => { s.routing.pan = { a: 0 }; }, 'routing: pan.b is required (-100..100)'],
  ['pan text', (s) => { s.routing.pan = { a: 'left', b: 0 }; }, 'routing: pan.a must be a number'],
  ['pan fraction', (s) => { s.routing.pan = { a: 0, b: 0.5 }; }, 'routing: pan.b must be a whole number -100..100'],
  ['pan 101', (s) => { s.routing.pan = { a: 101, b: 0 }; }, 'routing: pan.a 101 outside -100..100'],
  ['pan -101', (s) => { s.routing.pan = { a: 0, b: -101 }; }, 'routing: pan.b -101 outside -100..100'],
];
for (const [name, edit, expected] of errors) {
  test(`routing rejected: ${name}`, () => {
    assert.equal(message(dual(edit)), expected);
  });
}

test('scenes may change blend, align and inverted; they land in the SC10 estimate', () => {
  const plain = songSceneSize(dual());
  const song = dual((s) => { s.scenes.B.changes.routing = { blend: 80, align: 3, inverted: true }; });
  assert.equal(message(song), null);
  assert.ok(songSceneSize(song) > plain);
  assert.equal(message(dual((s) => { s.scenes = { A: { label: 'Wet', changes: { routing: { blend: 100 } } } }; })), null);
});

const TOPOLOGY = 'scenes may only change blend, align and inverted';
const sceneErrors = [
  ['topology pre', { pre: ['PRE'] }, `scene A: routing: "pre" changes the Dual Chain topology; ${TOPOLOGY}`],
  ['topology a', { a: ['AMP'] }, `scene A: routing: "a" changes the Dual Chain topology; ${TOPOLOGY}`],
  ['topology mode', { mode: 'dual' }, `scene A: routing: "mode" changes the Dual Chain topology; ${TOPOLOGY}`],
  ['pan', { pan: { a: 0, b: 0 } }, 'scene A: routing: "pan" is live only, not a scene value'],
  ['unknown field', { volume: 1 }, 'scene A: routing: unknown field "volume"'],
  ['empty', {}, 'scene A: routing: no changes'],
  ['not an object', 'blend', 'scene A: routing: expected { blend, align, inverted }'],
  ['blend range', { blend: 101 }, 'scene A: routing: blend 101 outside 0..100'],
  ['align range', { align: -40 }, 'scene A: routing: align -40 outside -32..32'],
  ['inverted type', { inverted: 1 }, 'scene A: routing: inverted must be true or false'],
];
for (const [name, routing, expected] of sceneErrors) {
  test(`scene routing rejected: ${name}`, () => {
    assert.equal(message(dual((s) => { s.scenes.A.changes.routing = routing; })), expected);
  });
}

test('a scene cannot change routing in a song without Dual Chain', () => {
  const song = clone(songs[0]);
  song.scenes.A.changes.routing = { blend: 10 };
  assert.equal(message(song), 'scene A: routing: the song has no Dual Chain routing');
});

test('import decodes the routing back and the rebuilt preset is byte-identical except 0x9F', () => {
  const song = dual((s) => { Object.assign(s.routing, { blend: 72.5, align: -3, inverted: true }); s.routing.pan = { a: 10, b: -10 }; });
  delete song.scenes;
  const { buf } = build(song);
  const dir = mkdtempSync(join(tmpdir(), 'gp200-routing-'));
  const file = join(dir, 'dual.prst');
  writeFileSync(file, buf);
  const res = spawnSync(process.execPath, [importer, file], { encoding: 'utf8' });
  assert.equal(res.status, 0, res.stderr);
  const imported = JSON.parse(res.stdout).songs[0];
  assert.deepEqual(imported.routing, { mode: 'dual', pre: ['PRE', 'WAH', 'DST', 'NR'], a: ['AMP', 'CAB'], b: ['MOD', 'DLY'], post: ['EQ', 'RVB', 'VOL'], blend: 72.5, align: -3, inverted: true });
  const again = build({ ...imported, name: song.name });
  const left = Buffer.from(buf);
  const right = Buffer.from(again.buf);
  left[0x9f] = right[0x9f] = 0;
  assert.deepEqual(fixChecksum(right), fixChecksum(left));
});

test('import of the real demo gives the routing of the demo; a single chain preset has no routing', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-routing-'));
  const demoFile = join(dir, 'demo.prst');
  writeFileSync(demoFile, demo);
  const res = spawnSync(process.execPath, [importer, demoFile], { encoding: 'utf8' });
  assert.equal(res.status, 0, res.stderr);
  assert.deepEqual(JSON.parse(res.stdout).songs[0].routing, { ...demoRouting(), align: 0, inverted: false });
  const single = join(dir, 'single.prst');
  writeFileSync(single, build(clone(songs[0])).buf);
  const plain = spawnSync(process.execPath, [importer, single], { encoding: 'utf8' });
  assert.equal(plain.status, 0, plain.stderr);
  assert.equal('routing' in JSON.parse(plain.stdout).songs[0], false);
});

test('import refuses a routing it cannot represent: unknown mode, bytes that disagree with the CHAIN word, a broken chain', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-routing-'));
  const run = (name, edit) => {
    const copy = Buffer.from(demo);
    edit(copy);
    writeFileSync(join(dir, name), fixChecksum(copy));
    return spawnSync(process.execPath, [importer, join(dir, name)], { encoding: 'utf8' });
  };
  const mode = run('mode.prst', (b) => { b[0x42] = 0x93; });
  assert.equal(mode.status, 1);
  assert.equal(mode.stdout, '');
  assert.match(mode.stderr, /mode\.prst: routing: mode 0x93 is not supported/);
  const word = run('word.prst', (b) => { b[0x93] = 9; });
  assert.equal(word.status, 1);
  assert.match(word.stderr, /word\.prst: routing: send, return and mode bytes disagree with the CHAIN word/);
  const perm = run('perm.prst', (b) => { b[0x95] = 0; });
  assert.equal(perm.status, 1);
  assert.match(perm.stderr, /perm\.prst: routing: the chain order is not a permutation of the 11 blocks/);
});

test('build.mjs keeps every existing single chain preset byte-identical', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-routing-'));
  const spec = fileURLToPath(new URL('../../presets/songs/the-1975.json', import.meta.url));
  const res = spawnSync(process.execPath, [builder, spec, '--out', dir], { encoding: 'utf8' });
  assert.equal(res.status, 0, res.stderr);
  for (const song of songs) {
    const wanted = readFileSync(new URL(`../../presets/the-1975/${song.file}.prst`, import.meta.url));
    assert.deepEqual(readFileSync(join(dir, `${song.file}.prst`)), wanted, song.file);
  }
});
