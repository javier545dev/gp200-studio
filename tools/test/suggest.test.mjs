import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { createServer } from 'node:http';
import { existsSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { tone } from './helpers/tone.mjs';

const suggest = fileURLToPath(new URL('../suggest.mjs', import.meta.url));
const build = fileURLToPath(new URL('../build.mjs', import.meta.url));
const spec = JSON.parse(readFileSync(new URL('../../presets/songs/the-1975.json', import.meta.url), 'utf8'));
const KEY = 'sk-test-secret-123';

/** The provider-neutral draft shape the model must return (arrays instead of free-form maps). */
function draftOf(song) {
  const params = (p = {}) => Object.entries(p).map(([name, value]) => ({ name, value }));
  return {
    file: song.file,
    name: song.name,
    song: song.song,
    album: song.album,
    bpm: song.bpm,
    guitar: song.guitar,
    notes: 'Bright clean amp with chorus.',
    blocks: Object.fromEntries(Object.entries(song.blocks).map(([m, b]) => [m, { effect: b.effect, on: b.on, params: params(b.params) }])),
    scenes: Object.entries(song.scenes).map(([id, s]) => ({
      id,
      label: s.label,
      changes: Object.entries(s.changes).map(([block, c]) => ({ block, on: c.on ?? null, params: params(c.params) })),
    })),
  };
}
const valid = draftOf(spec.songs[0]);
const invalid = structuredClone(valid);
invalid.blocks.AMP.params.find((p) => p.name === 'Gain').value = 150;

const replies = {
  claude: (text) => ({ stop_reason: 'end_turn', content: [{ type: 'text', text }] }),
  openai: (text) => ({ status: 'completed', output: [{ type: 'message', content: [{ type: 'output_text', text }] }] }),
  gemini: (text) => ({ status: 'completed', steps: [{ type: 'model_output', content: [{ type: 'text', text }] }] }),
};

/** Run suggest.mjs against a local fake provider that answers `drafts` in order. */
async function runWith(provider, drafts, args, env = {}, status = 200) {
  const requests = [];
  const server = createServer((req, res) => {
    let body = '';
    req.on('data', (c) => (body += c));
    req.on('end', () => {
      requests.push({ headers: req.headers, body: JSON.parse(body) });
      const draft = drafts[Math.min(requests.length - 1, drafts.length - 1)];
      res.writeHead(status, { 'content-type': 'application/json' });
      res.end(JSON.stringify(status !== 200 ? { error: 'nope' } : draft?.__raw ?? replies[provider](JSON.stringify(draft))));
    });
  });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  const endpoint = `http://127.0.0.1:${server.address().port}/v1`;
  const child = spawn(process.execPath, [suggest, ...args], {
    env: { PATH: process.env.PATH, GP200_AI_ENDPOINT: endpoint, ...env },
  });
  let stdout = '';
  let stderr = '';
  child.stdout.on('data', (c) => (stdout += c));
  child.stderr.on('data', (c) => (stderr += c));
  const code = await new Promise((r) => child.on('close', r));
  server.close();
  return { code, stdout, stderr, requests };
}

const USAGE = 'Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>] [--youtube <url>] [--audio <file>] [--section <m:ss-m:ss>] [--response <file>] [--out <spec.json>]\n       node tools/suggest.mjs --refine <spec.json> "<feedback>" [--provider ...] [--model <id>] [--response <file>] [--out <spec.json>]';

test('claude draft is validated, marked as AI draft and builds into a preset', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const out = join(dir, 'spec.json');
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.equal(r.stderr, '');
  assert.equal(r.stdout, `Wrote AI draft "${valid.name}" to ${out} (claude, claude-opus-5-6, 1 attempt)\n`);
  assert.equal(r.requests.length, 1);
  const [req] = r.requests;
  assert.equal(req.headers['x-api-key'], KEY);
  assert.equal(req.headers['anthropic-version'], '2026-10-21');
  assert.equal(req.body.model, 'claude-opus-5-6');
  assert.equal(req.body.output_config.format.type, 'json_schema');
  const prompt = JSON.stringify(req.body.messages);
  assert.match(prompt, /Chocolate - The 1975/);
  assert.match(prompt, /J-120 CL/);

  const written = JSON.parse(readFileSync(out, 'utf8'));
  const song = written.songs[0];
  assert.deepEqual(song.source, { type: 'ai-draft', provider: 'claude', model: 'claude-opus-5-6', request: 'Chocolate - The 1975' });
  assert.match(written.notes[0], /^AI draft \(claude, claude-opus-5-6\): not researched/);
  assert.deepEqual(song.blocks.AMP, spec.songs[0].blocks.AMP);
  assert.deepEqual(song.scenes.D, spec.songs[0].scenes.D);
  const built = spawnSync(process.execPath, [build, out, '--out', join(dir, 'presets')], { encoding: 'utf8' });
  assert.equal(built.status, 0, built.stderr);
});

