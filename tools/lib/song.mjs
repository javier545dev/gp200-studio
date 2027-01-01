// Song validation and build shared by tools/build.mjs and tools/suggest.mjs.
import { readFileSync } from 'node:fs';
import { buildPreset, checkSceneRouting, decodePreset, resolveBlock, resolveRouting, SLOT_MODULES } from './prst.mjs';
import { SC10_CAPACITY, songSceneSize } from './scenes.mjs';

const CHANGE_FIELDS = ['on', 'params'];
const SCENE_IDS = ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H'];
const DRUM_FIELDS = ['pattern', 'bpm'];
const DRUM_BPM = { min: 40, max: 250 };

/** The pedal's 100 stock drum pattern names, in slot order (upstream DeviceSettings.DrumPatterns; pattern N is DRUM_PATTERNS[N - 1]). */
export const DRUM_PATTERNS = JSON.parse(readFileSync(new URL('../data/drum-patterns.json', import.meta.url), 'utf8'));

/**
 * Validate a scene: { label, changes: { BLOCK: { on?, params? } } }, values absolute and relative to BASE.
 * Each changed block is merged over the song's BASE block and checked like a preset block.
 */
export function checkScene(song, id, scene) {
  const fail = (msg) => { throw new Error(`scene ${id}: ${msg}`); };
  if (!SCENE_IDS.includes(id)) fail('id must be one of A-H');
  if (typeof scene !== 'object' || scene === null || typeof scene.label !== 'string' || typeof scene.changes !== 'object' || scene.changes === null) {
    fail('expected { label, changes }');
  }
  const entries = Object.entries(scene.changes);
  if (entries.length === 0) fail('no changes');
  for (const [module, change] of entries) {
    if (module === 'routing') {
      checkSceneRouting(change, song, (msg) => fail(`routing: ${msg}`));
      continue;
    }
    const base = song.blocks[module];
    if (!base) fail(`unknown block ${module}`);
    for (const field of Object.keys(change)) {
      if (!CHANGE_FIELDS.includes(field)) fail(`${module}: unknown field "${field}"`);
    }
    if (Object.keys(change).length === 0) fail(`${module}: no changes`);
    try {
      resolveBlock(module, { ...base, on: change.on ?? base.on, params: { ...base.params, ...change.params } });
    } catch (err) {
      fail(err.message);
    }
  }
}

/**
 * Resolve the optional per-song `drums` ({ pattern, bpm }) of a spec: `pattern` is a stock pattern name (ignoring case and outer spaces)
 * or a number 1-100 (the pedal's pattern slot, as the gateway's drum tools number them); `bpm` is a whole number 40-250 and defaults
 * to the song's own `bpm`. Returns { pattern (1-100), name, bpm }, or null when the song has no drums. Throws with the exact texts the
 * C# port (app/Ai SongBuilder.ResolveDrums) throws.
 */
export function resolveDrums(song) {
  const drums = song.drums;
  if (drums === undefined) return null;
  const fail = (msg) => { throw new Error(`drums: ${msg}`); };
  if (typeof drums !== 'object' || drums === null || Array.isArray(drums)) fail('expected { pattern, bpm }');
  for (const field of Object.keys(drums)) {
    if (!DRUM_FIELDS.includes(field)) fail(`unknown field "${field}"`);
  }
  const hint = 'a number 1-100 or a name such as "Pop 1"';
  if (drums.pattern === undefined) fail(`pattern is required (${hint})`);
  let pattern;
  if (typeof drums.pattern === 'string') {
    const wanted = drums.pattern.trim().toLowerCase();
    const index = DRUM_PATTERNS.findIndex((name) => name.toLowerCase() === wanted);
    if (index < 0) fail(`unknown pattern "${drums.pattern}" (${hint})`);
    pattern = index + 1;
  } else if (typeof drums.pattern === 'number' && Number.isFinite(drums.pattern)) {
    if (!Number.isInteger(drums.pattern)) fail('pattern must be a whole number 1..100');
    if (drums.pattern < 1 || drums.pattern > DRUM_PATTERNS.length) fail(`pattern ${drums.pattern} outside 1..${DRUM_PATTERNS.length}`);
    pattern = drums.pattern;
  } else {
    fail('pattern must be a name or a number 1..100');
  }
  const bpm = drums.bpm === undefined ? song.bpm : drums.bpm;
  if (bpm === undefined) fail('bpm is required (the song has no bpm)');
  if (typeof bpm !== 'number' || !Number.isFinite(bpm)) fail('bpm must be a number');
  if (!Number.isInteger(bpm)) fail(`bpm must be a whole number ${DRUM_BPM.min}..${DRUM_BPM.max}`);
  if (bpm < DRUM_BPM.min || bpm > DRUM_BPM.max) fail(`bpm ${bpm} outside ${DRUM_BPM.min}..${DRUM_BPM.max}`);
  return { pattern, name: DRUM_PATTERNS[pattern - 1], bpm };
}

/** The resolved routing as the contract vectors record it (fixtures/ai/songs.json `expect.routing`): groups, boundaries and values, pan only when set. */
export function routingContract(routing) {
  const { pre, a, b, post, start, split, end, blend, align, inverted, pan } = routing;
  return { pre, a, b, post, start, split, end, blend, align, inverted, ...(pan ? { pan } : {}) };
}

/**
 * Build one song into preset bytes, validating blocks, the optional Dual Chain routing, scenes, the optional drums and the SC10 scene-memory estimate.
 * Throws with a message that does not include the song file (callers add it).
 */
export function buildSong(song, { template, author }) {
  const buf = buildPreset({ template, name: song.name, author, blocks: song.blocks, routing: song.routing });
  for (const key of Object.keys(song.blocks)) {
    if (!SLOT_MODULES.includes(key)) throw new Error(`unknown block ${key}`);
  }
  for (const [id, scene] of Object.entries(song.scenes ?? {})) checkScene(song, id, scene);
  const drums = resolveDrums(song);
  const sceneBytes = songSceneSize(song);
  if (sceneBytes !== null && sceneBytes > SC10_CAPACITY) {
    throw new Error(`scene memory estimate ${sceneBytes} bytes exceeds ${SC10_CAPACITY} (SC10, four scenes)`);
  }
  return { buf, decoded: decodePreset(buf), sceneBytes, drums, routing: resolveRouting(song.routing) };
}
