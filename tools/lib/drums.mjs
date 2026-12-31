// Drum pattern library (presets/drums/*.json) validation, shared by tools/suggest-drums.mjs and the contract tests.
//
// A library pattern is the argument set of the gateway's `build_drum_pattern` (name, meter, bars, bpm, steps) plus library
// metadata (format, description, genre tags, source and, for AI drafts, request/provider/model). app/Ai/Drums/DrumLibrary.cs
// is the C# port; the error texts below are part of the contract (fixtures/ai/drums.json).

/** The drum grid's rows, in the order the pedal's voices use (app/Studio/Device/DrumPatterns.cs `Instruments`). */
export const INSTRUMENTS = ['E-Kick', 'Kick', 'Rim / Snare', 'E-Snare', 'Clap', 'Snare', 'Closed Hi-Hat', 'Open Hi-Hat', 'Ride'];
export const SOURCES = ['ai-draft', 'user'];
export const LIMITS = { bpm: [40, 250], bars: [1, 16], beats: [1, 12], nameMax: 40, textMax: 200, descriptionMax: 200, genreMax: 5, tagMax: 24, velocity: [1, 127], simultaneous: 4, capacity: 400 };

const FIELDS = ['format', 'name', 'description', 'meter', 'bars', 'bpm', 'genre', 'source', 'request', 'provider', 'model', 'steps'];
const TEXT_FIELDS = ['request', 'provider', 'model'];
const TAG = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;
const METER = /^([0-9]{1,2})\/(4|8)$/;
const GRID = { X: 127, x: 100, o: 60, O: 60 };
const isText = (v) => typeof v === 'string';
const isObject = (v) => typeof v === 'object' && v !== null && !Array.isArray(v);

function whole(value, field, [min, max]) {
  if (typeof value !== 'number') throw new Error(`${field} must be a number`);
  if (!Number.isInteger(value)) throw new Error(`${field} must be a whole number ${min}..${max}`);
  if (value < min || value > max) throw new Error(`${field} ${value} outside ${min}..${max}`);
  return value;
}

/**
 * Validate one library pattern (the parsed JSON). Returns the normalized pattern
 * `{ name, meter, beats, unit, bars, bpm, genre, source, stepsPerBar, steps, hits: [{ step, instrument, velocity }], bytes }`
 * (hits sorted by step, then by grid row; `bytes` is what the pedal stores: 2 per hit, 2 per distinct tick after the first,
 * 6 for the tail, end marker and meter word) or throws with the message the C# port throws.
 */
