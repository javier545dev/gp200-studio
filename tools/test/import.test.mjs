import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const build = fileURLToPath(new URL('../build.mjs', import.meta.url));
const importer = fileURLToPath(new URL('../import.mjs', import.meta.url));
const spec = fileURLToPath(new URL('../../presets/songs/the-1975.json', import.meta.url));
const USAGE = 'Usage: node tools/import.mjs <file.prst>... [--artist <name>]';

const node = (...args) => spawnSync(process.execPath, args, { encoding: 'utf8' });

test('importing generated presets and rebuilding them gives byte-identical files', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-import-'));
  const first = join(dir, 'first');
  assert.equal(node(build, spec, '--out', first).status, 0);
  const files = readdirSync(first).filter((f) => f.endsWith('.prst')).sort();

  const res = node(importer, ...files.map((f) => join(first, f)), '--artist', 'The 1975');
  assert.equal(res.status, 0, res.stderr);
  assert.equal(res.stderr, '');
  const imported = JSON.parse(res.stdout);
  assert.equal(imported.artist, 'The 1975');
  assert.equal(imported.songs.length, files.length);
  assert.deepEqual(imported.songs.map((s) => s.file), files.map((f) => f.replace(/\.prst$/, '')));

  const original = JSON.parse(readFileSync(spec, 'utf8')).songs[0];
  assert.equal(imported.songs[0].name, original.name);
  assert.equal(imported.songs[0].blocks.AMP.effect, original.blocks.AMP.effect);
  assert.equal(imported.songs[0].blocks.AMP.params.Gain, original.blocks.AMP.params.Gain);

  const importedSpec = join(dir, 'imported.json');
  writeFileSync(importedSpec, res.stdout);
  const second = join(dir, 'second');
  const rebuilt = node(build, importedSpec, '--out', second);
  assert.equal(rebuilt.status, 0, rebuilt.stderr);
  for (const f of files) assert.deepEqual(readFileSync(join(second, f)), readFileSync(join(first, f)), f);
});

test('a file that is not a GP-200 preset fails with a clear message and no output', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-import-'));
  const bad = join(dir, 'notes.prst');
  writeFileSync(bad, 'hello');
  const res = node(importer, bad);
  assert.equal(res.status, 1);
  assert.equal(res.stdout, '');
  assert.equal(res.stderr, `error: notes.prst: not a 1224-byte GP-200 user preset\n${USAGE}\n`);
});

test('a preset with a bad checksum fails instead of importing corrupted data', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-import-'));
  assert.equal(node(build, spec, '--out', dir).status, 0);
  const file = join(dir, '01-Chocolate.prst');
  const bytes = readFileSync(file);
  bytes[0xb0] ^= 0xff;
  writeFileSync(file, bytes);
  const res = node(importer, file);
  assert.equal(res.status, 1);
  assert.equal(res.stdout, '');
  assert.equal(res.stderr, `error: 01-Chocolate.prst: checksum mismatch\n${USAGE}\n`);
});

test('an effect outside the stock catalog (Custom firmware) fails with the block and effect id', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-import-'));
  assert.equal(node(build, spec, '--out', dir).status, 0);
  const file = join(dir, '01-Chocolate.prst');
  const bytes = readFileSync(file);
  bytes.writeUInt32LE(0xdeadbeef, 0xa0 + 3 * 72 + 8); // AMP effect id
  let sum = 0;
  for (let i = 0; i < 0x4c6; i++) sum += bytes[i];
  bytes.writeUInt16BE(sum & 0xffff, 0x4c6);
  writeFileSync(file, bytes);
  const res = node(importer, file);
  assert.equal(res.status, 1);
  assert.equal(res.stdout, '');
  assert.equal(res.stderr, `error: 01-Chocolate.prst: AMP: effect id 0xdeadbeef is not in the stock catalog\n${USAGE}\n`);
});

test('missing arguments print usage and exit 1', () => {
  const res = node(importer);
  assert.equal(res.status, 1);
  assert.equal(res.stderr, `error: missing <file.prst>\n${USAGE}\n`);
});