test('an invalid draft is sent back with the validator error and repaired', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const out = join(dir, 'spec.json');
  const r = await runWith('claude', [invalid, valid], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.equal(r.requests.length, 2);
  assert.match(JSON.stringify(r.requests[1].body.messages), /AMP J-120 CL: Gain=150 outside 0\.\.100/);
  assert.match(r.stdout, /, 2 attempts\)\n$/);
});

test('a draft that stays invalid fails after 3 attempts and writes nothing', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const out = join(dir, 'spec.json');
  const r = await runWith('claude', [invalid], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 3);
  assert.equal(r.stdout, '');
  assert.equal(r.stderr, `error: AI draft still invalid after 3 attempts: AMP J-120 CL: Gain=150 outside 0..100\n${USAGE}\n`);
  assert.equal(existsSync(out), false);
});

test('a missing API key fails before any request and writes nothing', async () => {
  const out = join(mkdtempSync(join(tmpdir(), 'gp200-ai-')), 'spec.json');
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--out', out]);
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stdout, '');
  assert.equal(existsSync(out), false);
  assert.equal(r.stderr, `error: ANTHROPIC_API_KEY is not set\n${USAGE}\n`);
});

test('an HTTP error is reported without leaking the API key', async () => {
  const out = join(mkdtempSync(join(tmpdir(), 'gp200-ai-')), 'spec.json');
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY }, 401);
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 1);
  assert.equal(r.stdout, '');
  assert.equal(existsSync(out), false);
  assert.equal(r.stderr, `error: claude request failed: HTTP 401\n${USAGE}\n`);
  assert.doesNotMatch(r.stdout + r.stderr, new RegExp(KEY));
});

