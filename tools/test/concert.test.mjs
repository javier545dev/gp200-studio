// Concert file (presets/concerts/*.json, odd/tasks/concert-mode.md S2): validation, slot assignment, song and scene lookup.
// app/Ai/Concert (C#) mirrors these rules; fixtures/ai/concerts.json holds the shared vectors (tools/test/contract.test.mjs).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { loadConcertFile, parseSlot, positionLabel, resolveConcert } from '../lib/concert.mjs';

const scene = (label) => ({ label, changes: { DLY: { on: false } } });
const FILE = 'presets/songs/a.json';
const files = {
  [FILE]: {
    author: 'test',
    songs: [
      { file: '01-One', name: '75 One', song: 'One', scenes: { A: scene('Dry'), B: scene('Lead'), D: scene('Big') } },
      { file: '02-Two', name: '75 Two', song: 'Two' },
      { file: '03-Same-A', name: '75 Same', song: 'Same A' },
      { file: '04-Same-B', name: '75 Same', song: 'Same B' },
      { file: '05-Title', name: '75 Title Name', song: 'Shared' },
      { file: '06-Title', name: '75 Other Name', song: 'Shared' },
    ],
  },
  'presets/songs/not-a-songs-file.json': { hello: 1 },
  'presets/songs/bad-entry.json': { author: 'x', songs: [{ file: 'ok' }, { name: 'no file' }] },
};
const resolve = (concert) => resolveConcert(concert, { loadSongsFile: (path) => files[path] });
const entry = (over = {}) => ({ songsFile: FILE, song: '01-One', slot: '10-A', ...over });
const concert = (over = {}) => ({ name: 'Test concert', songs: [entry()], ...over });
const fails = (value, message) => assert.throws(() => resolve(value), (err) => { assert.equal(err.message, message); return true; });

test('valid concert: resolved slot, position, song, title, notes and sections', () => {
  const got = resolve(concert({ songs: [entry({ notes: 'Capo 2', sections: [{ label: 'Verse', scene: 'base' }, { label: 'Chorus', scene: 'd' }] })] }));
  assert.deepEqual(got, {
    name: 'Test concert',
    songs: [{
      slot: 36, position: '10-A', songsFile: FILE, song: '01-One', title: 'One', notes: 'Capo 2',
      sections: [{ label: 'Verse', scene: 'BASE' }, { label: 'Chorus', scene: 'D' }],
    }],
  });
});

test('sections default from the song scenes in letter order, or BASE when it has none', () => {
  const got = resolve(concert({ songs: [entry(), entry({ song: '02-Two', slot: '10-B' })] }));
  assert.deepEqual(got.songs[0].sections, [{ label: 'Dry', scene: 'A' }, { label: 'Lead', scene: 'B' }, { label: 'Big', scene: 'D' }]);
  assert.deepEqual(got.songs[1].sections, [{ label: 'BASE', scene: 'BASE' }]);
  assert.equal(got.songs[0].notes, '');
});

test('slot forms: "NN-L", "NNL", lower case and 0-255 all give the same positions', () => {
  assert.deepEqual(parseSlot('01-A'), { slot: 0, position: '01-A' });
  assert.deepEqual(parseSlot('10-A'), { slot: 36, position: '10-A' });
  assert.deepEqual(parseSlot(' 1b '), { slot: 1, position: '01-B' });
  assert.deepEqual(parseSlot('64-d'), { slot: 255, position: '64-D' });
  assert.deepEqual(parseSlot(255), { slot: 255, position: '64-D' });
  assert.deepEqual(parseSlot(0), { slot: 0, position: '01-A' });
  assert.equal(positionLabel(81), '21-B');
});

test('slot errors', () => {
  const form = 'slot must be "01-A".."64-D" or a whole number 0..255';
  for (const [value, message] of [
    [256, 'slot 256 outside 0..255'], [-1, 'slot -1 outside 0..255'], [1.5, form], ['65-A', 'slot "65-A" outside "01-A".."64-D"'],
    ['00-A', 'slot "00-A" outside "01-A".."64-D"'], ['10-E', form], ['A', form], ['', form], [true, form], [null, form], [[], form],
  ]) {
    assert.throws(() => parseSlot(value), (err) => { assert.equal(err.message, message, String(value)); return true; });
  }
  fails(concert({ songs: [entry({ slot: 256 })] }), 'songs[0]: slot 256 outside 0..255');
  fails(concert({ songs: [entry({ slot: 'x' })] }), `songs[0]: ${form}`);
});

