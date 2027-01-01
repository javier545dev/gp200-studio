// Concert files (presets/concerts/*.json, odd/tasks/concert-mode.md S2): an ordered list of songs of the songs files, each with its pedal
// slot, stage notes and the order of its scenes. A concert never duplicates preset data; it points at songs (`songsFile` + `song`)
// or, from S7, at a preset that already sits in the pedal (`pedalSlot`).
// app/Ai/Concert/ConcertFile.cs is the C# port; the error texts below are part of the contract (fixtures/ai/concerts.json).
//
//   { "name", "firstSlot"?, "songs": [ { "songsFile", "song", "slot"?, "notes"?, "sections"?: [ { "label", "scene" } ] } ] }
//   an entry may instead be { "pedalSlot", "slot"?, "notes"?, "sections"? } (S7): "use the preset that is in the pedal at pedalSlot". Loading the
//   concert copies it (with its scene bank) to the entry's `slot`; `slot` equal to `pedalSlot` means "in place" (nothing is written). An entry
//   is EITHER songsFile + song OR pedalSlot, never both. `pedalSlot` is the SOURCE: the target is `slot`, else the next automatic one.
//
// - `songsFile`: repository-relative path with "/" (for example "presets/songs/the-1975.json"), a .json file inside presets/songs/.
// - `song`: the song's `file`, else its patch `name`, else its `song` title (ignoring case and outer spaces), as the songs library finds it.
// - `slot` / `firstSlot`: "01-A" .. "64-D" (bank 1-64, letter A-D; the dash is optional) or the position index 0-255, as the gateway takes them.
//   Songs without `slot` take consecutive positions from `firstSlot`, in list order (explicit slots do not move that cursor).
// - `sections`: the concert's order of scenes for that song (`scene` is BASE or a scene letter A-H the song has). Absent: the song's own scenes in
//   letter order with their labels, or one BASE section when it has none. Pedal entries keep the sections as written (the scene letters are
//   checked against the copied bank at load time); when absent they have NO sections (`[]`: the show uses the scenes the bank has).
// Only the concert's own shape, the songs and their scenes are checked here; building the presets is the songs' business (tools/lib/song.mjs).
import { readFileSync, realpathSync } from 'node:fs';
import { join, sep } from 'node:path';

export const LIMITS = { nameMax: 64, songs: [1, 100], notesMax: 500, sections: [1, 32], labelMax: 40, slots: 256 };

const FIELDS = ['name', 'songs', 'firstSlot'];
const SONG_FIELDS = ['songsFile', 'song', 'pedalSlot', 'slot', 'notes', 'sections'];
const SECTION_FIELDS = ['label', 'scene'];
const SONGS_DIR = 'presets/songs/';
const POSITION = /^([0-9]{1,2})-?([A-Da-d])$/;
const SCENE_LETTER = /^[A-H]$/;
const isText = (v) => typeof v === 'string';
const isObject = (v) => typeof v === 'object' && v !== null && !Array.isArray(v);
const present = (object, key) => Object.hasOwn(object, key) && object[key] !== undefined;

/** The canonical "NN-L" label of a position index 0-255 (bank 1-64, letter A-D). */
export function positionLabel(slot) {
  return `${String(Math.floor(slot / 4) + 1).padStart(2, '0')}-${'ABCD'[slot % 4]}`;
}

/**
 * Parse a slot: "01-A" .. "64-D" (case and the dash optional, outer spaces ignored) or a whole number 0..255. Returns `{ slot, position }`
 * or throws with the text the C# port throws; `field` starts the message ("slot", "firstSlot").
 */
