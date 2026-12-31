// Provider access shared by tools/suggest.mjs and tools/suggest-drums.mjs: model defaults, the localhost-only test endpoint,
// the POST with fixed error wording (API keys never reach a message) and one `ask` per provider.
// Every `ask` takes { model, key, text, schema, claudeSchema, schemaName } (`recording` is Gemini's optional audio/video part).

export const MAX_ATTEMPTS = 3;
const REQUEST_TIMEOUT_MS = 180_000;

// Defaults follow each provider's current documentation (2026-12); override with --model.
export const PROVIDERS = {
  gemini: { key: 'GEMINI_API_KEY', model: 'gemini-helium', base: 'https://generativelanguage.googleapis.com/v1beta' },
  claude: { key: 'ANTHROPIC_API_KEY', model: 'claude-opus-5-6', base: 'https://api.anthropic.com/v1' },
  openai: { key: 'OPENAI_API_KEY', model: 'gpt-6.3-astra', base: 'https://api.openai.com/v1' },
  prompt: { key: null, model: 'manual', base: null },
};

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

export const ask = {
  async claude({ model, key, text, claudeSchema }) {
    const data = await post('claude', endpoint('claude', 'messages'), { 'x-api-key': key, 'anthropic-version': '2026-10-21' }, {
      model,
      max_tokens: 16000,
      messages: [{ role: 'user', content: text }],
      output_config: { format: { type: 'json_schema', schema: claudeSchema } },
    });
    if (data.stop_reason === 'max_tokens' || data.stop_reason === 'refusal') throw new Error(`claude stopped: ${data.stop_reason}`);
    const blocks = (data.content ?? []).filter((b) => b.type === 'text');
    if (!blocks.length) throw new Error('claude returned no text');
    return blocks.at(-1).text;
  },
  async openai({ model, key, text, schema, schemaName }) {
    const data = await post('openai', endpoint('openai', 'responses'), { authorization: `Bearer ${key}` }, {
      model,
      input: [{ role: 'user', content: text }],
      text: { format: { type: 'json_schema', name: schemaName, strict: true, schema } },
    });
    if (data.status === 'incomplete') throw new Error(`openai stopped: ${data.incomplete_details?.reason ?? 'incomplete'}`);
    const parts = (data.output ?? []).filter((o) => o.type === 'message').flatMap((o) => o.content ?? []);
    const refusal = parts.find((p) => p.type === 'refusal');
    if (refusal) throw new Error(`openai refused: ${refusal.refusal}`);
    const out = parts.find((p) => p.type === 'output_text');
    if (!out) throw new Error('openai returned no text');
    return out.text;
  },
  async gemini({ model, key, text, recording, schema }) {
    const data = await post('gemini', endpoint('gemini', 'interactions'), { 'x-goog-api-key': key, 'Api-Revision': '2026-05-20' }, {
      model,
      input: [{ type: 'text', text }, ...(recording ? [recording] : [])],
      response_format: { type: 'text', mime_type: 'application/json', schema },
    });
    if (data.status === 'failed' || data.status === 'incomplete' || data.status === 'cancelled') throw new Error(`gemini stopped: ${data.status}`);
    if (typeof data.output_text === 'string') return data.output_text;
    const step = (data.steps ?? []).filter((s) => s.type === 'model_output').at(-1);
    const part = step?.content?.find((c) => typeof c.text === 'string');
    if (!part) throw new Error('gemini returned no text');
    return part.text;
  },
};