test('openai draft uses the Responses API with a strict json_schema', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const r = await runWith('openai', [valid], ['Chocolate - The 1975', '--provider', 'openai', '--out', join(dir, 's.json')], { OPENAI_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  const [req] = r.requests;
  assert.equal(req.headers.authorization, `Bearer ${KEY}`);
  assert.equal(req.body.model, 'gpt-6.3-astra');
  assert.equal(req.body.text.format.type, 'json_schema');
  assert.equal(req.body.text.format.strict, true);
});

test('gemini sends a YouTube recording for audio analysis', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const url = 'https://www.youtube.com/watch?v=abc123';
  const r = await runWith('gemini', [valid], ['Chocolate - The 1975', '--youtube', url, '--out', join(dir, 's.json')], { GEMINI_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  const [req] = r.requests;
  assert.equal(req.headers['x-goog-api-key'], KEY);
  assert.equal(req.body.model, 'gemini-helium');
  assert.deepEqual(req.body.input.find((p) => p.type === 'video'), { type: 'video', uri: url });
  assert.equal(req.body.response_format.mime_type, 'application/json');
});

test('a YouTube recording is only accepted with gemini', async () => {
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--youtube', 'https://youtu.be/x'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stderr, `error: --youtube needs --provider gemini\n${USAGE}\n`);
});

test('any provider gets measured audio features; only the section is measured', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const audio = tone(dir, 'take.wav', 'sine=frequency=440', 3);
  const out = join(dir, 's.json');
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--audio', audio, '--section', '0:01-0:02', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  const prompt = JSON.stringify(r.requests[0].body.messages);
  assert.match(prompt, /Measured from the recording by code/);
  assert.match(prompt, /spectral centroid: 4\d\d Hz/);
  assert.doesNotMatch(JSON.stringify(r.requests[0].body), /"type":"audio"/);
  const source = JSON.parse(readFileSync(out, 'utf8')).songs[0].source;
  assert.equal(source.recording, audio);
  assert.equal(source.section, '0:01-0:02');
  assert.ok(Math.abs(source.features.durationSec - 1) < 0.05, source.features.durationSec);
});

test('--section needs a recording', async () => {
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--section', '1:00-1:10'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stderr, `error: --section needs --audio or --youtube\n${USAGE}\n`);
});

test('prompt mode prints the prompt and validates a pasted answer without network', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const printed = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'prompt'], { encoding: 'utf8' });
  assert.equal(printed.status, 0, printed.stderr);
  assert.match(printed.stdout, /Chocolate - The 1975/);
  assert.match(printed.stdout, /J-120 CL/);
  assert.match(printed.stdout, /"scenes"/);

  const answer = join(dir, 'answer.json');
  writeFileSync(answer, `Here you go:\n\`\`\`json\n${JSON.stringify(valid)}\n\`\`\`\n`);
  const out = join(dir, 'spec.json');
  const checked = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'prompt', '--response', answer, '--out', out], { encoding: 'utf8' });
  assert.equal(checked.status, 0, checked.stderr);
  assert.equal(checked.stdout, `Wrote AI draft "${valid.name}" to ${out} (prompt, manual, 1 attempt)\n`);
  assert.equal(JSON.parse(readFileSync(out, 'utf8')).songs[0].source.provider, 'prompt');
});

test('the Claude schema has no maxItems (rejected by its structured outputs), the OpenAI one keeps it', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const c = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--out', join(dir, 'c.json')], { ANTHROPIC_API_KEY: KEY });
  assert.equal(c.code, 0, c.stderr);
  assert.doesNotMatch(JSON.stringify(c.requests[0].body.output_config), /maxItems/);
  const o = await runWith('openai', [valid], ['Chocolate - The 1975', '--provider', 'openai', '--out', join(dir, 'o.json')], { OPENAI_API_KEY: KEY });
  assert.match(JSON.stringify(o.requests[0].body.text), /"maxItems":4/);
});

test('an existing --out is refused before any billed request', async () => {
  const out = join(mkdtempSync(join(tmpdir(), 'gp200-ai-')), 'spec.json');
  writeFileSync(out, 'keep me');
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stderr, `error: ${out} already exists; choose another --out\n${USAGE}\n`);
  assert.equal(readFileSync(out, 'utf8'), 'keep me');
});

test('a model-chosen file name cannot carry a path and the key never reaches the spec', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const out = join(dir, 'spec.json');
  const r = await runWith('claude', [{ ...valid, file: '../../evil' }], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  const text = readFileSync(out, 'utf8');
  assert.equal(JSON.parse(text).songs[0].file, '75-Chocolate');
  assert.doesNotMatch(text, new RegExp(KEY));
});

test('a network error is reported with a fixed message', async () => {
  const probe = createServer();
  await new Promise((r) => probe.listen(0, '127.0.0.1', r));
  const { port } = probe.address();
  await new Promise((r) => probe.close(r)); // nothing listens there now
  const r = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'claude'], {
    encoding: 'utf8',
    env: { PATH: process.env.PATH, ANTHROPIC_API_KEY: KEY, GP200_AI_ENDPOINT: `http://127.0.0.1:${port}/v1` },
  });
  assert.equal(r.status, 1);
  assert.equal(r.stderr, `error: claude request failed: network error (ECONNREFUSED)\n${USAGE}\n`);
});

