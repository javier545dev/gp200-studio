import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { buildPreset, decodePreset, SLOT_MODULES } from '../tools/lib/prst.mjs';

const template = readFileSync(new URL('../tools/data/template.prst', import.meta.url));

/** Minimal valid spec: every slot present, only AMP/CAB/VOL active. */
function baseBlocks() {
  return {
    PRE: { effect: 'COMP', on: false },
    WAH: { effect: 'V-Wah', on: false },
    DST: { effect: 'Green OD', on: false },
    AMP: { effect: 'J-120 CL', on: true, params: { Gain: 40, Bright: 1 } },
    NR: { effect: 'Gate 2', on: false },
    CAB: { effect: 'J-120', on: true },
    EQ: { effect: 'Guitar EQ 1', on: false },
    MOD: { effect: 'G-Chorus', on: true, params: { Depth: 45, Rate: 0.8 } },
    DLY: { effect: 'Ping Pong', on: true, params: { Mix: 15, Time: 250, Feedback: 30 } },
    RVB: { effect: 'Room', on: true },
    VOL: { effect: 'Volume', on: true, params: { Volume: 85 } },
  };
}

function build(overrides = {}) {
  return buildPreset({ template, name: 'Test Tone', author: 'tester', blocks: baseBlocks(), ...overrides });
}

function checksumOf(buf) {
  let sum = 0;
  for (let i = 0; i < 0x4c6; i++) sum += buf[i];
  return sum & 0xffff;
}

test('builds a 1224-byte file with magic, device id and a valid BE16 checksum', () => {
  const buf = build();
  assert.equal(buf.length, 1224);
  assert.equal(buf.toString('ascii', 0, 4), 'TSRP');
  assert.equal(buf.toString('ascii', 0x10, 0x14), '2-PG');
  assert.equal(buf.readUInt16BE(0x4c6), checksumOf(buf));
  assert.equal(decodePreset(buf).checksumOk, true);
});

test('writes name and author, zero-filling the rest of each 16-byte field', () => {
  const decoded = decodePreset(build());
  assert.equal(decoded.name, 'Test Tone');
  assert.equal(decoded.author, 'tester');
  const buf = build();
  assert.deepEqual([...buf.subarray(0x44 + 9, 0x54)], Array(7).fill(0));
});

test('round-trips every block in slot order with effect, active flag and params', () => {
  const decoded = decodePreset(build());
  assert.deepEqual(decoded.blocks.map((b) => b.module), SLOT_MODULES);
  const amp = decoded.blocks[3];
  assert.equal(amp.effect, 'J-120 CL');
  assert.equal(amp.on, true);
  assert.deepEqual(amp.params, { Gain: 40, Bass: 50, Middle: 50, Treble: 50, Bright: 1 });
  assert.equal(decoded.blocks[0].on, false);
  assert.ok(Math.abs(decoded.blocks[7].params.Rate - 0.8) < 1e-6);
});

test('maps params by name to their real index, not by listing order (Ping Pong)', () => {
  const buf = build();
  const base = 0xa0 + 8 * 72 + 12;
  assert.equal(buf.readFloatLE(base + 0), 15); // Mix idx 0
  assert.equal(buf.readFloatLE(base + 4), 30); // Feedback idx 1
  assert.equal(buf.readFloatLE(base + 8), 250); // Time idx 2
});

test('fills CAB hidden device defaults and identity routing', () => {
  const buf = build();
  const cab = 0xa0 + 5 * 72 + 12;
  assert.deepEqual([0, 2, 3, 4].map((i) => buf.readFloatLE(cab + i * 4)), [1, 30, 15, 60]);
  assert.deepEqual([...buf.subarray(0x94, 0x9f)], [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
});

test('keeps the template controller region (EXP 1 -> volume) untouched', () => {
  const buf = build();
  assert.deepEqual(buf.subarray(0x3b8, 0x4c6), template.subarray(0x3b8, 0x4c6));
});

const rejections = [
  ['unknown effect', { blocks: { ...baseBlocks(), MOD: { effect: 'Nope', on: true } } }, /MOD: unknown effect "Nope"/],
  ['effect not allowed in slot', { blocks: { ...baseBlocks(), MOD: { effect: 'Hall', on: true } } }, /MOD: effect "Hall" is not available in this block/],
  ['unknown param', { blocks: { ...baseBlocks(), RVB: { effect: 'Room', on: true, params: { Size: 3 } } } }, /RVB Room: unknown param "Size"/],
  ['knob out of range', { blocks: { ...baseBlocks(), AMP: { effect: 'J-120 CL', on: true, params: { Gain: 101 } } } }, /AMP J-120 CL: Gain=101 outside 0\.\.100/],
  ['invalid switch option', { blocks: { ...baseBlocks(), AMP: { effect: 'J-120 CL', on: true, params: { Bright: 2 } } } }, /AMP J-120 CL: Bright=2 is not one of 0, 1/],
  ['missing slot', { blocks: (({ EQ, ...rest }) => rest)(baseBlocks()) }, /missing block EQ/],
  ['name longer than 16', { name: 'A'.repeat(17) }, /name must be 1-16 printable ASCII characters/],
  ['non-ASCII name', { name: 'Canción' }, /name must be 1-16 printable ASCII characters/],
];

for (const [label, overrides, message] of rejections) {
  test(`rejects ${label}`, () => {
    assert.throws(() => build(overrides), message);
  });
}

test('resolves names shared by two modules using the slot (Dark Twin amp vs cab)', () => {
  const blocks = { ...baseBlocks(), AMP: { effect: 'Dark Twin', on: true }, CAB: { effect: 'Dark Twin', on: true } };
  const decoded = decodePreset(build({ blocks }));
  assert.equal(decoded.blocks[3].effectId, 0x07000004);
  assert.equal(decoded.blocks[5].effectId, 0x0a000012);
});
