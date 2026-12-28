#!/usr/bin/env node
// Build GP-200 .prst files and a Markdown guide from a song spec.
// Usage: node tools/build.mjs <spec.json> [--out <dir>]
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { basename, join } from 'node:path';
import { buildPreset, decodePreset, resolveBlock, SLOT_MODULES } from './lib/prst.mjs';
import { SC10_CAPACITY, songSceneSize } from './lib/scenes.mjs';

const USAGE = 'Usage: node tools/build.mjs <spec.json> [--out <dir>]';

function parseArgs(argv) {
  const args = { spec: null, out: null };
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--out') args.out = argv[++i];
    else if (argv[i] === '--help' || argv[i] === '-h') return { help: true };
    else if (!args.spec) args.spec = argv[i];
    else throw new Error(`unexpected argument "${argv[i]}"`);
  }
  if (!args.spec) throw new Error('missing <spec.json>');
  if (args.out === undefined) throw new Error('--out needs a directory');
  args.out ??= join('presets', basename(args.spec, '.json'));
  return args;
}

const CHANGE_FIELDS = ['on', 'params'];

/**
 * Validate a scene: { label, changes: { BLOCK: { on?, params? } } }, values absolute and relative to BASE.
 * Each changed block is merged over the song's BASE block and checked like a preset block.
 */
function checkScene(song, id, scene) {
  const fail = (msg) => { throw new Error(`scene ${id}: ${msg}`); };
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

function formatParams(block) {
  const entries = Object.entries(block.params);
  return entries.length ? entries.map(([k, v]) => `${k} ${v}`).join(', ') : '-';
}

function guide(spec, built) {
  const lines = [
    `# ${spec.artist} - GP-200 presets`,
    '',
    ...spec.notes.map((n) => `- ${n}`),
    '',
    '## Scenes (Custom firmware 0.8.4)',
    '',
    'Custom 0.8.4 supports up to eight captured scenes A-H plus the saved BASE preset.',
    '- Layout: FS5-FS8 tap selects A-D; FS1-FS4 tap selects E-H. Hold FS3 or FS4 for Capture.',
    '- Capture: set the sound, hold Capture for 2 seconds, tap the destination, then release. For A-D use FS4 then FS5-FS8; for E-G use FS4 then FS1-FS3; for H use FS3 then FS4.',
    '- Scenes share the preset storage and chain. Keep changes small: a capture with many parameter changes can silently fail to fit, so recheck it after reloading.',
    '- These guides list only research-documented scenes A-D. E-H remain free for your own variations.',
    '',
  ];
  for (const { song, file, decoded, sceneBytes } of built) {
    lines.push(`## ${song.song}`, '');
    lines.push(`- File: \`${file}\` (patch name \`${decoded.name}\`)`);
    lines.push(`- Album: ${song.album}`, `- Approx. tempo: ${song.bpm} BPM`, `- Guitar: ${song.guitar}`, '');
    lines.push('| Block | Effect | On | Settings |', '| --- | --- | --- | --- |');
    for (const b of decoded.blocks) lines.push(`| ${b.module} | ${b.effect} | ${b.on ? 'on' : 'off'} | ${formatParams(b)} |`);
    lines.push('', '**Documented scenes (Custom firmware):** BASE is the saved preset.', '');
    if (sceneBytes !== null) lines.push(`- Scene memory (estimate): ${sceneBytes} of ${SC10_CAPACITY} bytes`);
    for (const [scene, { label }] of Object.entries(song.scenes)) lines.push(`- Scene ${scene}: ${label}`);
    lines.push('');
  }
  return lines.join('\n');
}

function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.help) {
    console.log(USAGE);
    return;
  }
  const spec = JSON.parse(readFileSync(args.spec, 'utf8'));
  const template = readFileSync(new URL('./data/template.prst', import.meta.url));
  // Build everything in memory first so an invalid song writes no files.
  const built = spec.songs.map((song) => {
    try {
      const buf = buildPreset({ template, name: song.name, author: spec.author, blocks: song.blocks });
      for (const key of Object.keys(song.blocks)) {
        if (!SLOT_MODULES.includes(key)) throw new Error(`unknown block ${key}`);
      }
      for (const [id, scene] of Object.entries(song.scenes ?? {})) checkScene(song, id, scene);
      const sceneBytes = songSceneSize(song);
      if (sceneBytes !== null && sceneBytes > SC10_CAPACITY) {
        throw new Error(`scene memory estimate ${sceneBytes} bytes exceeds ${SC10_CAPACITY} (SC10, four scenes)`);
      }
      return { song, buf, file: `${song.file}.prst`, decoded: decodePreset(buf), sceneBytes };
    } catch (err) {
      throw new Error(`${song.file}: ${err.message}`);
    }
  });
  mkdirSync(args.out, { recursive: true });
  for (const { buf, file } of built) writeFileSync(join(args.out, file), buf);
  writeFileSync(join(args.out, 'README.md'), guide(spec, built));
  console.log(`Wrote ${built.length} presets and README.md to ${args.out}`);
}

try {
  main();
} catch (err) {
  console.error(`error: ${err.message}`);
  console.error(USAGE);
  process.exitCode = 1;
}