test('GP200_AI_ENDPOINT is refused unless it points to localhost', () => {
  const r = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'claude'], {
    encoding: 'utf8',
    env: { PATH: process.env.PATH, ANTHROPIC_API_KEY: KEY, GP200_AI_ENDPOINT: 'https://evil.example/v1' },
  });
  assert.equal(r.status, 1);
  assert.equal(r.stderr, `error: GP200_AI_ENDPOINT must point to localhost (it is for tests only)\n${USAGE}\n`);
});

for (const [title, mutate, message] of [
  ['a scene outside A-D', (d) => { d.scenes[0].id = 'E'; }, 'scene E: AI drafts use scenes A-D only'],
  ['an on flag that is not a boolean', (d) => { d.blocks.AMP.on = 'false'; }, 'AMP J-120 CL: on must be true or false'],
  ['a duplicated scene', (d) => { d.scenes[1].id = 'A'; }, 'scene A appears twice'],
  ['an unknown block', (d) => { d.blocks.__proto__x = d.blocks.AMP; }, 'unknown block __proto__x'],
  ['a __proto__ param', (d) => { d.blocks.AMP.params.push({ name: '__proto__', value: 5 }); }, 'AMP: invalid param name __proto__'],
]) {
  test(`a pasted answer with ${title} fails and writes nothing`, () => {
    const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
    const draft = structuredClone(valid);
    mutate(draft);
    const answer = join(dir, 'answer.json');
    writeFileSync(answer, JSON.stringify(draft));
    const out = join(dir, 'spec.json');
    const r = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'prompt', '--response', answer, '--out', out], { encoding: 'utf8' });
    assert.equal(r.status, 1);
    assert.equal(r.stdout, '');
    assert.equal(r.stderr, `error: ${message}\n${USAGE}\n`);
    assert.equal(existsSync(out), false);
  });
}

test('gemini also gets the measured section as inline WAV audio', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const audio = tone(dir, 'riff.wav', 'sine=frequency=440', 2);
  const r = await runWith('gemini', [valid], ['Chocolate - The 1975', '--audio', audio, '--out', join(dir, 's.json')], { GEMINI_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  const part = r.requests[0].body.input.find((p) => p.type === 'audio');
  assert.equal(part.mime_type, 'audio/wav');
  assert.equal(Buffer.from(part.data, 'base64').toString('ascii', 0, 4), 'RIFF');
  assert.match(r.requests[0].body.input[0].text, /Measured from the recording by code/);
  assert.equal(r.requests[0].headers['api-revision'], '2026-05-20');
});

test('unsupported audio, or audio plus YouTube, fails before any request', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const wma = join(dir, 'x.wma');
  writeFileSync(wma, 'x');
  const a = await runWith('gemini', [valid], ['Chocolate - The 1975', '--audio', wma], { GEMINI_API_KEY: KEY });
  assert.equal(a.requests.length, 0);
  assert.match(a.stderr, /^error: unsupported audio type \.wma; use \.mp3 \.wav \.m4a \.aac \.flac \.ogg\n/);
  const b = await runWith('gemini', [valid], ['Chocolate - The 1975', '--audio', wma, '--youtube', 'https://youtu.be/x'], { GEMINI_API_KEY: KEY });
  assert.equal(b.requests.length, 0);
  assert.equal(b.stderr, `error: use --youtube or --audio, not both\n${USAGE}\n`);
});

test('a failed gemini interaction is reported instead of parsed', async () => {
  const r = await runWith('gemini', [{ __raw: { status: 'failed', steps: [] } }], ['Chocolate - The 1975'], { GEMINI_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.stderr, `error: gemini stopped: failed\n${USAGE}\n`);
});

/** Write an AI draft spec through prompt mode, the same path a real draft takes. */
function draftSpec(dir) {
  const answer = join(dir, 'answer.json');
  writeFileSync(answer, JSON.stringify(valid));
  const out = join(dir, 'chocolate.json');
  const r = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'prompt', '--response', answer, '--out', out], { encoding: 'utf8' });
  assert.equal(r.status, 0, r.stderr);
  return out;
}

