#!/usr/bin/env node
// Ask an AI model for a GP-200 preset draft of a song, validate it with the build rules and write a song spec.
// Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>]
//        [--youtube <url>] [--audio <file>] [--section <m:ss-m:ss>] [--response <file>] [--out <spec.json>]
//        node tools/suggest.mjs --refine <spec.json> "<feedback>" [--provider ...] [--out <spec.json>]
import { existsSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname, extname } from 'node:path';
import { check } from './lib/draft.mjs';
import { basePrompt, CLAUDE_SCHEMA, DRAFT_SCHEMA, refinePrompt, repairPrompt, toDraft } from './lib/prompt.mjs';
import { ask, MAX_ATTEMPTS, PROVIDERS } from './lib/ai.mjs';
import { decodeAudio, describeFeatures, measureAudio, parseSection, sectionWav } from './lib/audio.mjs';

const USAGE =
  'Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>] [--youtube <url>] [--audio <file>] [--section <m:ss-m:ss>] [--response <file>] [--out <spec.json>]\n       node tools/suggest.mjs --refine <spec.json> "<feedback>" [--provider ...] [--model <id>] [--response <file>] [--out <spec.json>]';
// Gemini caps the whole inline request at 20 MB; base64 adds a third, and the prompt needs room too.
const MAX_INLINE_AUDIO = 14 * 1024 * 1024;
const AUTHOR = 'gp200-presets';

const AUDIO_TYPES = { '.mp3': 'audio/mpeg', '.wav': 'audio/wav', '.m4a': 'audio/m4a', '.aac': 'audio/aac', '.flac': 'audio/flac', '.ogg': 'audio/ogg' };

function parseArgs(argv) {
  const args = { request: null, provider: null, model: null, youtube: null, audio: null, section: null, response: null, out: null, refine: null };
  const value = (i, flag) => {
    if (argv[i + 1] === undefined) throw new Error(`${flag} needs a value`);
    return argv[i + 1];
  };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--help' || a === '-h') return { help: true };
    if (['--provider', '--model', '--youtube', '--audio', '--section', '--response', '--out', '--refine'].includes(a)) {
      args[a.slice(2)] = value(i, a);
      i++;
    } else if (a.startsWith('--')) throw new Error(`unknown option ${a}`);
    else if (!args.request) args.request = a;
    else throw new Error(`unexpected argument "${a}"`);
  }
  if (!args.request) throw new Error(args.refine ? 'missing "<feedback>"' : 'missing "<song - artist>"');
  if (args.refine && (args.audio || args.youtube || args.section)) throw new Error('--refine cannot be combined with --audio, --youtube or --section');
  args.provider ??= 'gemini';
  if (!PROVIDERS[args.provider]) throw new Error(`unknown provider "${args.provider}"`);
  if (args.youtube && args.audio) throw new Error('use --youtube or --audio, not both');
  if (args.youtube && args.provider !== 'gemini') throw new Error('--youtube needs --provider gemini');
  if (args.section && !args.youtube && !args.audio) throw new Error('--section needs --audio or --youtube');
  if (args.section) parseSection(args.section);
  if (args.response && args.provider !== 'prompt') throw new Error('--response needs --provider prompt');
  args.model ??= PROVIDERS[args.provider].model;
  return args;
}

/**
 * Measure the local recording (or its section) with code; Gemini also gets the same section as WAV to listen to.
 * Returns { part, measured, features } where part is the model input (or null).
 */
function recordingFor(args) {
  const section = args.section ? parseSection(args.section) : null;
  if (args.youtube) {
    const part = { type: 'video', uri: args.youtube };
    return { part, measured: args.section ? `Focus on ${args.section} of the video.` : null, features: null };
  }
  if (!args.audio) return { part: null, measured: null, features: null };
  if (!AUDIO_TYPES[extname(args.audio).toLowerCase()]) {
    throw new Error(`unsupported audio type ${extname(args.audio) || '(none)'}; use ${Object.keys(AUDIO_TYPES).join(' ')}`);
  }
  const features = measureAudio(decodeAudio(args.audio, section));
  const measured = describeFeatures(features, args.section);
  if (args.provider !== 'gemini') return { part: null, measured, features };
  const wav = sectionWav(args.audio, section);
  if (wav.length > MAX_INLINE_AUDIO) throw new Error('the audio section is over 14 MB as WAV; use a shorter --section');
  return { part: { type: 'audio', data: wav.toString('base64'), mime_type: 'audio/wav' }, measured, features };
}

// ---------- refine ----------

