// Song validation and build shared by tools/build.mjs and tools/suggest.mjs.
import { buildPreset, decodePreset, resolveBlock, SLOT_MODULES } from './prst.mjs';
import { SC10_CAPACITY, songSceneSize } from './scenes.mjs';

const CHANGE_FIELDS = ['on', 'params'];
const SCENE_IDS = ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H'];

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
 * Build one song into preset bytes, validating blocks, scenes and the SC10 scene-memory estimate.
 * Throws with a message that does not include the song file (callers add it).
 */
export function buildSong(song, { template, author }) {
  const buf = buildPreset({ template, name: song.name, author, blocks: song.blocks });
  for (const key of Object.keys(song.blocks)) {
    if (!SLOT_MODULES.includes(key)) throw new Error(`unknown block ${key}`);
  }
  for (const [id, scene] of Object.entries(song.scenes ?? {})) checkScene(song, id, scene);
  const sceneBytes = songSceneSize(song);
  if (sceneBytes !== null && sceneBytes > SC10_CAPACITY) {
    throw new Error(`scene memory estimate ${sceneBytes} bytes exceeds ${SC10_CAPACITY} (SC10, four scenes)`);
  }
  return { buf, decoded: decodePreset(buf), sceneBytes };
}
