#!/usr/bin/env node
// Build GP-200 .prst files and a Markdown guide from a song spec.
// Usage: node tools/build.mjs <spec.json> [--out <dir>]
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { basename, join } from 'node:path';
import { SC10_CAPACITY } from './lib/scenes.mjs';
import { buildSong } from './lib/song.mjs';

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

function formatParams(block) {
  const entries = Object.entries(block.params);
  return entries.length ? entries.map(([k, v]) => `${k} ${v}`).join(', ') : '-';
}

/** The guide lines of a song's Dual Chain: both paths, the values and the live-only pan. */
function routingLines(routing) {
  const blocks = (names) => (names.length ? names.join(' ') : '-');
  const phase = routing.inverted ? 'path B phase inverted' : 'phase normal';
  const lines = [
    `- Dual Chain (Custom firmware): before the split ${blocks(routing.pre)} · path A ${blocks(routing.a)} · path B ${blocks(routing.b)} · after the merge ${blocks(routing.post)}`,
    `- Dual Chain values: BLEND ${routing.blend} (0 = path A, 100 = path B), ALIGN ${routing.align}, ${phase}`,
  ];
  if (routing.pan) lines.push(`- Live pan (not stored in the preset; load_song sets it when this preset is the active one): A ${routing.pan.a}, B ${routing.pan.b}`);
  return lines;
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
  for (const { song, file, decoded, sceneBytes, routing, drums } of built) {
    lines.push(`## ${song.song}`, '');
    lines.push(`- File: \`${file}\` (patch name \`${decoded.name}\`)`);
    lines.push(`- Album: ${song.album}`, `- Approx. tempo: ${song.bpm} BPM`, `- Guitar: ${song.guitar}`);
    if (routing) lines.push(...routingLines(routing));
    if (drums) lines.push(`- Drums: pattern ${drums.pattern} "${drums.name}" at ${drums.bpm} BPM (load_song leaves the pedal on it)`);
    if (song.source?.type === 'unverified-draft') lines.push(`- **Unverified draft:** ${song.source.note}`);
    lines.push('');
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
      return { song, file: `${song.file}.prst`, ...buildSong(song, { template, author: spec.author }) };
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