export function parseSlot(value, field = 'slot') {
  const form = `${field} must be "01-A".."64-D" or a whole number 0..255`;
  if (typeof value === 'number') {
    if (!Number.isInteger(value)) throw new Error(form);
    if (value < 0 || value >= LIMITS.slots) throw new Error(`${field} ${value} outside 0..${LIMITS.slots - 1}`);
    return { slot: value, position: positionLabel(value) };
  }
  if (!isText(value)) throw new Error(form);
  const match = POSITION.exec(value.trim());
  if (!match) throw new Error(form);
  const bank = Number(match[1]);
  if (bank < 1 || bank > 64) throw new Error(`${field} "${value}" outside "01-A".."64-D"`);
  const slot = (bank - 1) * 4 + (match[2].toUpperCase().charCodeAt(0) - 65);
  return { slot, position: positionLabel(slot) };
}

/** A songsFile path is lexical: "presets/songs/" + one or more non-empty segments (no "." or ".."), ending in ".json"; no backslashes or control characters. */
function isSongsFilePath(path) {
  if (!path.startsWith(SONGS_DIR) || !path.endsWith('.json') || /[\\\u0000-\u001f]/.test(path)) return false;
  const segments = path.slice(SONGS_DIR.length).split('/');
  return segments.every((s) => s !== '' && s !== '.' && s !== '..') && segments[segments.length - 1].length > '.json'.length;
}

function checkSections(value, fail) {
  if (!Array.isArray(value) || value.length < LIMITS.sections[0] || value.length > LIMITS.sections[1]) {
    fail(`sections must be a list of ${LIMITS.sections[0]}-${LIMITS.sections[1]} sections`);
  }
  return value.map((section, j) => {
    const at = (message) => fail(`sections[${j}]: ${message}`);
    if (!isObject(section)) at('expected { label, scene }');
    for (const field of Object.keys(section)) if (!SECTION_FIELDS.includes(field)) at(`unknown field "${field}"`);
    if (!present(section, 'label')) at(`label is required (1-${LIMITS.labelMax} characters)`);
    const label = isText(section.label) ? section.label.trim() : '';
    if (label.length < 1 || label.length > LIMITS.labelMax) at(`label must be 1-${LIMITS.labelMax} characters`);
    if (!present(section, 'scene')) at('scene is required ("BASE" or a scene letter A-H)');
    if (!isText(section.scene)) at('scene must be text');
    const scene = section.scene.trim().toUpperCase();
    if (scene !== 'BASE' && !SCENE_LETTER.test(scene)) at(`scene "${section.scene}" must be "BASE" or a scene letter A-H`);
    return { label, scene };
  });
}

/** The songs of a songs file the key names: by `file`, else by patch `name`, else by `song` title (ignoring case and outer spaces). */
function findSongs(songs, key) {
  const wanted = key.trim().toLowerCase();
  for (const field of ['file', 'name', 'song']) {
    const found = songs.filter((s) => isText(s[field]) && s[field].trim().toLowerCase() === wanted);
    if (found.length > 0) return found;
  }
  return [];
}

function checkSongsFile(value) {
  if (!isObject(value) || !Array.isArray(value.songs)) throw new Error('songs file needs a "songs" array');
  value.songs.forEach((song, i) => {
    if (!isObject(song) || !isText(song.file)) throw new Error(`songs[${i}] needs a string "file"`);
  });
  return value.songs;
}

/**
 * Validate a concert (the parsed JSON) and resolve it against its songs files. `loadSongsFile(path)` returns the parsed songs file at a
 * repository-relative path, `undefined` (or `null`) when it does not exist (it may throw; with `err.outside` set the path is refused as outside presets/songs/).
 * Returns `{ name, songs: [{ kind ("song" | "pedal"), slot (TARGET 0-255), position (TARGET "NN-L"), sourceSlot / sourcePosition (the pedalSlot of a pedal
 * entry, else null), inPlace (a pedal entry whose source is its target: nothing to write), songsFile, song (the song's file), title (these three are "" for
 * a pedal entry: its name is read from the pedal), notes ("" when none), sections: [{ label, scene }] (a pedal entry without sections has []) }] }`
 * or throws with the exact text the C# port throws. Entries are checked in order, each one completely, so the first error is the entry's own.
 */
