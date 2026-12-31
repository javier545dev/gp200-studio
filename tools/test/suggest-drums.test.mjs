// roadmap-songs-live S8d: tools/suggest-drums.mjs against a local fake provider (no real network, no real keys).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { createServer } from 'node:http';
import { existsSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { checkDrumPattern } from '../lib/drums.mjs';

const suggest = fileURLToPath(new URL('../suggest-drums.mjs', import.meta.url));
const KEY = 'sk-test-secret-123';
const USAGE = 'Usage: node tools/suggest-drums.mjs "<song - artist>|<genre>" [--bpm N] [--meter 4/4] [--bars N] [--provider gemini|claude|openai|prompt] [--model <id>] [--response <file>] [--out <file>]';

/** The provider-neutral answer the model must return (instrument rows as a list so every provider's strict schema fits). */
const valid = {
  name: 'Rock 8ths',
  description: 'Straight eighth-note rock groove.',
  meter: '4/4',
  bars: 1,
  bpm: 110,
  genre: ['rock', 'pop-rock'],
  tracks: [
    { instrument: 'Kick', grid: 'x.......x.x.....' },
    { instrument: 'Snare', grid: '....x.......x...' },
    { instrument: 'Closed Hi-Hat', grid: 'x.x.x.x.x.x.x.x.' },
  ],
};
const invalid = structuredClone(valid);
invalid.tracks[0].grid = 'x.......x.z.....';

const replies = {
  claude: (text) => ({ stop_reason: 'end_turn', content: [{ type: 'text', text }] }),
  openai: (text) => ({ status: 'completed', output: [{ type: 'message', content: [{ type: 'output_text', text }] }] }),
  gemini: (text) => ({ status: 'completed', steps: [{ type: 'model_output', content: [{ type: 'text', text }] }] }),
};

/** Run suggest-drums.mjs against a local fake provider that answers `answers` in order. */
async function runWith(provider, answers, args, env = {}, status = 200, cwd = undefined) {
  const requests = [];
  const server = createServer((req, res) => {
    let body = '';
    req.on('data', (c) => (body += c));
    req.on('end', () => {
      requests.push({ headers: req.headers, body: JSON.parse(body) });
      const answer = answers[Math.min(requests.length - 1, answers.length - 1)];
      res.writeHead(status, { 'content-type': 'application/json' });
      res.end(JSON.stringify(status !== 200 ? { error: 'nope' } : replies[provider](JSON.stringify(answer))));
    });
  });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  const endpoint = `http://127.0.0.1:${server.address().port}/v1`;
  const child = spawn(process.execPath, [suggest, ...args], { cwd, env: { PATH: process.env.PATH, GP200_AI_ENDPOINT: endpoint, ...env } });
  let stdout = '';
  let stderr = '';
  child.stdout.on('data', (c) => (stdout += c));
  child.stderr.on('data', (c) => (stderr += c));
  const code = await new Promise((r) => child.on('close', r));
  server.close();
  return { code, stdout, stderr, requests };
}

const tmp = () => mkdtempSync(join(tmpdir(), 'gp200-drums-'));

test('claude answer is validated, marked as an AI draft and written as a library pattern', async () => {
  const out = join(tmp(), 'rock.json');
  const r = await runWith('claude', [valid], ['Chocolate - The 1975', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.equal(r.stderr, '');
  assert.equal(r.stdout, `Wrote AI drum pattern "Rock 8ths" to ${out} (claude, claude-opus-5-6, 1 attempt)\n`);
  assert.equal(r.requests.length, 1);
  const [req] = r.requests;
  assert.equal(req.headers['x-api-key'], KEY);
  assert.equal(req.body.model, 'claude-opus-5-6');
  assert.equal(req.body.output_config.format.type, 'json_schema');
  const prompt = JSON.stringify(req.body.messages);
  assert.match(prompt, /Chocolate - The 1975/);
  assert.match(prompt, /Closed Hi-Hat/);
  assert.match(prompt, /Rim \/ Snare/);

  const text = readFileSync(out, 'utf8');
  assert.doesNotMatch(text, new RegExp(KEY));
  const written = JSON.parse(text);
  assert.deepEqual(written, {
    format: 1,
    name: 'Rock 8ths',
    description: 'Straight eighth-note rock groove.',
    meter: '4/4',
    bars: 1,
    bpm: 110,
    genre: ['rock', 'pop-rock'],
    source: 'ai-draft',
    request: 'Chocolate - The 1975',
    provider: 'claude',
    model: 'claude-opus-5-6',
    steps: { Kick: 'x.......x.x.....', Snare: '....x.......x...', 'Closed Hi-Hat': 'x.x.x.x.x.x.x.x.' },
  });
  assert.equal(checkDrumPattern(written).hits.length, 13);
});

test('an invalid answer is sent back with the validator error and repaired', async () => {
  const out = join(tmp(), 'rock.json');
  const r = await runWith('claude', [invalid, valid], ['rock', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.equal(r.requests.length, 2);
  assert.match(JSON.stringify(r.requests[1].body.messages), /Kick: character \\"z\\" is not valid in the grid/);
  assert.match(r.stdout, /, 2 attempts\)\n$/);
});

test('an answer that stays invalid fails after 3 attempts and writes nothing', async () => {
  const out = join(tmp(), 'rock.json');
  const r = await runWith('claude', [invalid], ['rock', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 3);
  assert.equal(r.stdout, '');
  assert.equal(r.stderr, `error: AI drum pattern still invalid after 3 attempts: Kick: character "z" is not valid in the grid (use X, x, o, . or -)\n${USAGE}\n`);
  assert.equal(existsSync(out), false);
});

test('a missing API key fails before any request and writes nothing', async () => {
  const out = join(tmp(), 'rock.json');
  const r = await runWith('claude', [valid], ['rock', '--provider', 'claude', '--out', out]);
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stdout, '');
  assert.equal(r.stderr, `error: ANTHROPIC_API_KEY is not set\n${USAGE}\n`);
  assert.equal(existsSync(out), false);
});

test('an HTTP error is reported without leaking the API key', async () => {
  const out = join(tmp(), 'rock.json');
  const r = await runWith('claude', [valid], ['rock', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY }, 401);
  assert.equal(r.code, 1);
  assert.equal(r.stderr, `error: claude request failed: HTTP 401\n${USAGE}\n`);
  assert.doesNotMatch(r.stdout + r.stderr, new RegExp(KEY));
  assert.equal(existsSync(out), false);
});

test('a network error is reported with a fixed message', async () => {
  const probe = createServer();
  await new Promise((r) => probe.listen(0, '127.0.0.1', r));
  const { port } = probe.address();
  await new Promise((r) => probe.close(r)); // nothing listens there now
  const r = spawnSync(process.execPath, [suggest, 'rock', '--provider', 'claude', '--out', join(tmp(), 'x.json')], {
    encoding: 'utf8',
    env: { PATH: process.env.PATH, ANTHROPIC_API_KEY: KEY, GP200_AI_ENDPOINT: `http://127.0.0.1:${port}/v1` },
  });
  assert.equal(r.status, 1);
  assert.equal(r.stderr, `error: claude request failed: network error (ECONNREFUSED)\n${USAGE}\n`);
});

test('GP200_AI_ENDPOINT is refused unless it points to localhost', () => {
  const r = spawnSync(process.execPath, [suggest, 'rock', '--provider', 'claude'], {
    encoding: 'utf8',
    env: { PATH: process.env.PATH, ANTHROPIC_API_KEY: KEY, GP200_AI_ENDPOINT: 'https://evil.example/v1' },
  });
  assert.equal(r.status, 1);
  assert.equal(r.stderr, `error: GP200_AI_ENDPOINT must point to localhost (it is for tests only)\n${USAGE}\n`);
});

test('openai uses the Responses API with a strict json_schema and gemini sends the schema as response_format', async () => {
  const dir = tmp();
  const o = await runWith('openai', [valid], ['rock', '--provider', 'openai', '--out', join(dir, 'o.json')], { OPENAI_API_KEY: KEY });
  assert.equal(o.code, 0, o.stderr);
  const [oreq] = o.requests;
  assert.equal(oreq.headers.authorization, `Bearer ${KEY}`);
  assert.equal(oreq.body.text.format.type, 'json_schema');
  assert.equal(oreq.body.text.format.strict, true);
  assert.match(JSON.stringify(oreq.body.text), /"maxItems":5/);
  const g = await runWith('gemini', [valid], ['rock', '--provider', 'gemini', '--out', join(dir, 'g.json')], { GEMINI_API_KEY: KEY });
  assert.equal(g.code, 0, g.stderr);
  const [greq] = g.requests;
  assert.equal(greq.headers['x-goog-api-key'], KEY);
  assert.equal(greq.body.response_format.mime_type, 'application/json');
  assert.equal(greq.body.response_format.schema.properties.tracks.type, 'array');
});

test('the Claude schema has no maxItems (rejected by its structured outputs)', async () => {
  const r = await runWith('claude', [valid], ['rock', '--provider', 'claude', '--out', join(tmp(), 'c.json')], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.doesNotMatch(JSON.stringify(r.requests[0].body.output_config), /maxItems/);
});

test('prompt mode prints the prompt and the schema without network, and validates a pasted answer', () => {
  const dir = tmp();
  const printed = spawnSync(process.execPath, [suggest, 'Chocolate - The 1975', '--provider', 'prompt', '--bpm', '100'], { encoding: 'utf8', env: { PATH: process.env.PATH } });
  assert.equal(printed.status, 0, printed.stderr);
  assert.match(printed.stdout, /Chocolate - The 1975/);
  assert.match(printed.stdout, /Closed Hi-Hat/);
  assert.match(printed.stdout, /"tracks"/);
  assert.match(printed.stdout, /bpm must be 100/);

  const answer = join(dir, 'answer.json');
  writeFileSync(answer, `Here you go:\n\`\`\`json\n${JSON.stringify(valid)}\n\`\`\`\n`);
  const out = join(dir, 'rock.json');
  const checked = spawnSync(process.execPath, [suggest, 'rock', '--provider', 'prompt', '--response', answer, '--out', out], { encoding: 'utf8', env: { PATH: process.env.PATH } });
  assert.equal(checked.status, 0, checked.stderr);
  assert.equal(checked.stdout, `Wrote AI drum pattern "Rock 8ths" to ${out} (prompt, manual, 1 attempt)\n`);
  const written = JSON.parse(readFileSync(out, 'utf8'));
  assert.equal(written.provider, 'prompt');
  assert.equal(written.source, 'ai-draft');
});

test('a pasted answer that is invalid fails with the validator message and writes nothing', () => {
  const dir = tmp();
  const answer = join(dir, 'answer.json');
  writeFileSync(answer, JSON.stringify(invalid));
  const out = join(dir, 'rock.json');
  const r = spawnSync(process.execPath, [suggest, 'rock', '--provider', 'prompt', '--response', answer, '--out', out], { encoding: 'utf8', env: { PATH: process.env.PATH } });
  assert.equal(r.status, 1);
  assert.equal(r.stdout, '');
  assert.equal(r.stderr, `error: Kick: character "z" is not valid in the grid (use X, x, o, . or -)\n${USAGE}\n`);
  assert.equal(existsSync(out), false);
});

test('the requested meter and bars are enforced and the requested bpm replaces the model one', async () => {
  const waltz = {
    ...valid,
    name: 'Waltz',
    meter: '3/4',
    bars: 2,
    bpm: 120,
    tracks: [{ instrument: 'Kick', grid: 'x...........x...........' }],
  };
  const dir = tmp();
  const out = join(dir, 'waltz.json');
  const r = await runWith('claude', [valid, waltz], ['waltz', '--meter', '3/4', '--bars', '2', '--bpm', '90', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 0, r.stderr);
  assert.equal(r.requests.length, 2);
  assert.match(JSON.stringify(r.requests[0].body.messages), /meter must be \\"3\/4\\"/);
  assert.match(JSON.stringify(r.requests[1].body.messages), /meter 4\/4 differs from the requested 3\/4/);
  const written = JSON.parse(readFileSync(out, 'utf8'));
  assert.equal(written.bpm, 90);
  assert.equal(written.meter, '3/4');
  assert.equal(written.bars, 2);

  const wrongBars = await runWith('claude', [{ ...waltz, bars: 1, tracks: [{ instrument: 'Kick', grid: 'x' }] }], ['waltz', '--meter', '3/4', '--bars', '2', '--provider', 'claude', '--out', join(dir, 'w2.json')], { ANTHROPIC_API_KEY: KEY });
  assert.equal(wrongBars.code, 1);
  assert.match(wrongBars.stderr, /bars 1 differs from the requested 2/);
});

test('an existing --out is refused before any billed request and never overwritten', async () => {
  const out = join(tmp(), 'rock.json');
  writeFileSync(out, 'keep me');
  const r = await runWith('claude', [valid], ['rock', '--provider', 'claude', '--out', out], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.equal(r.requests.length, 0);
  assert.equal(r.stderr, `error: ${out} already exists; choose another --out\n${USAGE}\n`);
  assert.equal(readFileSync(out, 'utf8'), 'keep me');
});

test('without --out the pattern goes to presets/drums/ai/<name>.json and a second run never overwrites it', async () => {
  const cwd = tmp();
  const args = ['rock', '--provider', 'claude'];
  const first = await runWith('claude', [valid], args, { ANTHROPIC_API_KEY: KEY }, 200, cwd);
  assert.equal(first.code, 0, first.stderr);
  const target = join(cwd, 'presets/drums/ai/rock-8ths.json');
  assert.equal(first.stdout, `Wrote AI drum pattern "Rock 8ths" to presets/drums/ai/rock-8ths.json (claude, claude-opus-5-6, 1 attempt)\n`);
  const before = readFileSync(target, 'utf8');
  const second = await runWith('claude', [{ ...valid, bpm: 140 }], args, { ANTHROPIC_API_KEY: KEY }, 200, cwd);
  assert.equal(second.code, 1);
  assert.equal(second.stderr, `error: presets/drums/ai/rock-8ths.json already exists; choose another --out\n${USAGE}\n`);
  assert.equal(readFileSync(target, 'utf8'), before);
});

test('a model-chosen name cannot carry a path into the default file name', async () => {
  const cwd = tmp();
  const r = await runWith('claude', [{ ...valid, name: '../../Evil Name/x' }], ['rock', '--provider', 'claude'], { ANTHROPIC_API_KEY: KEY }, 200, cwd);
  assert.equal(r.code, 0, r.stderr);
  assert.ok(existsSync(join(cwd, 'presets/drums/ai/evil-name-x.json')));
});

test('answers with a repeated or unknown instrument are rejected', async () => {
  const dupe = { ...valid, tracks: [valid.tracks[0], { instrument: ' kick ', grid: 'x' }] };
  const r = await runWith('claude', [dupe], ['rock', '--provider', 'claude', '--out', join(tmp(), 'd.json')], { ANTHROPIC_API_KEY: KEY });
  assert.equal(r.code, 1);
  assert.match(r.stderr, /after 3 attempts: instrument "Kick" appears twice/);
  const cowbell = { ...valid, tracks: [{ instrument: 'Cowbell', grid: 'x' }] };
  const c = spawnSync(process.execPath, [suggest, 'rock', '--provider', 'prompt', '--response', (() => { const f = join(tmp(), 'a.json'); writeFileSync(f, JSON.stringify(cowbell)); return f; })()], { encoding: 'utf8', env: { PATH: process.env.PATH } });
  assert.equal(c.status, 1);
  assert.match(c.stderr, /^error: unknown instrument "Cowbell" \(use: E-Kick, Kick/);
});

for (const [title, args, message] of [
  ['no request', [], 'missing "<song - artist>|<genre>"'],
  ['a second positional argument', ['a', 'b'], 'unexpected argument "b"'],
  ['an unknown option', ['rock', '--loud'], 'unknown option --loud'],
  ['an unknown provider', ['rock', '--provider', 'bard'], 'unknown provider "bard"'],
  ['a bpm below 40', ['rock', '--bpm', '39'], '--bpm must be a whole number 40..250'],
  ['a fractional bpm', ['rock', '--bpm', '100.5'], '--bpm must be a whole number 40..250'],
  ['a meter the pedal cannot hold', ['rock', '--meter', '13/4'], '--meter must look like 4/4 or 6/8 (1-12 beats of quarter or eighth notes)'],
  ['bars 17', ['rock', '--bars', '17'], '--bars must be a whole number 1..16'],
  ['a request over 200 characters', ['x'.repeat(201)], 'the request must be up to 200 characters'],
  ['a flag without value', ['rock', '--bpm'], '--bpm needs a value'],
  ['--response without prompt', ['rock', '--response', 'x.json'], '--response needs --provider prompt'],
]) {
  test(`usage error: ${title}`, () => {
    const r = spawnSync(process.execPath, [suggest, ...args], { encoding: 'utf8', env: { PATH: process.env.PATH } });
    assert.equal(r.status, 1);
    assert.equal(r.stdout, '');
    assert.equal(r.stderr, `error: ${message}\n${USAGE}\n`);
  });
}

test('--help prints the usage', () => {
  const r = spawnSync(process.execPath, [suggest, '--help'], { encoding: 'utf8' });
  assert.equal(r.status, 0);
  assert.equal(r.stdout, `${USAGE}\n`);
});
