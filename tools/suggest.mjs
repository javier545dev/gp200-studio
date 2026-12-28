#!/usr/bin/env node
// Ask an AI model for a GP-200 preset draft of a song, validate it with the build rules and write a song spec.
// Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>]
//        [--youtube <url>] [--audio <file>] [--response <file>] [--out <spec.json>]
import { existsSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname, extname } from 'node:path';
import { SLOT_MODULES } from './lib/prst.mjs';
import { buildSong } from './lib/song.mjs';

const USAGE =
  'Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>] [--youtube <url>] [--audio <file>] [--response <file>] [--out <spec.json>]';
const MAX_ATTEMPTS = 3;
const MAX_INLINE_AUDIO = 20 * 1024 * 1024;
const AUTHOR = 'gp200-presets';

// Defaults follow each provider's current documentation (2026-12); override with --model.
const PROVIDERS = {
  gemini: { key: 'GEMINI_API_KEY', model: 'gemini-helium', base: 'https://generativelanguage.googleapis.com/v1beta' },
  claude: { key: 'ANTHROPIC_API_KEY', model: 'claude-opus-5-6', base: 'https://api.anthropic.com/v1' },
  openai: { key: 'OPENAI_API_KEY', model: 'gpt-6.3-astra', base: 'https://api.openai.com/v1' },
  prompt: { key: null, model: 'manual', base: null },
};
const AUDIO_TYPES = { '.mp3': 'audio/mpeg', '.wav': 'audio/wav', '.m4a': 'audio/mp4', '.aac': 'audio/aac', '.flac': 'audio/flac', '.ogg': 'audio/ogg' };

function parseArgs(argv) {
  const args = { request: null, provider: null, model: null, youtube: null, audio: null, response: null, out: null };
  const value = (i, flag) => {
    if (argv[i + 1] === undefined) throw new Error(`${flag} needs a value`);
    return argv[i + 1];
  };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--help' || a === '-h') return { help: true };
    if (['--provider', '--model', '--youtube', '--audio', '--response', '--out'].includes(a)) {
      args[a.slice(2)] = value(i, a);
      i++;
    } else if (a.startsWith('--')) throw new Error(`unknown option ${a}`);
    else if (!args.request) args.request = a;
    else throw new Error(`unexpected argument "${a}"`);
  }
  if (!args.request) throw new Error('missing "<song - artist>"');
  args.provider ??= 'gemini';
  if (!PROVIDERS[args.provider]) throw new Error(`unknown provider "${args.provider}"`);
  if ((args.youtube || args.audio) && args.provider !== 'gemini') throw new Error('--youtube and --audio need --provider gemini');
  if (args.response && args.provider !== 'prompt') throw new Error('--response needs --provider prompt');
  args.model ??= PROVIDERS[args.provider].model;
  return args;
}

// ---------- prompt and schema ----------

const catalog = Object.values(JSON.parse(readFileSync(new URL('./data/effects.json', import.meta.url), 'utf8')));

function catalogText() {
  const param = (p) =>
    p.type === 'knob' ? `${p.name.trim()} ${p.min}..${p.max}` : `${p.name.trim()} {${p.options.map((o) => `${o.id}=${o.name}`).join(', ')}}`;
  return SLOT_MODULES.map((m) => {
    const effects = catalog.filter((e) => e.modules.includes(m)).map((e) => `  - ${e.name}: ${e.params.map(param).join('; ') || '(no params)'}`);
    return `${m}:\n${effects.join('\n')}`;
  }).join('\n');
}

const PARAM = {
  type: 'object',
  properties: { name: { type: 'string' }, value: { type: 'number' } },
  required: ['name', 'value'],
  additionalProperties: false,
};
const BLOCK = {
  type: 'object',
  properties: { effect: { type: 'string' }, on: { type: 'boolean' }, params: { type: 'array', items: PARAM } },
  required: ['effect', 'on', 'params'],
  additionalProperties: false,
};
export const DRAFT_SCHEMA = {
  type: 'object',
  properties: {
    file: { type: 'string' },
    name: { type: 'string' },
    song: { type: 'string' },
    album: { type: 'string' },
    bpm: { type: 'number' },
    guitar: { type: 'string' },
    notes: { type: 'string' },
    blocks: {
      type: 'object',
      properties: Object.fromEntries(SLOT_MODULES.map((m) => [m, BLOCK])),
      required: SLOT_MODULES,
      additionalProperties: false,
    },
    scenes: {
      type: 'array',
      maxItems: 4,
      items: {
        type: 'object',
        properties: {
          id: { type: 'string', enum: ['A', 'B', 'C', 'D'] },
          label: { type: 'string' },
          changes: {
            type: 'array',
            items: {
              type: 'object',
              properties: { block: { type: 'string', enum: SLOT_MODULES }, on: { type: ['boolean', 'null'] }, params: { type: 'array', items: PARAM } },
              required: ['block', 'on', 'params'],
              additionalProperties: false,
            },
          },
        },
        required: ['id', 'label', 'changes'],
        additionalProperties: false,
      },
    },
  },
  required: ['file', 'name', 'song', 'album', 'bpm', 'guitar', 'notes', 'blocks', 'scenes'],
  additionalProperties: false,
};

