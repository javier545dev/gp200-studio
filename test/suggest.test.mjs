import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { createServer } from 'node:http';
import { existsSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const suggest = fileURLToPath(new URL('../tools/suggest.mjs', import.meta.url));
const build = fileURLToPath(new URL('../tools/build.mjs', import.meta.url));
const spec = JSON.parse(readFileSync(new URL('../songs/the-1975.json', import.meta.url), 'utf8'));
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
      res.end(JSON.stringify(status === 200 ? replies[provider](JSON.stringify(draft)) : { error: 'nope' }));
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

const USAGE = 'Usage: node tools/suggest.mjs "<song - artist>" [--provider gemini|claude|openai|prompt] [--model <id>] [--youtube <url>] [--audio <file>] [--response <file>] [--out <spec.json>]';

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

test('a missing API key fails before any request', async () => {
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude']);
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stderr, `error: ANTHROPIC_API_KEY is not set\n${USAGE}\n`);
});

test('an HTTP error is reported without leaking the API key', async () => {
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY }, 401);
  assert.equal(r.code, 1);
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

test('recordings are only accepted with gemini', async () => {
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--youtube', 'https://youtu.be/x'], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stderr, `error: --youtube and --audio need --provider gemini\n${USAGE}\n`);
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
