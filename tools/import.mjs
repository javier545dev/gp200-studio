#!/usr/bin/env node
// Turn GP-200 .prst files into a song spec (the inverse of tools/build.mjs) and print it as JSON.
// Usage: node tools/import.mjs <file.prst>... [--artist <name>]
import { readFileSync } from 'node:fs';
import { basename } from 'node:path';
import { decodePreset, decodeRouting, resolveRouting, SLOT_MODULES } from './lib/prst.mjs';

const USAGE = 'Usage: node tools/import.mjs <file.prst>... [--artist <name>]';

function parseArgs(argv) {
  const args = { files: [], artist: 'Imported' };
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--artist') {
      args.artist = argv[++i];
      if (!args.artist) throw new Error('--artist needs a name');
    } else if (argv[i] === '--help' || argv[i] === '-h') return { help: true };
    else args.files.push(argv[i]);
  }
  if (args.files.length === 0) throw new Error('missing <file.prst>');
  return args;
}

/** The song-spec `routing` of a Dual Chain preset (null for a single chain one), validated with the build rules so it rebuilds. */
function importRouting(buf) {
  const dual = decodeRouting(buf);
  if (!dual) return null;
  const names = dual.chain.map((slot) => SLOT_MODULES[slot]);
  const routing = {
    mode: 'dual',
    pre: names.slice(0, dual.start),
    a: names.slice(dual.start, dual.split),
    b: names.slice(dual.split, dual.end),
    post: names.slice(dual.end),
    blend: dual.blend,
    align: dual.align,
    inverted: dual.inverted,
  };
  resolveRouting(routing);
  return routing;
}

/** Decode one preset into a song entry; song details the file does not hold are left for the user to fill. */
function importPreset(path) {
  const label = basename(path);
  try {
    const buf = readFileSync(path);
    const decoded = decodePreset(buf);
    if (!decoded.checksumOk) throw new Error('checksum mismatch');
    const blocks = {};
    for (const block of decoded.blocks) {
      if (!block.effect) throw new Error(`${block.module}: effect id 0x${block.effectId.toString(16).padStart(8, '0')} is not in the stock catalog`);
      blocks[block.module] = { effect: block.effect, on: block.on, params: block.params };
    }
    const routing = importRouting(buf);
    return { file: basename(path, '.prst'), name: decoded.name, song: decoded.name, album: '', bpm: null, guitar: '', blocks, ...(routing ? { routing } : {}), scenes: {} };
  } catch (err) {
    throw new Error(`${label}: ${err.message}`);
  }
}

function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.help) {
    console.log(USAGE);
    return;
  }
  // Decode every file before printing so a bad file produces no partial output.
  const songs = args.files.map(importPreset);
  const spec = { artist: args.artist, author: 'gp200-presets', notes: [`Imported from ${songs.length} .prst file(s).`], songs };
  process.stdout.write(`${JSON.stringify(spec, null, 2)}\n`);
}

try {
  main();
} catch (err) {
  console.error(`error: ${err.message}`);
  console.error(USAGE);
  process.exitCode = 1;
}
