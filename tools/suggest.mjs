#!/usr/bin/env node
// Ask an AI model for a GP-200 preset draft of a song, validate it with the build rules and write a song spec.
// Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>]
//        [--youtube <url>] [--audio <file>] [--section <m:ss-m:ss>] [--response <file>] [--out <spec.json>]
//        node tools/suggest.mjs --refine <spec.json> "<feedback>" [--provider ...] [--out <spec.json>]
import { existsSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname, extname } from 'node:path';
import { SLOT_MODULES } from './lib/prst.mjs';
import { buildSong } from './lib/song.mjs';
import { decodeAudio, describeFeatures, measureAudio, parseSection, sectionWav } from './lib/audio.mjs';

const USAGE =
  'Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>] [--youtube <url>] [--audio <file>] [--section <m:ss-m:ss>] [--response <file>] [--out <spec.json>]\n       node tools/suggest.mjs --refine <spec.json> "<feedback>" [--provider ...] [--model <id>] [--response <file>] [--out <spec.json>]';
const MAX_ATTEMPTS = 3;
// Gemini caps the whole inline request at 20 MB; base64 adds a third, and the prompt needs room too.
const MAX_INLINE_AUDIO = 14 * 1024 * 1024;
const REQUEST_TIMEOUT_MS = 180_000;
const SCENE_IDS = ['A', 'B', 'C', 'D'];
const AUTHOR = 'gp200-presets';

// Defaults follow each provider's current documentation (2026-12); override with --model.
const PROVIDERS = {
  gemini: { key: 'GEMINI_API_KEY', model: 'gemini-helium', base: 'https://generativelanguage.googleapis.com/v1beta' },
  claude: { key: 'ANTHROPIC_API_KEY', model: 'claude-opus-5-6', base: 'https://api.anthropic.com/v1' },
  openai: { key: 'OPENAI_API_KEY', model: 'gpt-6.3-astra', base: 'https://api.openai.com/v1' },
  prompt: { key: null, model: 'manual', base: null },
};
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