test('--refine sends the current draft plus the feedback and writes a new numbered file', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const base = draftSpec(dir);
  const before = readFileSync(base, 'utf8');
  const darker = structuredClone(valid);
  darker.blocks.AMP.params.find((p) => p.name === 'Treble').value = 45;
  const r = await runWith('claude', [darker], ['--refine', base, 'darker, less treble', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  const out = join(dir, 'chocolate-r1.json');
  assert.equal(r.stdout, `Wrote refined draft "${valid.name}" to ${out} (claude, claude-opus-5-6, 1 attempt)\n`);
  const prompt = JSON.stringify(r.requests[0].body.messages);
  assert.match(prompt, /darker, less treble/);
  assert.match(prompt, /Current preset/);
  assert.match(prompt, /J-120 CL/);
  const refined = JSON.parse(readFileSync(out, 'utf8')).songs[0];
  assert.equal(refined.blocks.AMP.params.Treble, 45);
  assert.equal(refined.source.refinedFrom, base);
  assert.equal(refined.source.feedback, 'darker, less treble');
  assert.equal(refined.source.request, 'Chocolate - The 1975');
  assert.equal(readFileSync(base, 'utf8'), before);

  const again = await runWith('claude', [darker], ['--refine', out, 'a bit more delay', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(again.code, 0, again.stderr);
  assert.match(again.stdout, /chocolate-r2\.json/);
});

test('--refine needs a spec with exactly one song and no new recording', async () => {
  const many = fileURLToPath(new URL('../../presets/songs/the-1975.json', import.meta.url));
  const a = await runWith('claude', [valid], ['--refine', many, 'darker', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(a.code, 1);
  assert.equal(a.requests.length, 0);
  assert.equal(a.stderr, `error: --refine needs a spec with one song (${many} has ${spec.songs.length})\n${USAGE}\n`);
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const base = draftSpec(dir);
  const b = await runWith('gemini', [valid], ['--refine', base, 'darker', '--youtube', 'https://youtu.be/x'], { GEMINI_API_KEY: KEY });
  assert.equal(b.requests.length, 0);
  assert.equal(b.stderr, `error: --refine cannot be combined with --audio, --youtube or --section\n${USAGE}\n`);
  const c = await runWith('claude', [valid], ['--refine', join(dir, 'nope.json'), 'darker', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(c.requests.length, 0);
  assert.equal(c.stderr, `error: could not read ${join(dir, 'nope.json')}\n${USAGE}\n`);
});

test('--refine in prompt mode prints the prompt with the current draft and the feedback', () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const base = draftSpec(dir);
  const r = spawnSync(process.execPath, [suggest, '--refine', base, 'less chorus', '--provider', 'prompt'], { encoding: 'utf8' });
  assert.equal(r.status, 0, r.stderr);
  assert.match(r.stdout, /less chorus/);
  assert.match(r.stdout, /Current preset/);
});

// ---------- Dual Chain routing in drafts (dual-chain-songs S4) ----------

/** The wide-stereo Dual Chain of the demo preset in the draft shape (every field present, pan null). */
const dualRouting = () => ({ mode: 'dual', pre: ['PRE', 'WAH', 'DST', 'NR'], a: ['AMP', 'CAB'], b: ['MOD', 'DLY'], post: ['EQ', 'RVB', 'VOL'], blend: 50, align: 0, inverted: false, pan: null });
/** The text the model got (JSON.stringify of the messages would escape every quote). */
const promptText = (request) => request.body.messages.map((m) => (typeof m.content === 'string' ? m.content : m.content.map((c) => c.text ?? '').join(''))).join('\n');
const dual = { ...structuredClone(valid), routing: { ...dualRouting(), blend: 65, pan: { a: -30, b: 30 } } };

test('the prompt and the schema offer an optional Dual Chain routing, null for a single chain', () => {
  const printed = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'prompt'], { encoding: 'utf8' });
  assert.equal(printed.status, 0, printed.stderr);
  assert.match(printed.stdout, /- routing: null for a normal single chain/);
  assert.match(printed.stdout, /Scenes never change the routing\./);
  const schema = JSON.parse(printed.stdout.slice(printed.stdout.indexOf('JSON schema:\n') + 'JSON schema:\n'.length));
  assert.deepEqual(schema.properties.routing.type, ['object', 'null']);
  assert.ok(schema.required.includes('routing'));
  assert.deepEqual(schema.properties.routing.required, ['mode', 'pre', 'a', 'b', 'post', 'blend', 'align', 'inverted', 'pan']);
});

test('a Dual Chain draft is validated with the build rules, written with its routing and builds into a dual preset', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const out = join(dir, 'dual.json');
  const r = await runWith('claude', [dual], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  const song = JSON.parse(readFileSync(out, 'utf8')).songs[0];
  assert.deepEqual(song.routing, { mode: 'dual', pre: ['PRE', 'WAH', 'DST', 'NR'], a: ['AMP', 'CAB'], b: ['MOD', 'DLY'], post: ['EQ', 'RVB', 'VOL'], blend: 65, align: 0, inverted: false, pan: { a: -30, b: 30 } });
  const built = spawnSync(process.execPath, [build, out, '--out', join(dir, 'presets')], { encoding: 'utf8' });
  assert.equal(built.status, 0, built.stderr);
});

test('a routing that is null, or absent, writes a single chain song with no routing key', async () => {
  for (const routing of [null, undefined]) {
    const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
    const out = join(dir, 'single.json');
    const r = await runWith('claude', [{ ...valid, routing }], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
    assert.equal(r.code, 0, r.stderr);
    assert.equal('routing' in JSON.parse(readFileSync(out, 'utf8')).songs[0], false);
  }
});

test('an invalid routing is sent back with the routing error and the repaired draft is written', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const out = join(dir, 'dual.json');
  const bad = { ...structuredClone(valid), routing: { ...dualRouting(), post: ['EQ', 'RVB'] } };
  const r = await runWith('claude', [bad, dual], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.equal(r.requests.length, 2);
  assert.match(JSON.stringify(r.requests[1].body.messages), /routing: block VOL is missing \(pre, a, b and post must list the 11 blocks exactly once\)/);
  assert.equal(JSON.parse(readFileSync(out, 'utf8')).songs[0].routing.mode, 'dual');
});

test('a routing that stays invalid fails after 3 attempts and writes nothing', async () => {
  const out = join(mkdtempSync(join(tmpdir(), 'gp200-ai-')), 'dual.json');
  const bad = { ...structuredClone(valid), routing: { ...dualRouting(), blend: 101 } };
  const r = await runWith('claude', [bad], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 3);
  assert.match(r.stderr, /AI draft still invalid after 3 attempts: routing: blend 101 outside 0\.\.100/);
  assert.equal(existsSync(out), false);
});

test('--refine of a Dual Chain draft sends its routing; the answer may keep it or drop it', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const answer = join(dir, 'answer.json');
  writeFileSync(answer, JSON.stringify(dual));
  const base = join(dir, 'dual.json');
  const made = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'prompt', '--response', answer, '--out', base], { encoding: 'utf8' });
  assert.equal(made.status, 0, made.stderr);

  const kept = await runWith('claude', [{ ...dual, routing: { ...dual.routing, blend: 40 } }], ['--refine', base, 'narrower', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(kept.code, 0, kept.stderr);
  assert.match(promptText(kept.requests[0]), /"routing":\{"mode":"dual"/);
  assert.match(promptText(kept.requests[0]), /"pan":\{"a":-30,"b":30\}/);
  assert.equal(JSON.parse(readFileSync(join(dir, 'dual-r1.json'), 'utf8')).songs[0].routing.blend, 40);

  const dropped = await runWith('claude', [{ ...valid, routing: null }], ['--refine', base, 'one normal chain please', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(dropped.code, 0, dropped.stderr);
  assert.equal('routing' in JSON.parse(readFileSync(join(dir, 'dual-r2.json'), 'utf8')).songs[0], false);
});

test('--refine of a single chain draft sends routing: null in the current draft', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'gp200-ai-'));
  const base = draftSpec(dir);
  const r = await runWith('claude', [valid], ['--refine', base, 'darker', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.match(promptText(r.requests[0]), /"routing":null/);
});