function basePrompt(request, hasRecording) {
  return [
    `Design a Valeton GP-200 preset that recreates the main guitar tone of: ${request}.`,
    hasRecording
      ? 'Listen to the attached recording and base the tone on what you hear (gain, EQ, modulation, delay, reverb), then refine it with what is known about the guitarist\'s gear.'
      : 'Base it on what is publicly known about the guitarist\'s gear and the recorded tone.',
    'Rules:',
    '- Use ONLY effect names and parameter names from the catalog below, in the block they are listed under, with values inside the shown ranges (or option ids for {…} params).',
    '- Return all 11 blocks PRE WAH DST AMP NR CAB EQ MOD DLY RVB VOL. Turn unused blocks off. Delay times are milliseconds from the song tempo.',
    '- name: 1-16 printable ASCII characters for the patch name. file: kebab-case file name without extension.',
    '- scenes: up to 4 (A-D) only for sections that clearly need a different sound, each with a short label "<section>: <changes>". Changes use absolute values and only blocks of this preset; keep each scene small.',
    '- notes: one or two sentences on the tone and how to play it. Do not invent facts; say when something is an approximation.',
    '- Answer with a single JSON object that matches the schema. No prose.',
    '',
    'Catalog (block: effect: param min..max; ...):',
    catalogText(),
  ].join('\n');
}

const repairPrompt = (prompt, previous, error) =>
  `${prompt}\n\nYour previous answer was:\n${previous}\n\nIt failed validation with: ${error}\nReturn the complete corrected JSON object.`;

// ---------- providers ----------

function endpoint(provider, path) {
  return `${process.env.GP200_AI_ENDPOINT ?? PROVIDERS[provider].base}/${path}`;
}

async function post(provider, url, headers, body) {
  let res;
  try {
    res = await fetch(url, { method: 'POST', headers: { 'content-type': 'application/json', ...headers }, body: JSON.stringify(body) });
  } catch (err) {
    throw new Error(`${provider} request failed: ${err.cause?.code ?? err.message}`);
  }
  if (!res.ok) throw new Error(`${provider} request failed: HTTP ${res.status}`);
  return res.json();
}

const ask = {
  async claude({ model, key, text }) {
    const data = await post('claude', endpoint('claude', 'messages'), { 'x-api-key': key, 'anthropic-version': '2026-10-21' }, {
      model,
      max_tokens: 16000,
      messages: [{ role: 'user', content: text }],
      output_config: { format: { type: 'json_schema', schema: DRAFT_SCHEMA } },
    });
    if (data.stop_reason === 'max_tokens' || data.stop_reason === 'refusal') throw new Error(`claude stopped: ${data.stop_reason}`);
    const blocks = (data.content ?? []).filter((b) => b.type === 'text');
    if (!blocks.length) throw new Error('claude returned no text');
    return blocks.at(-1).text;
  },
  async openai({ model, key, text }) {
    const data = await post('openai', endpoint('openai', 'responses'), { authorization: `Bearer ${key}` }, {
      model,
      input: [{ role: 'user', content: text }],
      text: { format: { type: 'json_schema', name: 'gp200_song', strict: true, schema: DRAFT_SCHEMA } },
    });
    if (data.status === 'incomplete') throw new Error(`openai stopped: ${data.incomplete_details?.reason ?? 'incomplete'}`);
    const parts = (data.output ?? []).filter((o) => o.type === 'message').flatMap((o) => o.content ?? []);
    const refusal = parts.find((p) => p.type === 'refusal');
    if (refusal) throw new Error(`openai refused: ${refusal.refusal}`);
    const out = parts.find((p) => p.type === 'output_text');
    if (!out) throw new Error('openai returned no text');
    return out.text;
  },
  async gemini({ model, key, text, recording }) {
    const data = await post('gemini', endpoint('gemini', 'interactions'), { 'x-goog-api-key': key, 'Api-Revision': '2026-05-20' }, {
      model,
      input: [{ type: 'text', text }, ...(recording ? [recording] : [])],
      response_format: { type: 'text', mime_type: 'application/json', schema: DRAFT_SCHEMA },
    });
    if (typeof data.output_text === 'string') return data.output_text;
    const step = (data.steps ?? []).filter((s) => s.type === 'model_output').at(-1);
    const part = step?.content?.find((c) => typeof c.text === 'string');
    if (!part) throw new Error('gemini returned no text');
    return part.text;
  },
};

