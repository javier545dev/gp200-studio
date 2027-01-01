// AI draft (provider-neutral JSON) -> song spec, plus validation. Shared by tools/suggest.mjs and the contract tests.
import { SLOT_MODULES } from './prst.mjs';
import { buildSong } from './song.mjs';

const SCENE_IDS = ['A', 'B', 'C', 'D'];
const AUTHOR = 'gp200-presets';


export function parseDraft(text) {
  const start = text.indexOf('{');
  const end = text.lastIndexOf('}');
  if (start < 0 || end < start) throw new Error('the answer contains no JSON object');
  try {
    return JSON.parse(text.slice(start, end + 1));
  } catch (err) {
    throw new Error(`the answer is not valid JSON (${err.message})`);
  }
}

const isText = (v) => typeof v === 'string';

export function toSong(draft) {
  if (!draft || typeof draft !== 'object' || Array.isArray(draft)) throw new Error('the answer is not a JSON object');
  if (!draft.blocks || typeof draft.blocks !== 'object' || Array.isArray(draft.blocks)) throw new Error('missing blocks');
  for (const field of ['name', 'song', 'album', 'guitar']) if (!isText(draft[field])) throw new Error(`${field} must be text`);
  if (draft.notes !== undefined && !isText(draft.notes)) throw new Error('notes must be text');
  if (typeof draft.bpm !== 'number' || !(draft.bpm >= 20 && draft.bpm <= 400)) throw new Error('bpm must be a number from 20 to 400');
  const params = (list, where) => {
    if (!Array.isArray(list ?? [])) throw new Error(`${where}: params must be a list`);
    const out = {};
    for (const p of list ?? []) {
      if (!p || !isText(p.name)) throw new Error(`${where}: param without a name`);
      if (p.name === '__proto__') throw new Error(`${where}: invalid param name __proto__`);
      if (Object.hasOwn(out, p.name)) throw new Error(`${where}: param ${p.name} appears twice`);
      out[p.name] = p.value;
    }
    return out;
  };
  const blocks = {};
  for (const [m, b] of Object.entries(draft.blocks)) {
    if (!SLOT_MODULES.includes(m)) throw new Error(`unknown block ${m}`);
    blocks[m] = { effect: b?.effect, on: b?.on, params: params(b?.params, m) };
  }
  if (!Array.isArray(draft.scenes ?? [])) throw new Error('scenes must be a list');
  const scenes = {};
  for (const scene of draft.scenes ?? []) {
    if (!SCENE_IDS.includes(scene?.id)) throw new Error(`scene ${scene?.id}: AI drafts use scenes A-D only`);
    if (Object.hasOwn(scenes, scene.id)) throw new Error(`scene ${scene.id} appears twice`);
    if (!Array.isArray(scene.changes)) throw new Error(`scene ${scene.id}: changes must be a list`);
    const changes = {};
    for (const c of scene.changes) {
      if (!SLOT_MODULES.includes(c?.block)) throw new Error(`scene ${scene.id}: unknown block ${c?.block}`);
      if (Object.hasOwn(changes, c.block)) throw new Error(`scene ${scene.id}: block ${c.block} appears twice`);
      const change = {};
      if (c.on !== null && c.on !== undefined) change.on = c.on;
      if (c.params?.length) change.params = params(c.params, `scene ${scene.id} ${c.block}`);
      changes[c.block] = change;
    }
    scenes[scene.id] = { label: scene.label, changes };
  }
  const routing = toRouting(draft.routing);
  const slug = (v) => v.replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '');
  const file = isText(draft.file) && /^[A-Za-z0-9][A-Za-z0-9-]*$/.test(draft.file) ? draft.file : slug(draft.name) || 'ai-draft';
  return { file, name: draft.name, song: draft.song, album: draft.album, bpm: draft.bpm, guitar: draft.guitar, blocks, ...(routing === undefined ? {} : { routing }), scenes, notes: draft.notes };
}

/**
 * The draft's `routing` as the spec's: null (or absent) is a single chain song; the schema makes every routing field required, so "not used"
 * arrives as null and is left out. Anything else is passed on as it is and the build's routing rules name what is wrong.
 */
function toRouting(value) {
  if (value === null || value === undefined) return undefined;
  if (typeof value !== 'object' || Array.isArray(value)) return value;
  return Object.fromEntries(Object.entries(value).filter(([, v]) => v !== null));
}

/** Parse and validate one answer; returns the song or throws with the validator message. */
export function check(text, template) {
  const song = toSong(parseDraft(text));
  buildSong(song, { template, author: AUTHOR });
  return song;
}

