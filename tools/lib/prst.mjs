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
const OFFSET_ROUTING = 0x94;
const BLOCK_START = 0xa0;
const BLOCK_SIZE = 72;
const PARAMS_OFFSET = 12;
const PARAM_SLOTS = 15;
const OFFSET_CHECKSUM = 0x4c6;
const CAB_MODULE_BYTE = 0x0a;
// Undocumented CAB slots the device always writes for an untouched cab.
const CAB_HIDDEN_DEFAULTS = [[0, 1], [2, 30], [3, 15], [4, 60]];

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
 * @param {{template: Buffer, name: string, author: string, blocks: Record<string, {effect: string, on: boolean, params?: Record<string, number>}>}} spec
 * @returns {Buffer}
 */
export function buildPreset({ template, name, author, blocks }) {
  if (!template || template.length !== FILE_SIZE || template.toString('ascii', 0, 4) !== 'TSRP') {
    throw new Error('template must be a 1224-byte GP-200 user preset');
  }
  const resolved = SLOT_MODULES.map((module) => {
    if (!blocks?.[module]) throw new Error(`missing block ${module}`);
    return resolveBlock(module, blocks[module]);
  });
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
