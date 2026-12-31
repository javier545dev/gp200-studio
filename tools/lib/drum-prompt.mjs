// Prompt, JSON schema and answer conversion for AI drum patterns. Used by tools/suggest-drums.mjs.
import { checkDrumPattern, INSTRUMENTS, LIMITS } from './drums.mjs';
import { withoutMaxItems } from './prompt.mjs';

/**
 * The provider-neutral answer: instrument rows are a list of { instrument, grid } because strict structured outputs
 * (OpenAI, Gemini) cannot describe a free-form map; `toPattern` folds them into the library's `steps` object.
 */
export const DRUM_SCHEMA = {
  type: 'object',
  properties: {
    name: { type: 'string' },
    description: { type: 'string' },
    meter: { type: 'string' },
    bars: { type: 'integer' },
    bpm: { type: 'integer' },
    genre: { type: 'array', maxItems: LIMITS.genreMax, items: { type: 'string' } },
    tracks: {
      type: 'array',
      maxItems: INSTRUMENTS.length,
      items: {
        type: 'object',
        properties: { instrument: { type: 'string', enum: INSTRUMENTS }, grid: { type: 'string' } },
        required: ['instrument', 'grid'],
        additionalProperties: false,
      },
    },
  },
  required: ['name', 'description', 'meter', 'bars', 'bpm', 'genre', 'tracks'],
  additionalProperties: false,
};
/** Claude structured outputs reject array limits other than minItems 0/1. */
export const CLAUDE_DRUM_SCHEMA = withoutMaxItems(DRUM_SCHEMA);

/** `wanted` = { bpm?, meter?, bars? } from the command line; each one becomes a rule of the prompt. */
export function drumPrompt(request, wanted = {}) {
  return [
    `Design a drum pattern for the Valeton GP-200 drum machine that fits: ${request}.`,
    'The request is a song ("title - artist") or a genre/style. Base the groove (feel, tempo, meter, typical accents) on what is publicly known about the song or the style, and keep the pattern simple enough to play along with.',
    'Rules:',
    `- Use ONLY these instruments: ${INSTRUMENTS.join(', ')}.`,
    '- The pattern is a loop of `bars` bars in `meter` (1-12 beats of quarter or eighth notes, such as "4/4", "3/4" or "6/8"; 1-16 bars).',
    '- Each track is one instrument with a grid of sixteenth notes, one character per sixteenth from the start of the loop: "X" accent (velocity 127), "x" normal (100), "o" ghost note (60), "." or "-" silence. Spaces and "|" are ignored, so you may separate beats or bars with them.',
    '- A bar has 4 sixteenths per beat when the meter ends in /4 (4/4 = 16, 3/4 = 12) and 2 per beat when it ends in /8 (6/8 = 12, 12/8 = 24). A grid has at most bars x that many sixteenths; shorter grids end in silence.',
    `- At most four instruments may sound on the same sixteenth, and the whole pattern must stay under about 90 hits (the pedal stores ${LIMITS.capacity} bytes per pattern).`,
    `- name: 1-${LIMITS.nameMax} printable ASCII characters. genre: 1-${LIMITS.genreMax} lowercase tags of letters, digits and hyphens (for example "rock", "hip-hop"). bpm: the typical tempo, a whole number ${LIMITS.bpm[0]}-${LIMITS.bpm[1]}.`,
    '- description: one sentence on the feel and where the accents fall.',
    ...(wanted.meter ? [`- meter must be "${wanted.meter}".`] : []),
    ...(wanted.bars ? [`- bars must be ${wanted.bars}.`] : []),
    ...(wanted.bpm ? [`- bpm must be ${wanted.bpm}.`] : []),
    '- Answer with a single JSON object that matches the schema. No prose.',
  ].join('\n');
}

const isObject = (v) => typeof v === 'object' && v !== null && !Array.isArray(v);

/**
 * One model answer (already parsed JSON) -> the library pattern (without the provenance fields the CLI adds) and its validation.
 * `wanted` = { bpm?, meter?, bars? }: a requested bpm replaces the model's (it is only a hint); a different meter or bars is an
 * error the repair prompt reports. Throws with the validator's message.
 */
export function toPattern(answer, wanted = {}) {
  if (!isObject(answer)) throw new Error('the answer is not a JSON object');
  if (!Array.isArray(answer.tracks)) throw new Error('tracks must be a list');
  const seen = new Set();
  const rows = [];
  for (const track of answer.tracks) {
    if (!isObject(track) || typeof track.instrument !== 'string' || typeof track.grid !== 'string') throw new Error('each track needs an instrument and a grid, both text');
    if (seen.has(track.instrument)) throw new Error(`instrument "${track.instrument}" appears twice`);
    seen.add(track.instrument);
    rows.push([track.instrument, track.grid]);
  }
  const pattern = {
    format: 1,
    name: answer.name,
    ...(answer.description === undefined || answer.description === '' ? {} : { description: answer.description }),
    meter: answer.meter,
    bars: answer.bars,
    bpm: wanted.bpm ?? answer.bpm,
    genre: answer.genre,
    source: 'ai-draft',
    steps: Object.fromEntries(rows),
  };
  const checked = checkDrumPattern(pattern);
  if (wanted.meter && checked.meter !== wanted.meter) throw new Error(`meter ${checked.meter} differs from the requested ${wanted.meter}`);
  if (wanted.bars && checked.bars !== wanted.bars) throw new Error(`bars ${checked.bars} differs from the requested ${wanted.bars}`);
  return { pattern: { ...pattern, name: checked.name, meter: checked.meter }, checked };
}
