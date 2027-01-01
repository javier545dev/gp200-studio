// Encoder/decoder for Valeton GP-200 user presets (.prst, 1224 bytes).
//
// Layout follows the reverse-engineered format documented by Preset Forge
// (github.com/phash/gp200editor, docs/prst-format.md, GPL-3.0). Everything the
// spec does not model (header, timestamps, controller/EXP region) is copied
// from a real device-written template file, so only name, author, routing and
// the 11 effect blocks are rewritten before the checksum is recalculated.
import { readFileSync } from 'node:fs';

export const SLOT_MODULES = ['PRE', 'WAH', 'DST', 'AMP', 'NR', 'CAB', 'EQ', 'MOD', 'DLY', 'RVB', 'VOL'];

const FILE_SIZE = 1224;
const OFFSET_NAME = 0x44;
const OFFSET_AUTHOR = 0x54;
const TEXT_FIELD = 16;
const OFFSET_MODE = 0x42;
const OFFSET_SEND = 0x92;
const OFFSET_RETURN = 0x93;
const OFFSET_ROUTING = 0x94;
const BLOCK_START = 0xa0;
const BLOCK_SIZE = 72;
const PARAMS_OFFSET = 12;
const PARAM_SLOTS = 15;
const OFFSET_CHECKSUM = 0x4c6;
const CAB_MODULE_BYTE = 0x0a;
// Undocumented CAB slots the device always writes for an untouched cab.
const CAB_HIDDEN_DEFAULTS = [[0, 1], [2, 30], [3, 15], [4, 60]];

// Dual Chain (Custom firmware), odd/tasks/dual-chain-songs.md L3: the mode byte is 0x80|Split, Send/Return are Start/End, and VOL
// parameter words 13/14 hold the packed CHAIN word and the BLEND float (upstream Mx42ChainConfig). Paths: [0,Start) PRE,
// [Start,Split) A, [Split,End) B, [End,11) POST, over the chain permutation at 0x94..0x9E.
const CHAIN_WORD = 13;
const BLEND_WORD = 14;
const CHAIN_BASE = 0x43400000;
const DUAL_MODE = 0x80;
const ROUTING_FIELDS = ['mode', 'pre', 'a', 'b', 'post', 'blend', 'align', 'inverted', 'pan'];
const ROUTING_LISTS = ['pre', 'a', 'b', 'post'];
const BLEND = { min: 0, max: 100, default: 50 };
const ALIGN = { min: -32, max: 32 };
const PAN = { min: -100, max: 100 };
/** Scene changes that alter the topology, which a Scene cannot store (upstream Mx42PresetTransactions). */
const TOPOLOGY_FIELDS = ['mode', 'pre', 'a', 'b', 'post'];
const SCENE_ROUTING_FIELDS = ['blend', 'align', 'inverted'];

const catalog = Object.entries(
  JSON.parse(readFileSync(new URL('../data/effects.json', import.meta.url), 'utf8')),
).map(([id, info]) => ({ id: Number(id), ...info }));

const byId = new Map(catalog.map((e) => [e.id, e]));

function findEffect(module, name) {
  const named = catalog.filter((e) => e.name === name);
  if (named.length === 0) throw new Error(`${module}: unknown effect "${name}"`);
  const allowed = named.find((e) => e.modules.includes(module));
  if (!allowed) throw new Error(`${module}: effect "${name}" is not available in this block`);
  return allowed;
}

function checkParam(where, def, value) {
  if (typeof value !== 'number' || !Number.isFinite(value)) {
    throw new Error(`${where}: ${def.name} must be a number`);
  }
  if (def.type === 'knob') {
    if (value < def.min || value > def.max) {
      throw new Error(`${where}: ${def.name}=${value} outside ${def.min}..${def.max}`);
    }
    return;
  }
  const ids = def.options.map((o) => o.id);
  if (!ids.includes(value)) throw new Error(`${where}: ${def.name}=${value} is not one of ${ids.join(', ')}`);
}

/** Resolve a block spec to { effect, on, values[15] }, validating every field. */
export function resolveBlock(module, block) {
  const effect = findEffect(module, block.effect);
  const values = Array(PARAM_SLOTS).fill(0);
  if (effect.id >>> 24 === CAB_MODULE_BYTE) for (const [i, v] of CAB_HIDDEN_DEFAULTS) values[i] = v;
  for (const def of effect.params) values[def.idx] = def.default;
  const where = `${module} ${effect.name}`;
  for (const [name, value] of Object.entries(block.params ?? {})) {
    const def = effect.params.find((p) => p.name.trim() === name);
    if (!def) throw new Error(`${where}: unknown param "${name}"`);
    checkParam(where, def, value);
    values[def.idx] = value;
  }
  if (typeof block.on !== 'boolean') throw new Error(`${where}: on must be true or false`);
  return { effect, on: block.on, values };
}