test('missing slots are assigned consecutively from firstSlot', () => {
  const got = resolve({
    name: 'Auto',
    firstSlot: '20-A',
    songs: [entry({ slot: undefined }), entry({ slot: undefined, song: '02-Two' }), entry({ slot: '21-A', song: '03-Same-A' }), entry({ slot: undefined, song: '05-Title' })],
  });
  assert.deepEqual(got.songs.map((s) => [s.slot, s.position]), [[76, '20-A'], [77, '20-B'], [80, '21-A'], [78, '20-C']]);
  assert.deepEqual(resolve({ name: 'n', firstSlot: 254, songs: [entry({ slot: undefined }), entry({ slot: undefined })] }).songs.map((s) => s.position), ['64-C', '64-D']);
  // An unused firstSlot is fine.
  assert.equal(resolve(concert({ firstSlot: '01-A' })).songs[0].position, '10-A');
});

test('slot assignment errors: no firstSlot, past 64-D, bad firstSlot, repeated slot', () => {
  fails(concert({ songs: [entry({ slot: undefined })] }), 'songs[0]: no slot and the concert has no firstSlot');
  fails(concert({ firstSlot: '64-D', songs: [entry({ slot: undefined }), entry({ slot: undefined })] }), 'songs[1]: automatic slot 256 is past 64-D');
  fails(concert({ firstSlot: 'x' }), 'firstSlot must be "01-A".."64-D" or a whole number 0..255');
  fails(concert({ firstSlot: 300 }), 'firstSlot 300 outside 0..255');
  fails(concert({ songs: [entry({ slot: '10-A' }), entry({ slot: 36, song: '02-Two' })] }), 'songs[1]: slot 10-A is already used by songs[0]');
  // An automatic slot that lands on an explicit one later in the list is reported at the later entry.
  fails(concert({ firstSlot: '10-A', songs: [entry({ slot: undefined }), entry({ slot: '10-A', song: '02-Two' })] }), 'songs[1]: slot 10-A is already used by songs[0]');
  // The same song may be played twice, in two slots.
  assert.equal(resolve(concert({ songs: [entry(), entry({ slot: '10-B' })] })).songs.length, 2);
});

test('songs are found by file, then patch name, then title, ignoring case and outer spaces', () => {
  const pick = (song) => resolve(concert({ songs: [entry({ song })] })).songs[0].song;
  assert.equal(pick('01-one'), '01-One');
  assert.equal(pick(' 75 TWO '), '02-Two');
  assert.equal(pick('one'), '01-One');
  fails(concert({ songs: [entry({ song: 'Nope' })] }), 'songs[0]: song "Nope" not found in "presets/songs/a.json"');
  fails(concert({ songs: [entry({ song: '75 Same' })] }), 'songs[0]: song "75 Same" matches more than one song of "presets/songs/a.json": 03-Same-A, 04-Same-B (use the file name)');
  fails(concert({ songs: [entry({ song: 'shared' })] }), 'songs[0]: song "shared" matches more than one song of "presets/songs/a.json": 05-Title, 06-Title (use the file name)');
});

test('songs files: missing, not a songs file, entry without file', () => {
  fails(concert({ songs: [entry({ songsFile: 'presets/songs/missing.json' })] }), 'songs[0]: songsFile "presets/songs/missing.json" not found');
  fails(concert({ songs: [entry({ songsFile: 'presets/songs/not-a-songs-file.json' })] }), 'songs[0]: songsFile "presets/songs/not-a-songs-file.json": songs file needs a "songs" array');
  fails(concert({ songs: [entry({ songsFile: 'presets/songs/bad-entry.json' })] }), 'songs[0]: songsFile "presets/songs/bad-entry.json": songs[1] needs a string "file"');
});

test('songsFile must be a .json file inside presets/songs/', () => {
  const message = (path) => `songs[0]: songsFile "${path}" must be a .json file inside presets/songs/`;
  for (const path of [
    '../songs/a.json', 'presets/songs/../drums/x.json', 'presets/drums/a.json', '/etc/presets/songs/a.json', '/presets/songs/a.json', 'presets/songs/a.txt',
    'presets/songs/', 'presets/songs/.json/', 'presets\\songs\\a.json', 'a.json', './presets/songs/a.json', 'presets/songs/./a.json', 'presets/songs//a.json',
    'presets/songs/a\u0000.json', 'C:/presets/songs/a.json', 'presets/songs/a.JSON',
  ]) fails(concert({ songs: [entry({ songsFile: path })] }), message(path));
  fails(concert({ songs: [entry({ songsFile: undefined })] }), 'songs[0]: songsFile is required (for example "presets/songs/the-1975.json")');
  fails(concert({ songs: [entry({ songsFile: 3 })] }), 'songs[0]: songsFile must be text');
});