function basePrompt(request, hasRecording, measured) {
  return [
    `Design a Valeton GP-200 preset that recreates the main guitar tone of: ${request}.`,
    hasRecording
      ? 'Listen to the attached recording and base the tone on what you hear (gain, EQ, modulation, delay, reverb), then refine it with what is known about the guitarist\'s gear.'
      : 'Base it on what is publicly known about the guitarist\'s gear and the recorded tone.',
    ...(measured ? [measured] : []),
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

/** Claude structured outputs reject array limits other than minItems 0/1, so its schema drops maxItems. */
function withoutMaxItems(schema) {
  if (Array.isArray(schema)) return schema.map(withoutMaxItems);
  if (!schema || typeof schema !== 'object') return schema;
  return Object.fromEntries(Object.entries(schema).filter(([k]) => k !== 'maxItems').map(([k, v]) => [k, withoutMaxItems(v)]));
}
export const CLAUDE_SCHEMA = withoutMaxItems(DRAFT_SCHEMA);

const repairPrompt = (prompt, previous, error) =>
  `${prompt}\n\nYour previous answer was:\n${previous}\n\nIt failed validation with: ${error}\nReturn the complete corrected JSON object.`;

// ---------- providers ----------

// GP200_AI_ENDPOINT exists for the tests' local fake provider; it is accepted only on loopback so an
// inherited value can never send API keys to another host.
function endpoint(provider, path) {
  const override = process.env.GP200_AI_ENDPOINT;
  if (override === undefined) return `${PROVIDERS[provider].base}/${path}`;
  let host;
  try {
    host = new URL(override).hostname;
  } catch {
    host = null;
  }
  if (!['127.0.0.1', 'localhost', '[::1]'].includes(host)) throw new Error('GP200_AI_ENDPOINT must point to localhost (it is for tests only)');
  return `${override}/${path}`;
}

async function post(provider, url, headers, body) {
  let res;
  try {
    res = await fetch(url, {
      method: 'POST',
      headers: { 'content-type': 'application/json', ...headers },
      body: JSON.stringify(body),
      redirect: 'error', // a cross-origin redirect would carry x-api-key / x-goog-api-key along
      signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
    });
  } catch (err) {
    // Fixed wording only: library messages can echo header values.
    if (err.name === 'TimeoutError') throw new Error(`${provider} request failed: timed out`);
    const code = /^[A-Z_]+$/.test(err.cause?.code ?? '') ? ` (${err.cause.code})` : '';
    throw new Error(`${provider} request failed: network error${code}`);
  }
  if (!res.ok) throw new Error(`${provider} request failed: HTTP ${res.status}`);
  try {
    return await res.json();
  } catch {
    throw new Error(`${provider} returned a response that is not JSON`);
  }
}

const ask = {
  async claude({ model, key, text }) {
    const data = await post('claude', endpoint('claude', 'messages'), { 'x-api-key': key, 'anthropic-version': '2026-10-21' }, {
      model,
      max_tokens: 16000,
      messages: [{ role: 'user', content: text }],
      output_config: { format: { type: 'json_schema', schema: CLAUDE_SCHEMA } },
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
    if (data.status === 'failed' || data.status === 'incomplete' || data.status === 'cancelled') throw new Error(`gemini stopped: ${data.status}`);
    if (typeof data.output_text === 'string') return data.output_text;
    const step = (data.steps ?? []).filter((s) => s.type === 'model_output').at(-1);
    const part = step?.content?.find((c) => typeof c.text === 'string');
    if (!part) throw new Error('gemini returned no text');
    return part.text;
  },
};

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

const isText = (v) => typeof v === 'string';

function toSong(draft) {
  if (!draft || typeof draft !== 'object' || Array.isArray(draft)) throw new Error('the answer is not a JSON object');
  if (!draft.blocks || typeof draft.blocks !== 'object' || Array.isArray(draft.blocks)) throw new Error('missing blocks');
  for (const field of ['name', 'song', 'album', 'guitar']) if (!isText(draft[field])) throw new Error(`${field} must be text`);
  if (draft.notes !== undefined && !isText(draft.notes)) throw new Error('notes must be text');
  if (typeof draft.bpm !== 'number' || !(draft.bpm >= 20 && draft.bpm <= 400)) throw new Error('bpm must be a number from 20 to 400');
  const params = (list, where) => {
    if (!Array.isArray(list ?? [])) throw new Error(`${where}: params must be a list`);
    const out = {};
    for (const p of list ?? []) {
      if (!p || !isText(p.name)) throw new Error(`${where}: param without a name`);
      if (p.name === '__proto__') throw new Error(`${where}: invalid param name __proto__`);
      if (Object.hasOwn(out, p.name)) throw new Error(`${where}: param ${p.name} appears twice`);
      out[p.name] = p.value;
    }
    return out;
  };
  const blocks = {};
  for (const [m, b] of Object.entries(draft.blocks)) {
    if (!SLOT_MODULES.includes(m)) throw new Error(`unknown block ${m}`);
    blocks[m] = { effect: b?.effect, on: b?.on, params: params(b?.params, m) };
  }
  if (!Array.isArray(draft.scenes ?? [])) throw new Error('scenes must be a list');
  const scenes = {};
  for (const scene of draft.scenes ?? []) {
    if (!SCENE_IDS.includes(scene?.id)) throw new Error(`scene ${scene?.id}: AI drafts use scenes A-D only`);
    if (Object.hasOwn(scenes, scene.id)) throw new Error(`scene ${scene.id} appears twice`);
    if (!Array.isArray(scene.changes)) throw new Error(`scene ${scene.id}: changes must be a list`);
    const changes = {};
    for (const c of scene.changes) {
      if (!SLOT_MODULES.includes(c?.block)) throw new Error(`scene ${scene.id}: unknown block ${c?.block}`);
      if (Object.hasOwn(changes, c.block)) throw new Error(`scene ${scene.id}: block ${c.block} appears twice`);
      const change = {};
      if (c.on !== null && c.on !== undefined) change.on = c.on;
      if (c.params?.length) change.params = params(c.params, `scene ${scene.id} ${c.block}`);
      changes[c.block] = change;
    }
    scenes[scene.id] = { label: scene.label, changes };
  }
  const slug = (v) => v.replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '');
  const file = isText(draft.file) && /^[A-Za-z0-9][A-Za-z0-9-]*$/.test(draft.file) ? draft.file : slug(draft.name) || 'ai-draft';
  return { file, name: draft.name, song: draft.song, album: draft.album, bpm: draft.bpm, guitar: draft.guitar, blocks, scenes, notes: draft.notes };
}

/** Parse and validate one answer; returns the song or throws with the validator message. */
function check(text, template) {
  const song = toSong(parseDraft(text));
  buildSong(song, { template, author: AUTHOR });
  return song;
}

// ---------- refine ----------

/** The song spec back in the provider-neutral draft shape, so the model edits what it would return. */
function toDraft(song, notes) {
  const list = (params = {}) => Object.entries(params).map(([name, value]) => ({ name, value }));
  return {
    file: song.file,
    name: song.name,
    song: song.song,
    album: song.album,
    bpm: song.bpm,
    guitar: song.guitar,
    notes: notes ?? '',
    blocks: Object.fromEntries(Object.entries(song.blocks).map(([m, b]) => [m, { effect: b.effect, on: b.on, params: list(b.params) }])),
    scenes: Object.entries(song.scenes ?? {}).map(([id, sc]) => ({
      id,
      label: sc.label,
      changes: Object.entries(sc.changes).map(([block, c]) => ({ block, on: c.on ?? null, params: list(c.params) })),
    })),
  };
}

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

const refinePrompt = (prompt, draft, feedback) =>
  `${prompt}\n\nCurrent preset (JSON, same schema):\n${JSON.stringify(draft)}\n\nRevise it with this feedback from the player: ${feedback}\nChange only what the feedback needs and keep the rest as it is. Return the complete JSON object.`;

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
      const answer = await ask[args.provider]({ model: args.model, key, text, recording: recording.part });
      try {
        song = check(answer, template);
      } catch (err) {
        lastError = err.message;
        text = repairPrompt(prompt, answer, lastError);
      }
    }
    if (!song) throw new Error(`AI draft still invalid after ${MAX_ATTEMPTS} attempts: ${lastError}`);
  }

  const out = fixedOut ?? `songs/ai/${song.file}.json`;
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