function recordingFor(args) {
  if (args.youtube) return { type: 'video', uri: args.youtube };
  if (!args.audio) return null;
  const mime = AUDIO_TYPES[extname(args.audio).toLowerCase()];
  if (!mime) throw new Error(`unsupported audio type ${extname(args.audio) || '(none)'}; use ${Object.keys(AUDIO_TYPES).join(' ')}`);
  const bytes = readFileSync(args.audio);
  if (bytes.length > MAX_INLINE_AUDIO) throw new Error('audio file is over 20 MB; use a shorter excerpt or --youtube');
  return { type: 'audio', data: bytes.toString('base64'), mime_type: mime };
}

// ---------- draft -> song ----------

function parseDraft(text) {
  const start = text.indexOf('{');
  const end = text.lastIndexOf('}');
  if (start < 0 || end < start) throw new Error('the answer contains no JSON object');
  try {
    return JSON.parse(text.slice(start, end + 1));
  } catch (err) {
    throw new Error(`the answer is not valid JSON (${err.message})`);
  }
}

function toSong(draft) {
  const map = (params = []) => Object.fromEntries(params.map((p) => [p.name, p.value]));
  if (!draft.blocks || typeof draft.blocks !== 'object') throw new Error('missing blocks');
  const scenes = {};
  for (const scene of draft.scenes ?? []) {
    if (scenes[scene.id]) throw new Error(`scene ${scene.id} appears twice`);
    const changes = {};
    for (const c of scene.changes ?? []) {
      const change = {};
      if (c.on !== null && c.on !== undefined) change.on = c.on;
      if (c.params?.length) change.params = map(c.params);
      changes[c.block] = change;
    }
    scenes[scene.id] = { label: scene.label, changes };
  }
  const file = /^[A-Za-z0-9][A-Za-z0-9-]*$/.test(draft.file ?? '') ? draft.file : String(draft.name ?? 'ai-draft').replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'ai-draft';
  return {
    file,
    name: draft.name,
    song: draft.song,
    album: draft.album,
    bpm: draft.bpm,
    guitar: draft.guitar,
    blocks: Object.fromEntries(Object.entries(draft.blocks).map(([m, b]) => [m, { effect: b.effect, on: b.on, params: map(b.params) }])),
    scenes,
    notes: draft.notes,
  };
}

/** Parse and validate one answer; returns the song or throws with the validator message. */
function check(text, template) {
  const song = toSong(parseDraft(text));
  buildSong(song, { template, author: AUTHOR });
  return song;
}

// ---------- main ----------

async function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.help) {
    console.log(USAGE);
    return;
  }
  const template = readFileSync(new URL('./data/template.prst', import.meta.url));
  const recording = recordingFor(args);
  const prompt = basePrompt(args.request, Boolean(recording));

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
      const answer = await ask[args.provider]({ model: args.model, key, text, recording });
      try {
        song = check(answer, template);
      } catch (err) {
        lastError = err.message;
        text = repairPrompt(prompt, answer, lastError);
      }
    }
    if (!song) throw new Error(`AI draft still invalid after ${MAX_ATTEMPTS} attempts: ${lastError}`);
  }

  const out = args.out ?? `songs/ai/${song.file}.json`;
  if (existsSync(out)) throw new Error(`${out} already exists; choose another --out`);
  const { notes, ...rest } = song;
  rest.source = { type: 'ai-draft', provider: args.provider, model: args.model, request: args.request };
  if (args.youtube) rest.source.recording = args.youtube;
  if (args.audio) rest.source.recording = args.audio;
  const spec = {
    artist: args.request.includes(' - ') ? args.request.split(' - ').slice(1).join(' - ') : 'AI draft',
    author: AUTHOR,
    notes: [`AI draft (${args.provider}, ${args.model}): not researched. Check the tone by ear before using it live.`, ...(notes ? [notes] : [])],
    songs: [rest],
  };
  mkdirSync(dirname(out), { recursive: true });
  writeFileSync(out, `${JSON.stringify(spec, null, 2)}\n`);
  console.log(`Wrote AI draft "${song.name}" to ${out} (${args.provider}, ${args.model}, ${attempts} attempt${attempts === 1 ? '' : 's'})`);
}

main().catch((err) => {
  console.error(`error: ${err.message}`);
  console.error(USAGE);
  process.exitCode = 1;
});