test('sections: shape, scene letters and scenes that the song has', () => {
  const sections = (list) => concert({ songs: [entry({ sections: list })] });
  fails(sections([{ label: 'X', scene: 'C' }]), 'songs[0]: sections[0]: scene C is not in song "01-One" (scenes: BASE, A, B, D)');
  fails(sections([{ label: 'X', scene: 'A' }, { label: 'Y', scene: 'E' }]), 'songs[0]: sections[1]: scene E is not in song "01-One" (scenes: BASE, A, B, D)');
  fails(concert({ songs: [entry({ song: '02-Two', sections: [{ label: 'X', scene: 'A' }] })] }), 'songs[0]: sections[0]: scene A is not in song "02-Two" (scenes: BASE)');
  fails(sections([{ label: 'X', scene: 'Z' }]), 'songs[0]: sections[0]: scene "Z" must be "BASE" or a scene letter A-H');
  fails(sections([{ label: 'X', scene: 'AB' }]), 'songs[0]: sections[0]: scene "AB" must be "BASE" or a scene letter A-H');
  fails(sections([{ label: 'X', scene: 1 }]), 'songs[0]: sections[0]: scene must be text');
  fails(sections([{ label: 'X' }]), 'songs[0]: sections[0]: scene is required ("BASE" or a scene letter A-H)');
  fails(sections([{ scene: 'A' }]), 'songs[0]: sections[0]: label is required (1-40 characters)');
  fails(sections([{ label: '', scene: 'A' }]), 'songs[0]: sections[0]: label must be 1-40 characters');
  fails(sections([{ label: 'x'.repeat(41), scene: 'A' }]), 'songs[0]: sections[0]: label must be 1-40 characters');
  fails(sections([{ label: 'X', scene: 'A', extra: 1 }]), 'songs[0]: sections[0]: unknown field "extra"');
  fails(sections(['A']), 'songs[0]: sections[0]: expected { label, scene }');
  fails(sections([]), 'songs[0]: sections must be a list of 1-32 sections');
  fails(sections('A'), 'songs[0]: sections must be a list of 1-32 sections');
  fails(sections(Array.from({ length: 33 }, () => ({ label: 'X', scene: 'BASE' }))), 'songs[0]: sections must be a list of 1-32 sections');
  // A scene may come back more than once (a chorus that repeats).
  const again = resolve(sections([{ label: 'Chorus', scene: 'D' }, { label: 'Bridge', scene: 'B' }, { label: 'Chorus', scene: 'D' }]));
  assert.deepEqual(again.songs[0].sections.map((s) => s.scene), ['D', 'B', 'D']);
});

test('concert and song shape errors', () => {
  fails([], 'expected a JSON object');
  fails(null, 'expected a JSON object');
  fails(concert({ format: 1 }), 'unknown field "format"');
  fails({ songs: [entry()] }, 'name is required (1-64 characters)');
  fails(concert({ name: 7 }), 'name must be 1-64 characters');
  fails(concert({ name: '   ' }), 'name must be 1-64 characters');
  fails(concert({ name: 'x'.repeat(65) }), 'name must be 1-64 characters');
  assert.equal(resolve(concert({ name: 'x'.repeat(64) })).name.length, 64);
  assert.equal(resolve(concert({ name: '  padded  ' })).name, 'padded');
  fails({ name: 'n' }, 'songs is required (1-100 songs)');
  fails(concert({ songs: 'x' }), 'songs must be a list of 1-100 songs');
  fails(concert({ songs: [] }), 'songs has 0 entries (1..100 allowed)');
  fails(concert({ songs: Array.from({ length: 101 }, (_, i) => entry({ slot: i })) }), 'songs has 101 entries (1..100 allowed)');
  assert.equal(resolve(concert({ songs: Array.from({ length: 100 }, (_, i) => entry({ slot: i })) })).songs.length, 100);
  fails(concert({ songs: ['x'] }), 'songs[0]: expected an object { songsFile, song, slot, notes, sections }');
  fails(concert({ songs: [entry({ extra: 1 })] }), 'songs[0]: unknown field "extra"');
  fails(concert({ songs: [entry({ song: undefined })] }), 'songs[0]: song is required (the file, name or title of a song in songsFile)');
  fails(concert({ songs: [entry({ song: '  ' })] }), 'songs[0]: song is required (the file, name or title of a song in songsFile)');
  fails(concert({ songs: [entry({ song: 4 })] }), 'songs[0]: song must be text');
  fails(concert({ songs: [entry({ notes: 4 })] }), 'songs[0]: notes must be text of up to 500 characters');
  fails(concert({ songs: [entry({ notes: 'n'.repeat(501) })] }), 'songs[0]: notes must be text of up to 500 characters');
  assert.equal(resolve(concert({ songs: [entry({ notes: 'n'.repeat(500) })] })).songs[0].notes.length, 500);
  // The error names the entry that fails, not the first one.
  fails(concert({ songs: [entry(), entry({ slot: '10-B', song: 'Nope' })] }), 'songs[1]: song "Nope" not found in "presets/songs/a.json"');
});