export function checkDrumPattern(value) {
  const fail = (message) => { throw new Error(message); };
  if (!isObject(value)) fail('expected a JSON object');
  for (const field of Object.keys(value)) if (!FIELDS.includes(field)) fail(`unknown field "${field}"`);
  const has = (field) => Object.hasOwn(value, field);

  if (has('format') && value.format !== 1) fail('format must be 1');

  if (!has('name')) fail(`name is required (1-${LIMITS.nameMax} printable ASCII characters)`);
  if (!isText(value.name)) fail('name must be text');
  const name = value.name.trim();
  if (name.length < 1 || name.length > LIMITS.nameMax || /[^\x20-\x7e]/.test(name)) fail(`name must be 1-${LIMITS.nameMax} printable ASCII characters`);

  if (has('description') && (!isText(value.description) || value.description.length > LIMITS.descriptionMax)) {
    fail(`description must be text of up to ${LIMITS.descriptionMax} characters`);
  }

  if (!has('meter')) fail('meter is required (for example "4/4")');
  if (!isText(value.meter)) fail('meter must be text such as "4/4"');
  const meter = value.meter.trim();
  const m = METER.exec(meter);
  const [beats, unit] = m ? [Number(m[1]), Number(m[2])] : [0, 0];
  if (!m || beats < LIMITS.beats[0] || beats > LIMITS.beats[1]) {
    fail(`meter "${meter}" is not valid (1-12 beats of quarter or eighth notes, such as "4/4" or "6/8")`);
  }

  if (!has('bars')) fail(`bars is required (${LIMITS.bars[0]}-${LIMITS.bars[1]})`);
  const bars = whole(value.bars, 'bars', LIMITS.bars);
  if (!has('bpm')) fail(`bpm is required (${LIMITS.bpm[0]}-${LIMITS.bpm[1]})`);
  const bpm = whole(value.bpm, 'bpm', LIMITS.bpm);

  if (!has('genre')) fail(`genre is required (a list of 1-${LIMITS.genreMax} tags)`);
  if (!Array.isArray(value.genre) || value.genre.length < 1 || value.genre.length > LIMITS.genreMax) fail(`genre must be a list of 1-${LIMITS.genreMax} tags`);
  const genre = [];
  for (const tag of value.genre) {
    if (!isText(tag) || tag.length > LIMITS.tagMax || !TAG.test(tag)) {
      fail(`genre tag "${tag}" must be lowercase letters, digits and hyphens (1-${LIMITS.tagMax} characters)`);
    }
    if (genre.includes(tag)) fail(`genre tag "${tag}" appears twice`);
    genre.push(tag);
  }

  if (!has('source')) fail('source is required ("ai-draft" or "user")');
  if (!SOURCES.includes(value.source)) fail('source must be "ai-draft" or "user"');

  for (const field of TEXT_FIELDS) {
    if (has(field) && (!isText(value[field]) || value[field].length > LIMITS.textMax)) fail(`${field} must be text of up to ${LIMITS.textMax} characters`);
  }

  const stepsPerBar = beats * (unit === 8 ? 2 : 4);
  const total = stepsPerBar * bars;
  const list = INSTRUMENTS.join(', ');
  if (!isObject(value.steps) || Object.keys(value.steps).length === 0) fail(`steps must be an object with at least one instrument (${list})`);

  const hits = [];
  const used = new Set();
  for (const [key, row] of Object.entries(value.steps)) {
    const index = INSTRUMENTS.findIndex((i) => i.toLowerCase() === key.trim().toLowerCase());
    if (index < 0) fail(`unknown instrument "${key}" (use: ${list})`);
    const instrument = INSTRUMENTS[index];
    if (used.has(instrument)) fail(`instrument "${instrument}" appears twice`);
    used.add(instrument);
    const placed = new Set();
    const add = (step, velocity) => {
      if (step < 0 || step >= total) fail(`${instrument}: step ${step} outside 0..${total - 1} (${stepsPerBar} sixteenths per bar)`);
      if (velocity < LIMITS.velocity[0] || velocity > LIMITS.velocity[1]) fail(`${instrument}: velocity ${velocity} outside 1..127`);
      if (placed.has(step)) fail(`${instrument}: step ${step} appears twice`);
      placed.add(step);
      hits.push({ step, instrument, velocity });
    };
    if (isText(row)) {
      let step = 0;
      for (const c of row) {
        if (c === ' ' || c === '|') continue;
        if (c === '.' || c === '-') {
          if (step >= total) fail(`${instrument}: the grid has more than ${total} steps`);
        } else if (Object.hasOwn(GRID, c)) add(step, GRID[c]);
        else fail(`${instrument}: character "${c}" is not valid in the grid (use X, x, o, . or -)`);
        step++;
      }
    } else if (Array.isArray(row)) {
      for (const item of row) {
        if (typeof item === 'number') {
          if (!Number.isInteger(item)) fail(`${instrument}: step ${item} must be a whole number`);
          add(item, 100);
        } else if (isObject(item) && typeof item.step === 'number') {
          if (!Number.isInteger(item.step)) fail(`${instrument}: step ${item.step} must be a whole number`);
          let velocity = 100;
          if (Object.hasOwn(item, 'velocity')) {
            if (typeof item.velocity !== 'number') fail(`${instrument}: velocity must be a number`);
            if (!Number.isInteger(item.velocity)) fail(`${instrument}: velocity must be a whole number 1..127`);
            velocity = item.velocity;
          }
          add(item.step, velocity);
        } else fail(`${instrument}: each step is a number (0 = first sixteenth) or {step, velocity}`);
      }
    } else fail(`${instrument}: use a grid ("x...x...") or a list of steps`);
  }
  if (hits.length === 0) fail('the pattern has no hits');
  hits.sort((a, b) => a.step - b.step || INSTRUMENTS.indexOf(a.instrument) - INSTRUMENTS.indexOf(b.instrument));
  const crowded = new Map();
  for (const hit of hits) crowded.set(hit.step, (crowded.get(hit.step) ?? 0) + 1);
  for (const [step, count] of crowded) if (count > LIMITS.simultaneous) fail(`at most four instruments at once: step ${step} has ${count}`);
  const bytes = 2 * hits.length + 2 * [...crowded.keys()].filter((step) => step > 0).length + 6;
  if (bytes > LIMITS.capacity) fail(`the pattern needs ${bytes} bytes, over the pedal's ${LIMITS.capacity}-byte limit`);

  return { name, meter, beats, unit, bars, bpm, genre, source: value.source, stepsPerBar, steps: total, hits, bytes };
}
