# "1975 THIEVES" — BOSS Katana MkII patch for "Robbers" (official BOSS)

Source: BOSS article "Patch Work: 'Robbers' by The 1975" (https://articles.boss.info/patch-work-robbers-by-the-1975/)
→ BOSS Tone Exchange liveset 4dfd0d94-5f1d-4173-a607-1d560b864d91, file `1975-thieves-katana.tsl`
(device "KATANA MkII", formatRev 0002), downloaded by the user with a Roland ID on 2026-12-20.

Decoded with the parameter map of `wiktor-jozwiak/haze` (crates/katana-core, generated from
BOSS TONE STUDIO for KATANA MkII 2.1.0) via a small dump example; full dump in
`1975-thieves-katana.dump.tsv`. Patch memo: empty.

## Active blocks (what is ON)

| Block | State | Values |
|---|---|---|
| Amp (preamp) | ON | Type 24 = **LEAD** (Katana panel channel); Gain **71**; Bass **43**; Middle **76**; Treble **19**; Presence 50; Level 37; Bright off |
| Reverb | **ON** | **HALL**; Reverb time 30 (Katana scale, ≈3.0 s); Pre-delay 10; Low cut idx 14; High cut idx 8; Density 5; Effect level **25**; Direct mix 100 |
| Cabinet resonance | — | MODERN |

## Present but OFF (switches = 0 in the patch)

| Block | Stored setting |
|---|---|
| Booster | Blues Drive (Drive 50, Bottom 10, Tone 0, Effect level 40) — **off** |
| MOD | Chorus — **off** |
| FX | Tremolo — **off** |
| Delay 1 | Analog, time 80 ms, feedback 12, effect level 82 — **off** |
| Noise suppressor | off |
| EQ | Parametric, flat — off |

Panel colour presets stored (used when the player turns a block on): Booster G/R/Y = Blues Drive /
Overdrive / Distortion; MOD = Chorus / Phaser 90E / Flanger 117E; Delay = Analog / Analog / Tape Echo;
Reverb = Hall / Spring / Hall.

## Findings

- The sound is a **mid-heavy, dark LEAD amp (Mid 76, Treble 19) with gain 71 and a long Hall reverb (≈3 s, level 25)**.
  No compressor, no delay, no drive pedal active.
- **tone-twin.com claim is false for this patch**: it said "BOSS CS-3 fast attack high level … DD-7 ~400 ms
  Feedback 3 Level 7 … as documented in the official BOSS tone patch for Robbers". The official Katana patch has
  no compressor and its delay is off. tone-twin is discarded as a source (like tonemirror).
- The separate official BOSS ME-80 live set describes the Robbers *lead* as compression + overdrive + delay + lots
  of hall. Both are BOSS-made, for different products; the Katana patch is the one with readable values.

## Proposed GP-200 translation (approximation unless stated)

| GP-200 block | Effect | Values | Origin |
|---|---|---|---|
| AMP | LEAD-type amp (candidate: `UK 800` or `Bog BlueV`) | Gain ≈ 55-65 on GP-200 scale, Bass 43, Middle 76, Treble 19, Presence 50 | EQ values = BOSS (same 0-100 scale); amp model and gain = approximation |
| RVB | `Hall` | Mix 25, Decay ≈ 60 (≈3 s), Pre Delay 10 | BOSS values; Decay mapping = approximation |
| DLY | `Analog` | off by default (Time tap / 100 BPM if enabled) | BOSS (off) |
| DST | `Blues OD` | off by default (Gain 50, Tone ~0-20, Volume 40) | BOSS (off, stored setting) |
| MOD | `G-Chorus` | off by default | BOSS (off) |
