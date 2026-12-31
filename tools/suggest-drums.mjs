#!/usr/bin/env node
// Ask an AI model for a drum pattern that fits a song or a genre, validate it with the library rules and write it to the drum library.
// Usage: node tools/suggest-drums.mjs "<song - artist>|<genre>" [--bpm N] [--meter 4/4] [--bars N]
//        [--provider gemini|claude|openai|prompt] [--model <id>] [--response <file>] [--out <file>]
// The pattern is a presets/drums/*.json file (tools/lib/drums.mjs); the default --out is presets/drums/ai/<name>.json, never overwritten.
import { existsSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname } from 'node:path';
import { parseDraft } from './lib/draft.mjs';
import { ask, MAX_ATTEMPTS, PROVIDERS } from './lib/ai.mjs';
import { CLAUDE_DRUM_SCHEMA, drumPrompt, DRUM_SCHEMA, toPattern } from './lib/drum-prompt.mjs';
import { checkDrumPattern, LIMITS } from './lib/drums.mjs';
import { repairPrompt } from './lib/prompt.mjs';

const USAGE =
  'Usage: node tools/suggest-drums.mjs "<song - artist>|<genre>" [--bpm N] [--meter 4/4] [--bars N] [--provider gemini|claude|openai|prompt] [--model <id>] [--response <file>] [--out <file>]';
const FLAGS = ['--bpm', '--meter', '--bars', '--provider', '--model', '--response', '--out'];

function whole(text, flag, [min, max]) {
  if (!/^[0-9]+$/.test(text) || Number(text) < min || Number(text) > max) throw new Error(`${flag} must be a whole number ${min}..${max}`);
  return Number(text);
}

function parseArgs(argv) {
  const args = { request: null, bpm: null, meter: null, bars: null, provider: null, model: null, response: null, out: null };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--help' || a === '-h') return { help: true };
    if (FLAGS.includes(a)) {
      if (argv[i + 1] === undefined) throw new Error(`${a} needs a value`);
      args[a.slice(2)] = argv[++i];
    } else if (a.startsWith('--')) throw new Error(`unknown option ${a}`);
    else if (!args.request) args.request = a;
    else throw new Error(`unexpected argument "${a}"`);
  }
  if (!args.request) throw new Error('missing "<song - artist>|<genre>"');
  if (args.request.length > LIMITS.textMax) throw new Error(`the request must be up to ${LIMITS.textMax} characters`);
  args.provider ??= 'gemini';
  if (!PROVIDERS[args.provider]) throw new Error(`unknown provider "${args.provider}"`);
  if (args.bpm !== null) args.bpm = whole(args.bpm, '--bpm', LIMITS.bpm);
  if (args.bars !== null) args.bars = whole(args.bars, '--bars', LIMITS.bars);
  if (args.meter !== null) {
    args.meter = args.meter.trim();
    const m = /^([0-9]{1,2})\/(4|8)$/.exec(args.meter);
    if (!m || Number(m[1]) < LIMITS.beats[0] || Number(m[1]) > LIMITS.beats[1]) {
      throw new Error('--meter must look like 4/4 or 6/8 (1-12 beats of quarter or eighth notes)');
    }
  }
  if (args.response && args.provider !== 'prompt') throw new Error('--response needs --provider prompt');
  args.model ??= PROVIDERS[args.provider].model;
  return args;
}

/** One model answer text -> the validated library pattern; throws with the validator message. */
const check = (text, wanted) => toPattern(parseDraft(text), wanted);

const slug = (name) => name.replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '').toLowerCase() || 'ai-pattern';

async function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.help) {
    console.log(USAGE);
    return;
  }
  // Refuse an existing --out before any billed request.
  if (args.out && existsSync(args.out)) throw new Error(`${args.out} already exists; choose another --out`);
  const wanted = { bpm: args.bpm ?? undefined, meter: args.meter ?? undefined, bars: args.bars ?? undefined };
  const prompt = drumPrompt(args.request, wanted);

  if (args.provider === 'prompt' && !args.response) {
    process.stdout.write(`${prompt}\n\nJSON schema:\n${JSON.stringify(DRUM_SCHEMA, null, 2)}\n`);
    return;
  }

  let result;
  let attempts = 0;
  if (args.provider === 'prompt') {
    attempts = 1;
    result = check(readFileSync(args.response, 'utf8'), wanted);
  } else {
    const keyName = PROVIDERS[args.provider].key;
    const key = process.env[keyName];
    if (!key) throw new Error(`${keyName} is not set`);
    let text = prompt;
    let lastError = null;
    while (!result && attempts < MAX_ATTEMPTS) {
      attempts++;
      const answer = await ask[args.provider]({ model: args.model, key, text, schema: DRUM_SCHEMA, claudeSchema: CLAUDE_DRUM_SCHEMA, schemaName: 'gp200_drum_pattern' });
      try {
        result = check(answer, wanted);
      } catch (err) {
        lastError = err.message;
        text = repairPrompt(prompt, answer, lastError);
      }
    }
    if (!result) throw new Error(`AI drum pattern still invalid after ${MAX_ATTEMPTS} attempts: ${lastError}`);
  }

  const { steps, ...rest } = result.pattern;
  const pattern = { ...rest, request: args.request, provider: args.provider, model: args.model, steps };
  checkDrumPattern(pattern); // the provenance fields (request, provider, model) are part of the file
  const out = args.out ?? `presets/drums/ai/${slug(pattern.name)}.json`;
  mkdirSync(dirname(out), { recursive: true });
  try {
    // wx: never replace a file (or follow a symlink) that appeared since the start.
    writeFileSync(out, `${JSON.stringify(pattern, null, 2)}\n`, { flag: 'wx' });
  } catch (err) {
    if (err.code === 'EEXIST') throw new Error(`${out} already exists; choose another --out`);
    throw err;
  }
  console.log(`Wrote AI drum pattern "${pattern.name}" to ${out} (${args.provider}, ${args.model}, ${attempts} attempt${attempts === 1 ? '' : 's'})`);
}

main().catch((err) => {
  console.error(`error: ${err.message}`);
  console.error(USAGE);
  process.exitCode = 1;
});
