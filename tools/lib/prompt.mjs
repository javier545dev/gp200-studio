// Prompts and JSON schemas for AI drafts. Shared by tools/suggest.mjs and the contract tests (C# port parity).
import { readFileSync } from 'node:fs';
import { SLOT_MODULES } from './prst.mjs';


const catalog = Object.values(JSON.parse(readFileSync(new URL('../data/effects.json', import.meta.url), 'utf8')));

export function catalogText() {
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

export function basePrompt(request, hasRecording, measured) {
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
export function withoutMaxItems(schema) {
  if (Array.isArray(schema)) return schema.map(withoutMaxItems);
  if (!schema || typeof schema !== 'object') return schema;
  return Object.fromEntries(Object.entries(schema).filter(([k]) => k !== 'maxItems').map(([k, v]) => [k, withoutMaxItems(v)]));
}
export const CLAUDE_SCHEMA = withoutMaxItems(DRAFT_SCHEMA);

export const repairPrompt = (prompt, previous, error) =>
  `${prompt}\n\nYour previous answer was:\n${previous}\n\nIt failed validation with: ${error}\nReturn the complete corrected JSON object.`;

/** The song spec back in the provider-neutral draft shape, so the model edits what it would return. */
export function toDraft(song, notes) {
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

export const refinePrompt = (prompt, draft, feedback) =>
  `${prompt}\n\nCurrent preset (JSON, same schema):\n${JSON.stringify(draft)}\n\nRevise it with this feedback from the player: ${feedback}\nChange only what the feedback needs and keep the rest as it is. Return the complete JSON object.`;