export function resolveConcert(concert, { loadSongsFile }) {
  const fail = (message) => { throw new Error(message); };
  if (!isObject(concert)) fail('expected a JSON object');
  for (const field of Object.keys(concert)) if (!FIELDS.includes(field)) fail(`unknown field "${field}"`);

  if (!present(concert, 'name')) fail(`name is required (1-${LIMITS.nameMax} characters)`);
  const name = isText(concert.name) ? concert.name.trim() : '';
  if (name.length < 1 || name.length > LIMITS.nameMax) fail(`name must be 1-${LIMITS.nameMax} characters`);

  if (!present(concert, 'songs')) fail(`songs is required (${LIMITS.songs[0]}-${LIMITS.songs[1]} songs)`);
  if (!Array.isArray(concert.songs)) fail(`songs must be a list of ${LIMITS.songs[0]}-${LIMITS.songs[1]} songs`);
  if (concert.songs.length < LIMITS.songs[0] || concert.songs.length > LIMITS.songs[1]) {
    fail(`songs has ${concert.songs.length} entries (${LIMITS.songs[0]}..${LIMITS.songs[1]} allowed)`);
  }
  const first = present(concert, 'firstSlot') ? parseSlot(concert.firstSlot, 'firstSlot') : null;

  const files = new Map();
  const taken = new Map();
  const written = new Map();
  let cursor = first?.slot ?? null;
  const songs = concert.songs.map((entry, i) => {
    const at = (message) => fail(`songs[${i}]: ${message}`);
    if (!isObject(entry)) at('expected an object { songsFile, song, slot, notes, sections }');
    for (const field of Object.keys(entry)) if (!SONG_FIELDS.includes(field)) at(`unknown field "${field}"`);

    const isPedal = present(entry, 'pedalSlot');
    if (isPedal && (present(entry, 'songsFile') || present(entry, 'song'))) {
      at('pedalSlot cannot be combined with songsFile or song (an entry is either a song of a songs file or a preset of the pedal)');
    }
    if (!isPedal && !present(entry, 'songsFile') && !present(entry, 'song')) {
      at('songsFile + song or pedalSlot is required (for example { "songsFile": "presets/songs/the-1975.json", "song": "01-Chocolate" } or { "pedalSlot": "45-B" })');
    }
    let source = null;
    let outside;
    let key;
    if (isPedal) {
      try { source = parseSlot(entry.pedalSlot, 'pedalSlot'); } catch (err) { at(err.message); }
    } else {
      if (!present(entry, 'songsFile')) at('songsFile is required (for example "presets/songs/the-1975.json")');
      if (!isText(entry.songsFile)) at('songsFile must be text');
      outside = () => at(`songsFile "${entry.songsFile}" must be a .json file inside ${SONGS_DIR}`);
      if (!isSongsFilePath(entry.songsFile)) outside();

      key = present(entry, 'song') ? entry.song : undefined;
      if (key !== undefined && !isText(key)) at('song must be text');
      if (key === undefined || key.trim() === '') at('song is required (the file, name or title of a song in songsFile)');
    }

    let slot = null;
    if (present(entry, 'slot')) {
      try { slot = parseSlot(entry.slot); } catch (err) { at(err.message); }
    }
    if (present(entry, 'notes') && (!isText(entry.notes) || entry.notes.length > LIMITS.notesMax)) at(`notes must be text of up to ${LIMITS.notesMax} characters`);
    const sections = present(entry, 'sections') ? checkSections(entry.sections, at) : null;

    let song = null;
    let scenes = [];
    if (!isPedal) {
      if (!files.has(entry.songsFile)) {
        let loaded;
        try {
          loaded = loadSongsFile(entry.songsFile);
        } catch (err) {
          if (err.outside) outside();
          at(`songsFile "${entry.songsFile}": ${err.message}`);
        }
        if (loaded === undefined || loaded === null) at(`songsFile "${entry.songsFile}" not found`);
        try { files.set(entry.songsFile, checkSongsFile(loaded)); } catch (err) { at(`songsFile "${entry.songsFile}": ${err.message}`); }
      }
      const found = findSongs(files.get(entry.songsFile), key);
      if (found.length === 0) at(`song "${key}" not found in "${entry.songsFile}"`);
      if (found.length > 1) at(`song "${key}" matches more than one song of "${entry.songsFile}": ${found.map((s) => s.file).join(', ')} (use the file name)`);
      song = found[0];
      scenes = isObject(song.scenes) ? Object.keys(song.scenes).filter((id) => SCENE_LETTER.test(id)).sort() : [];

      if (sections) {
        sections.forEach(({ scene }, j) => {
          if (scene !== 'BASE' && !scenes.includes(scene)) at(`sections[${j}]: scene ${scene} is not in song "${song.file}" (scenes: ${['BASE', ...scenes].join(', ')})`);
        });
      }
    }

    if (slot === null) {
      if (cursor === null) at('no slot and the concert has no firstSlot');
      if (cursor >= LIMITS.slots) at(`automatic slot ${cursor} is past 64-D`);
      slot = { slot: cursor, position: positionLabel(cursor) };
      cursor += 1;
    }
    if (taken.has(slot.slot)) at(`slot ${slot.position} is already used by songs[${taken.get(slot.slot)}]`);
    taken.set(slot.slot, i);
    const inPlace = isPedal && source.slot === slot.slot;
    if (isPedal) {
      // Copies happen in list order: a source that an earlier entry has already written over is gone. An in-place entry writes nothing.
      if (written.has(source.slot)) at(`pedalSlot ${source.position} is overwritten by songs[${written.get(source.slot)}] before it is copied`);
      if (!inPlace) written.set(slot.slot, i);
    } else {
      written.set(slot.slot, i);
    }

    const notes = present(entry, 'notes') ? entry.notes : '';
    const where = { slot: slot.slot, position: slot.position, sourceSlot: source?.slot ?? null, sourcePosition: source?.position ?? null, inPlace };
    if (isPedal) return { kind: 'pedal', ...where, songsFile: '', song: '', title: '', notes, sections: sections ?? [] };
    const title = [song.song, song.name, song.file].find((t) => isText(t) && t.trim() !== '');
    return {
      kind: 'song',
      ...where,
      songsFile: entry.songsFile,
      song: song.file,
      title,
      notes,
      sections: sections ?? (scenes.length > 0
        ? scenes.map((id) => ({ label: isText(song.scenes[id]?.label) && song.scenes[id].label.trim() !== '' ? song.scenes[id].label : id, scene: id }))
        : [{ label: 'BASE', scene: 'BASE' }]),
    };
  });
  return { name, songs };
}

