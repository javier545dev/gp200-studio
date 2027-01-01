// Scene helpers: merge structured scene changes over BASE and estimate scene memory.
import { resolveBlock, routingWords, sceneRouting, SLOT_MODULES } from './prst.mjs';

/** Capacity of the four-scene (SC10) store in Custom firmware, from Goaltoday SceneLayout.Sc10Capacity. */
export const SC10_CAPACITY = 380;

const VOL_EXTRA_SLOTS = [13, 14];
const CHAIN_SLOT = 13;
const BLEND_SLOT = 14;
const FOUR = ['A', 'B', 'C', 'D'];
const bits = (value) => {
  const view = new DataView(new ArrayBuffer(4));
  view.setFloat32(0, value, true);
  return view.getInt32(0, true);
};
const SMALL = new Set(Array.from({ length: 201 }, (_, n) => bits(n)));

/** Block spec of `module` for a scene: the scene's change merged over the BASE block. */
export function sceneBlock(song, scene, module) {
  const base = song.blocks[module];
  const change = scene?.changes?.[module];
  if (!change) return base;
  return { ...base, on: change.on ?? base.on, params: { ...base.params, ...change.params } };
}

/**
 * Parameter words (float32 bit patterns) addressed per (module, slot), as Goaltoday Sc10Capacity.Estimate does. A Dual Chain song's VOL
 * words 13/14 are the packed CHAIN word and the BLEND of the scene's routing (the base routing with the scene's blend/align/inverted).
 */
export function sceneWords(song, scene) {
  const words = [];
  const routing = sceneRouting(song, scene);
  const chain = routing ? routingWords(routing) : null;
  for (const [m, module] of SLOT_MODULES.entries()) {
    const { effect, values } = resolveBlock(module, sceneBlock(song, scene, module));
    const slots = [...new Set([...effect.params.map((p) => p.idx), ...(m === 10 ? VOL_EXTRA_SLOTS : [])])].sort((a, b) => a - b);
    for (const slot of slots) {
      if (m === 10 && chain && slot === CHAIN_SLOT) words.push(chain.chain);
      else if (m === 10 && chain && slot === BLEND_SLOT) words.push(chain.blend);
      else words.push(bits(values[slot]));
    }
  }
  return words;
}

/**
 * Port of Goaltoday Sc10Capacity.Estimate (editor 0.8.4): 74 bytes of header, then per scene
 * a run of words equal to the reference costs 2 bytes (max 255 words), a small integer 0..200 costs 1, any
 * other word 5. Scene A is compared with BASE, scenes B-D with scene A. It is an estimate, not the firmware encoder.
 */
export function estimateSc10(baseWords, sceneWords4) {
  if (sceneWords4.length !== 4) throw new Error('SC10 requires four scenes');
  let size = 74;
  sceneWords4.forEach((words, a) => {
    const ref = a === 0 ? baseWords : sceneWords4[0];
    for (let i = 0; i < words.length; ) {
      let run = 0;
      while (i + run < words.length && run < 255 && words[i + run] === ref[i + run]) run++;
      if (run > 0) {
        size += 2;
        i += run;
        continue;
      }
      size += SMALL.has(words[i]) ? 1 : 5;
      i++;
    }
  });
  return size;
}

/**
 * Estimated SC10 bytes for a song whose scenes are all within A-D, or null when it has no scenes or uses E-H
 * (the eight-scene store needs Goaltoday WideSize, not ported). Missing A-D slots are counted as BASE, which is
 * what the firmware stores in an unused slot.
 */
export function songSceneSize(song) {
  const ids = Object.keys(song.scenes ?? {});
  if (ids.length === 0 || ids.some((id) => !FOUR.includes(id))) return null;
  return estimateSc10(sceneWords(song, null), FOUR.map((id) => sceneWords(song, song.scenes[id] ?? null)));
}