function readRefine(path) {
  let spec;
  try {
    spec = JSON.parse(readFileSync(path, 'utf8'));
  } catch {
    throw new Error(`could not read ${path}`);
  }
  const count = Array.isArray(spec?.songs) ? spec.songs.length : 0;
  if (count !== 1) throw new Error(`--refine needs a spec with one song (${path} has ${count})`);
  return { spec, song: spec.songs[0] };
}

/** Next free "<name>-rN.json" next to the refined file, chosen before any billed request. */
function nextRefinePath(path) {
  const base = path.replace(/\.json$/i, '').replace(/-r\d+$/, '');
  for (let n = 1; ; n++) if (!existsSync(`${base}-r${n}.json`)) return `${base}-r${n}.json`;
}

// ---------- main ----------

async function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.help) {
    console.log(USAGE);
    return;
  }
  // Refuse an existing --out before any billed request.
  if (args.out && existsSync(args.out)) throw new Error(`${args.out} already exists; choose another --out`);
  const template = readFileSync(new URL('./data/template.prst', import.meta.url));
  const recording = recordingFor(args);
  const original = args.refine ? readRefine(args.refine) : null;
  const request = original ? original.song.source?.request ?? `${original.song.song ?? original.song.name} - ${original.spec.artist}` : args.request;
  const draftNotes = original ? original.spec.notes?.filter((n) => !/^AI draft \(/.test(n)).join(' ') : null;
  const prompt = original
    ? refinePrompt(basePrompt(request, false, null), toDraft(original.song, draftNotes), args.request)
    : basePrompt(request, Boolean(recording.part || recording.features), recording.measured);
  const fixedOut = args.out ?? (original ? nextRefinePath(args.refine) : null);

  if (args.provider === 'prompt' && !args.response) {
    process.stdout.write(`${prompt}\n\nJSON schema:\n${JSON.stringify(DRAFT_SCHEMA, null, 2)}\n`);
    return;
  }

  let song;
  let attempts = 0;
  if (args.provider === 'prompt') {
    attempts = 1;
    song = check(readFileSync(args.response, 'utf8'), template);
  } else {
    const keyName = PROVIDERS[args.provider].key;
    const key = process.env[keyName];
    if (!key) throw new Error(`${keyName} is not set`);
    let text = prompt;
    let lastError = null;
    while (!song && attempts < MAX_ATTEMPTS) {
      attempts++;
      const answer = await ask[args.provider]({ model: args.model, key, text, recording: recording.part, schema: DRAFT_SCHEMA, claudeSchema: CLAUDE_SCHEMA, schemaName: 'gp200_song' });
      try {
        song = check(answer, template);
      } catch (err) {
        lastError = err.message;
        text = repairPrompt(prompt, answer, lastError);
      }
    }
    if (!song) throw new Error(`AI draft still invalid after ${MAX_ATTEMPTS} attempts: ${lastError}`);
  }

  const out = fixedOut ?? `presets/songs/ai/${song.file}.json`;
  const { notes, ...rest } = song;
  rest.source = { ...(original?.song.source ?? {}), type: 'ai-draft', provider: args.provider, model: args.model, request };
  if (original) Object.assign(rest.source, { refinedFrom: args.refine, feedback: args.request });
  if (args.youtube || args.audio) rest.source.recording = args.youtube ?? args.audio;
  if (args.section) rest.source.section = args.section;
  if (recording.features) rest.source.features = recording.features;
  const spec = {
    artist: original?.spec.artist ?? (request.includes(' - ') ? request.split(' - ').slice(1).join(' - ') : 'AI draft'),
    author: AUTHOR,
    notes: [`AI draft (${args.provider}, ${args.model}): not researched. Check the tone by ear before using it live.`, ...(notes ? [notes] : [])],
    songs: [rest],
  };
  mkdirSync(dirname(out), { recursive: true });
  try {
    // wx: never replace a file (or follow a symlink) that appeared since the start.
    writeFileSync(out, `${JSON.stringify(spec, null, 2)}\n`, { flag: 'wx' });
  } catch (err) {
    if (err.code === 'EEXIST') throw new Error(`${out} already exists; choose another --out`);
    throw err;
  }
  console.log(`Wrote ${original ? 'refined' : 'AI'} draft "${song.name}" to ${out} (${args.provider}, ${args.model}, ${attempts} attempt${attempts === 1 ? '' : 's'})`);
}

main().catch((err) => {
  console.error(`error: ${err.message}`);
  console.error(USAGE);
  process.exitCode = 1;
});