function checkBlend(value, fail) {
  if (typeof value !== 'number' || !Number.isFinite(value)) fail('blend must be a number');
  if (value < BLEND.min || value > BLEND.max) fail(`blend ${value} outside ${BLEND.min}..${BLEND.max}`);
}

function checkAlign(value, fail) {
  if (typeof value !== 'number' || !Number.isFinite(value)) fail('align must be a number');
  if (!Number.isInteger(value)) fail(`align must be a whole number ${ALIGN.min}..${ALIGN.max}`);
  if (value < ALIGN.min || value > ALIGN.max) fail(`align ${value} outside ${ALIGN.min}..${ALIGN.max}`);
}

function checkInverted(value, fail) {
  if (typeof value !== 'boolean') fail('inverted must be true or false');
}

function checkPan(pan, fail) {
  if (typeof pan !== 'object' || pan === null || Array.isArray(pan)) fail('pan must be { a, b }');
  for (const field of Object.keys(pan)) {
    if (field !== 'a' && field !== 'b') fail(`pan: unknown field "${field}"`);
  }
  for (const path of ['a', 'b']) {
    const value = pan[path];
    if (value === undefined) fail(`pan.${path} is required (${PAN.min}..${PAN.max})`);
    if (typeof value !== 'number' || !Number.isFinite(value)) fail(`pan.${path} must be a number`);
    if (!Number.isInteger(value)) fail(`pan.${path} must be a whole number ${PAN.min}..${PAN.max}`);
    if (value < PAN.min || value > PAN.max) fail(`pan.${path} ${value} outside ${PAN.min}..${PAN.max}`);
  }
  return { a: pan.a, b: pan.b };
}

/** The packed CHAIN word (VOL word 13) of a Dual Chain config, as an unsigned 32-bit integer (upstream Mx42ChainConfig.Pack). */
export function packChain({ start, split, end, align, inverted }) {
  return (CHAIN_BASE | (end << 16) | (split << 12) | (start << 8) | (inverted ? 128 : 0) | (align + 32)) >>> 0;
}

/**
 * Validate the optional per-song `routing` ({ mode: "dual", pre, a, b, post, blend, align, inverted, pan }) and resolve it:
 * pre/a/b/post list the 11 blocks exactly once (a and b not empty), blend 0..100 (default 50), align -32..32 (default 0), inverted
 * (default false), pan { a, b } -100..100 is live only (not stored in the preset). Returns null when the song has no routing.
 * Throws with the exact texts the C# port (app/Ai Prst.ResolveRouting) throws.
 */
export function resolveRouting(routing) {
  if (routing === undefined) return null;
  const fail = (msg) => { throw new Error(`routing: ${msg}`); };
  if (typeof routing !== 'object' || routing === null || Array.isArray(routing)) fail(`expected { ${ROUTING_FIELDS.join(', ')} }`);
  for (const field of Object.keys(routing)) {
    if (!ROUTING_FIELDS.includes(field)) fail(`unknown field "${field}"`);
  }
  if (routing.mode === undefined) fail('mode is required ("dual")');
  if (routing.mode !== 'dual') fail(`unknown mode "${routing.mode}" (only "dual" is supported)`);
  const groups = {};
  const seen = new Set();
  for (const key of ROUTING_LISTS) {
    if (!Array.isArray(routing[key])) fail(`${key} must be a list of blocks`);
    groups[key] = routing[key].map((module) => {
      if (typeof module !== 'string' || !SLOT_MODULES.includes(module)) fail(`${key}: unknown block "${module}"`);
      if (seen.has(module)) fail(`block ${module} is listed more than once`);
      seen.add(module);
      return module;
    });
  }
  const missing = SLOT_MODULES.find((module) => !seen.has(module));
  if (missing) fail(`block ${missing} is missing (pre, a, b and post must list the 11 blocks exactly once)`);
  for (const key of ['a', 'b']) {
    if (groups[key].length === 0) fail(`${key} needs at least one block`);
  }
  const blend = routing.blend === undefined ? BLEND.default : routing.blend;
  checkBlend(blend, fail);
  const align = routing.align === undefined ? 0 : routing.align;
  checkAlign(align, fail);
  const inverted = routing.inverted === undefined ? false : routing.inverted;
  checkInverted(inverted, fail);
  const pan = routing.pan === undefined ? null : checkPan(routing.pan, fail);
  const chain = ROUTING_LISTS.flatMap((key) => groups[key].map((module) => SLOT_MODULES.indexOf(module)));
  const start = groups.pre.length;
  const split = start + groups.a.length;
  const end = split + groups.b.length;
  return { ...groups, chain, start, split, end, blend, align, inverted, pan };
}