/** The repo's songs files from disk: `undefined` when missing; a path whose real location (symlinks resolved) is outside presets/songs/ is refused. */
function diskSongsLoader(repoRoot) {
  const fail = (message) => { throw new Error(message); };
  return (path) => {
    const full = join(repoRoot, ...path.split('/'));
    let real;
    let dir;
    try {
      real = realpathSync(full);
      dir = realpathSync(join(repoRoot, 'presets', 'songs'));
    } catch (err) {
      if (err.code === 'ENOENT' || err.code === 'ENOTDIR') return undefined;
      throw err;
    }
    if (!real.startsWith(dir + sep)) throw Object.assign(new Error('outside presets/songs/'), { outside: true });
    let parsed;
    try {
      parsed = JSON.parse(readFileSync(real, 'utf8'));
    } catch (err) {
      throw new Error(`not valid JSON (${err.message})`);
    }
    return parsed ?? fail('songs file needs a "songs" array');
  };
}

/** Read and resolve a concert file; `repoRoot` is the repository root that the concert's `songsFile` paths are relative to. */
export function loadConcertFile(file, { repoRoot }) {
  let concert;
  try {
    concert = JSON.parse(readFileSync(file, 'utf8'));
  } catch (err) {
    if (err instanceof SyntaxError) throw new Error(`the file is not valid JSON (${err.message})`);
    throw err;
  }
  return resolveConcert(concert, { loadSongsFile: diskSongsLoader(repoRoot) });
}