// ---- from disk ----

const repo = new URL('../../', import.meta.url).pathname;

test('the example concert resolves against the real songs files', () => {
  const got = loadConcertFile(join(repo, 'presets/concerts/example.json'), { repoRoot: repo });
  assert.ok(got.songs.length >= 4 && got.songs.length <= 6);
  assert.deepEqual(new Set(got.songs.map((s) => s.slot)).size, got.songs.length);
  assert.ok(got.songs.some((s) => s.notes.length > 0));
  assert.ok(got.songs.some((s) => s.sections.length > 0 && s.sections.some((x) => x.scene === 'BASE')));
  assert.ok(got.songs.some((s) => /^(14|15|16)-/.test(s.song)), 'one Dual Chain song');
  assert.ok(got.songs.every((s) => s.position.startsWith('2')), 'slots from bank 20 up');
});

test('loadConcertFile: invalid JSON, missing file, bad songs files and a songs file that is a symlink out of presets/songs', () => {
  const root = mkdtempSync(join(tmpdir(), 'gp200-concert-'));
  mkdirSync(join(root, 'presets/songs'), { recursive: true });
  mkdirSync(join(root, 'outside'));
  writeFileSync(join(root, 'outside/evil.json'), JSON.stringify({ author: 'x', songs: [{ file: 'evil' }] }));
  symlinkSync(join(root, 'outside/evil.json'), join(root, 'presets/songs/evil.json'));
  writeFileSync(join(root, 'presets/songs/ok.json'), JSON.stringify({ author: 'x', songs: [{ file: 'ok', song: 'Ok' }] }));
  writeFileSync(join(root, 'presets/songs/null.json'), 'null');
  writeFileSync(join(root, 'presets/songs/broken.json'), '{ nope');
  const write = (name, text) => { const path = join(root, name); writeFileSync(path, text); return path; };
  assert.throws(() => loadConcertFile(write('bad.json', '{ nope'), { repoRoot: root }), /^Error: the file is not valid JSON \(/);
  assert.throws(() => loadConcertFile(join(root, 'missing.json'), { repoRoot: root }), /ENOENT/);
  const good = write('good.json', JSON.stringify({ name: 'c', songs: [{ songsFile: 'presets/songs/ok.json', song: 'ok', slot: 0 }] }));
  assert.equal(loadConcertFile(good, { repoRoot: root }).songs[0].title, 'Ok');
  const via = (songsFile) => loadConcertFile(write('via.json', JSON.stringify({ name: 'c', songs: [{ songsFile, song: 'x', slot: 0 }] })), { repoRoot: root });
  assert.throws(() => via('presets/songs/null.json'), { message: 'songs[0]: songsFile "presets/songs/null.json": songs file needs a "songs" array' });
  assert.throws(() => via('presets/songs/broken.json'), /^Error: songs\[0\]: songsFile "presets\/songs\/broken.json": not valid JSON \(/);
  assert.throws(() => via('presets/songs/absent.json'), { message: 'songs[0]: songsFile "presets/songs/absent.json" not found' });
  const evil = write('evil.json', JSON.stringify({ name: 'c', songs: [{ songsFile: 'presets/songs/evil.json', song: 'evil', slot: 0 }] }));
  assert.throws(() => loadConcertFile(evil, { repoRoot: root }), (err) => {
    assert.equal(err.message, 'songs[0]: songsFile "presets/songs/evil.json" must be a .json file inside presets/songs/');
    return true;
  });
});