/**
 * Validate a Scene's `routing` change: only blend, align and inverted (VOL words 13/14 belong to the Scene), absolute values.
 * `fail` adds the "scene X: routing: " prefix. Returns the fields given.
 */
export function checkSceneRouting(change, song, fail) {
  if (resolveRouting(song.routing) === null) fail('the song has no Dual Chain routing');
  if (typeof change !== 'object' || change === null || Array.isArray(change)) fail(`expected { ${SCENE_ROUTING_FIELDS.join(', ')} }`);
  const fields = Object.keys(change);
  for (const field of fields) {
    if (TOPOLOGY_FIELDS.includes(field)) fail(`"${field}" changes the Dual Chain topology; scenes may only change ${SCENE_ROUTING_FIELDS.slice(0, -1).join(', ')} and ${SCENE_ROUTING_FIELDS.at(-1)}`);
    if (field === 'pan') fail('"pan" is live only, not a scene value');
    if (!SCENE_ROUTING_FIELDS.includes(field)) fail(`unknown field "${field}"`);
  }
  if (fields.length === 0) fail('no changes');
  if (change.blend !== undefined) checkBlend(change.blend, fail);
  if (change.align !== undefined) checkAlign(change.align, fail);
  if (change.inverted !== undefined) checkInverted(change.inverted, fail);
  return change;
}

/** The routing a Scene plays: the song's base routing with the scene's blend/align/inverted over it. Null for a single chain song. */
export function sceneRouting(song, scene) {
  const base = resolveRouting(song.routing);
  if (!base) return null;
  const change = scene?.changes?.routing ?? {};
  return { ...base, blend: change.blend ?? base.blend, align: change.align ?? base.align, inverted: change.inverted ?? base.inverted };
}

/** The scene words (raw 32-bit patterns as signed integers) VOL slots 13 and 14 hold for a routing: the packed CHAIN word and the BLEND float. */
export function routingWords(routing) {
  const view = new DataView(new ArrayBuffer(4));
  view.setFloat32(0, routing.blend, true);
  return { chain: packChain(routing) | 0, blend: view.getInt32(0, true) };
}

function writeText(buf, offset, text, label) {
  if (!/^[\x20-\x7e]{1,16}$/.test(text)) {
    throw new Error(`${label} must be 1-16 printable ASCII characters: "${text}"`);
  }
  buf.fill(0, offset, offset + TEXT_FIELD);
  buf.write(text, offset, 'ascii');
}

function checksum(buf) {
  let sum = 0;
  for (let i = 0; i < OFFSET_CHECKSUM; i++) sum += buf[i];
  return sum & 0xffff;
}

/**
 * Build a .prst file.
 * @param {{template: Buffer, name: string, author: string, blocks: Record<string, {effect: string, on: boolean, params?: Record<string, number>}>, routing?: object}} spec
 *   `routing` is the optional Dual Chain block of a song spec (see resolveRouting); without it the chain stays the identity order.
 * @returns {Buffer}
 */
export function buildPreset({ template, name, author, blocks, routing }) {
  if (!template || template.length !== FILE_SIZE || template.toString('ascii', 0, 4) !== 'TSRP') {
    throw new Error('template must be a 1224-byte GP-200 user preset');
  }
  const resolved = SLOT_MODULES.map((module) => {
    if (!blocks?.[module]) throw new Error(`missing block ${module}`);
    return resolveBlock(module, blocks[module]);
  });
  const dual = resolveRouting(routing);
  const buf = Buffer.from(template);
  writeText(buf, OFFSET_NAME, name, 'name');
  writeText(buf, OFFSET_AUTHOR, author, 'author');
  SLOT_MODULES.forEach((_, slot) => { buf[OFFSET_ROUTING + slot] = slot; });
  resolved.forEach(({ effect, on, values }, slot) => {
    const base = BLOCK_START + slot * BLOCK_SIZE;
    buf.writeUInt32LE(0x00440014, base); // block marker 14 00 44 00
    buf[base + 4] = slot;
    buf[base + 5] = on ? 1 : 0;
    buf.writeUInt16LE(PARAM_SLOTS, base + 6);
    buf.writeUInt32LE(effect.id, base + 8);
    values.forEach((v, i) => buf.writeFloatLE(v, base + PARAMS_OFFSET + i * 4));
  });
  if (dual) {
    dual.chain.forEach((module, position) => { buf[OFFSET_ROUTING + position] = module; });
    buf[OFFSET_MODE] = DUAL_MODE | dual.split;
    buf[OFFSET_SEND] = dual.start;
    buf[OFFSET_RETURN] = dual.end;
    const vol = BLOCK_START + (SLOT_MODULES.length - 1) * BLOCK_SIZE + PARAMS_OFFSET;
    buf.writeUInt32LE(packChain(dual), vol + CHAIN_WORD * 4);
    buf.writeFloatLE(dual.blend, vol + BLEND_WORD * 4);
  }
  buf.writeUInt16BE(checksum(buf), OFFSET_CHECKSUM);
  return buf;
}

function readText(buf, offset) {
  const raw = buf.subarray(offset, offset + TEXT_FIELD);
  const end = raw.indexOf(0);
  return raw.subarray(0, end === -1 ? TEXT_FIELD : end).toString('ascii');
}

/** Decode a .prst file into named blocks (params keyed by their names). */
export function decodePreset(buf) {
  if (buf.length !== FILE_SIZE || buf.toString('ascii', 0, 4) !== 'TSRP') {
    throw new Error('not a 1224-byte GP-200 user preset');
  }
  const blocks = SLOT_MODULES.map((module, slot) => {
    const base = BLOCK_START + slot * BLOCK_SIZE;
    const effectId = buf.readUInt32LE(base + 8);
    const effect = byId.get(effectId);
    const params = {};
    for (const def of effect?.params ?? []) {
      params[def.name.trim()] = Math.round(buf.readFloatLE(base + PARAMS_OFFSET + def.idx * 4) * 1e4) / 1e4;
    }
    return { module, slot: buf[base + 4], on: buf[base + 5] === 1, effectId, effect: effect?.name ?? null, params };
  });
  return {
    name: readText(buf, OFFSET_NAME),
    author: readText(buf, OFFSET_AUTHOR),
    blocks,
    checksumOk: buf.readUInt16BE(OFFSET_CHECKSUM) === checksum(buf),
  };
}

/**
 * Decode the Dual Chain routing of a preset, or null for a single chain one (mode 0 or 1). Returns { chain, start, split, end, blend, align,
 * inverted }; throws for a mode it cannot represent, a CHAIN word that is not valid, send/return/mode bytes that disagree with it, or a
 * chain order that is not a permutation of the 11 blocks.
 */
export function decodeRouting(buf) {
  if (buf.length !== FILE_SIZE || buf.toString('ascii', 0, 4) !== 'TSRP') throw new Error('not a 1224-byte GP-200 user preset');
  const mode = buf[OFFSET_MODE];
  if (mode === 0 || mode === 1) return null;
  const fail = (msg) => { throw new Error(`routing: ${msg}`); };
  if (mode < DUAL_MODE || mode > DUAL_MODE + SLOT_MODULES.length) fail(`mode 0x${mode.toString(16)} is not supported`);
  const chain = [...buf.subarray(OFFSET_ROUTING, OFFSET_ROUTING + SLOT_MODULES.length)];
  if (new Set(chain).size !== SLOT_MODULES.length || chain.some((module) => module >= SLOT_MODULES.length)) fail('the chain order is not a permutation of the 11 blocks');
  const vol = BLOCK_START + (SLOT_MODULES.length - 1) * BLOCK_SIZE + PARAMS_OFFSET;
  const word = buf.readUInt32LE(vol + CHAIN_WORD * 4);
  const blend = buf.readFloatLE(vol + BLEND_WORD * 4);
  if ((word & 0xfff00000) >>> 0 !== CHAIN_BASE) fail(`VOL word 13 0x${word.toString(16)} is not a CHAIN word`);
  const config = { start: (word >> 8) & 15, split: (word >> 12) & 15, end: (word >> 16) & 15, align: (word & 127) - 32, inverted: (word & 128) !== 0 };
  if (!(config.start <= config.split && config.split <= config.end && config.end <= SLOT_MODULES.length && config.align >= ALIGN.min && config.align <= ALIGN.max
    && Number.isFinite(blend) && blend >= BLEND.min && blend <= BLEND.max)) fail('the CHAIN word is out of range');
  if (buf[OFFSET_SEND] !== config.start || buf[OFFSET_RETURN] !== config.end || (mode & 15) !== config.split) {
    fail('send, return and mode bytes disagree with the CHAIN word');
  }
  return { chain, ...config, blend: Math.round(blend * 1e4) / 1e4 };
}
