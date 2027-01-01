# The 1975 - GP-200 presets

- Starting points inspired by the recorded guitar parts, not transcriptions. Adam Hann's core sound is a bright clean amp (Roland JC-120 / Fender Twin) with a stereo chorus (MXR M134), compression and short delays; the heavier songs add a Rat or a fuzz.
- Delay times are fixed in milliseconds from an approximate tempo (Sync OFF). Tap tempo or adjust Time if your version of the song differs.
- Levels are not matched against a real rig: set the VOL block per preset at rehearsal volume.
- EXP 1 controls the VOL block on every preset (device default), handy for volume swells.
- Scenes (Custom 0.8.4 only): the saved preset is BASE; the firmware supports up to eight captured scenes A-H plus BASE. These guides list only research-documented sections (A-D), leaving E-H free for your own variations.

## Scenes (Custom firmware 0.8.4)

Custom 0.8.4 supports up to eight captured scenes A-H plus the saved BASE preset.
- Layout: FS5-FS8 tap selects A-D; FS1-FS4 tap selects E-H. Hold FS3 or FS4 for Capture.
- Capture: set the sound, hold Capture for 2 seconds, tap the destination, then release. For A-D use FS4 then FS5-FS8; for E-G use FS4 then FS1-FS3; for H use FS3 then FS4.
- Scenes share the preset storage and chain. Keep changes small: a capture with many parameter changes can silently fail to fit, so recheck it after reloading.
- These guides list only research-documented scenes A-D. E-H remain free for your own variations.

## Chocolate

- File: `01-Chocolate.prst` (patch name `75 Chocolate`)
- Album: The 1975 (2013)
- Approx. tempo: 100 BPM
- Guitar: Single coils (Strat neck+middle) or a semi-hollow neck pickup. Muted, rhythmic picking.
- Drums: pattern 48 "Pop 1" at 100 BPM (load_song leaves the pedal on it)

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 45, Volume 55 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 30, Tone 60, Volume 60 |
| AMP | J-120 CL | on | Gain 40, Bass 40, Middle 55, Treble 65, Bright 1 |
| NR | Gate 2 | on | Threshold 15, Attack 25, Release 60 |
| CAB | J-120 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | on | Depth 45, Rate 0.8, Volume 50, Sync 0 |
| DLY | Analog | on | Mix 15, Time 150, Feedback 15, Sync 0, Trail 0 |
| RVB | Room | on | Mix 20, Pre Delay 50, Decay 35, Trail 0 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 106 of 380 bytes
- Scene A: Dry rhythm: MOD off, DLY Mix 8.
- Scene B: Lead line: DST on, DLY Mix 25, Feedback 25.
- Scene C: Big chorus: MOD Depth 65, RVB Mix 30.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## The Sound

- File: `02-The-Sound.prst` (patch name `75 The Sound`)
- Album: I like it when you sleep... (2016)
- Approx. tempo: 120 BPM
- Guitar: Bridge+middle single coil, staccato funk chords.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | S-Comp | on | Threshold 35, Ratio 55, Volume 55, Attack 30, Release 40, Tone 60, Blend 70 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Blues OD | off | Gain 35, Tone 55, Volume 60 |
| AMP | J-120 CL | on | Gain 35, Bass 35, Middle 50, Treble 70, Bright 1 |
| NR | Gate 2 | on | Threshold 15, Attack 25, Release 60 |
| CAB | J-120 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | M-Chorus | on | Mix 35, Rate 0.6, Filter 50, Depth L 50, Depth C 50, Depth R 50, Sync 0 |
| DLY | Pure | on | Mix 12, Time 250, Feedback 15, Sync 0, Trail 0 |
| RVB | Plate | on | Mix 18, Decay 35, High Damp 50, Trail 0 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 112 of 380 bytes
- Scene A: Chorus hits: MOD Mix 50, RVB Mix 25.
- Scene B: Solo/fills: DST on, DLY Mix 22.
- Scene C: Breakdown: MOD off, DLY off, RVB Mix 10.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Robbers

- File: `03-Robbers.prst` (patch name `75 Robbers`)
- Album: The 1975 (2013)
- Approx. tempo: 85 BPM
- Guitar: Neck pickup, clean arpeggios; dig in for the outro.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 30, Volume 50 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Blues OD | off | Gain 45, Tone 55, Volume 60 |
| AMP | Dark Twin | on | Gain 30, Volume 55, Bass 45, Middle 45, Treble 60, Bright 1 |
| NR | Gate 2 | on | Threshold 12, Attack 25, Release 60 |
| CAB | Dark Twin | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | off | Depth 35, Rate 0.5, Volume 50, Sync 0 |
| DLY | Tape | on | Mix 22, Time 530, Feedback 30, Sync 0, Trail 1 |
| RVB | Hall | on | Mix 35, Pre Delay 30, Decay 60, Trail 1 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 100 of 380 bytes
- Scene A: Chorus: MOD on.
- Scene B: Outro: DST on, DLY Mix 30, RVB Mix 40.
- Scene C: Intro wash: RVB Mix 50, Decay 75, DLY Feedback 45.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Somebody Else

- File: `04-Somebody-Else.prst` (patch name `75 Somebody Else`)
- Album: I like it when you sleep... (2016)
- Approx. tempo: 101 BPM
- Guitar: Neck pickup, soft attack; use EXP 1 for volume swells.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 50, Volume 50 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 20, Tone 50, Volume 55 |
| AMP | Dark Twin | on | Gain 25, Volume 55, Bass 50, Middle 45, Treble 55, Bright 1 |
| NR | Gate 2 | off | Threshold 20, Attack 25, Release 60 |
| CAB | Dark Twin | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | on | Depth 35, Rate 0.4, Volume 50, Sync 0 |
| DLY | Ambience 1 | on | Mix 30, Time 445, Feedback 45, Level 50, Mod 100, Tone 50, Sync 0, Trail 1 |
| RVB | Shimmer | on | Mix 35, Pre Delay 40, Decay 70, Lo End 0, Hi End 0, Trail 1 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 112 of 380 bytes
- Scene A: Clearer chords: RVB Mix 20, DLY Mix 18.
- Scene B: Lead: DST on, DLY Mix 35.
- Scene C: Ambient tail: RVB Mix 55, Decay 90.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Sex

- File: `05-Sex.prst` (patch name `75 Sex`)
- Album: The 1975 (2013)
- Approx. tempo: 150 BPM
- Guitar: Bridge humbucker or bridge single coil, power chords and the main riff.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | Micro Boost | off | Gain 40 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Darktale | on | Gain 55, Filter 45, Volume 55 |
| AMP | UK 800 | on | Gain 35, Presence 55, Volume 50, Bass 50, Middle 60, Treble 55 |
| NR | Gate 2 | on | Threshold 30, Attack 25, Release 60 |
| CAB | UK GRN 1 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | off | Depth 45, Rate 0.8, Volume 50, Sync 0 |
| DLY | Analog | on | Mix 12, Time 380, Feedback 20, Sync 0, Trail 0 |
| RVB | Room | on | Mix 18, Pre Delay 50, Decay 40, Trail 0 |
| VOL | Volume | on | Volume 80 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 106 of 380 bytes
- Scene A: Clean verse: DST off, MOD on, AMP Gain 20.
- Scene B: Lead: PRE on, DLY Mix 20.
- Scene C: Bigger chorus: DST Gain 65, RVB Mix 25.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Girls

- File: `06-Girls.prst` (patch name `75 Girls`)
- Album: The 1975 (2013)
- Approx. tempo: 117 BPM
- Guitar: Middle or neck+middle single coil, clean funky strumming.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 40, Volume 55 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 30, Tone 60, Volume 60 |
| AMP | Silver Twin | on | Gain 35, Volume 55, Bass 40, Middle 50, Treble 65 |
| NR | Gate 2 | on | Threshold 15, Attack 25, Release 60 |
| CAB | Dark Twin | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | on | Depth 55, Rate 1, Volume 50, Sync 0 |
| DLY | Pure | on | Mix 10, Time 115, Feedback 10, Sync 0, Trail 0 |
| RVB | Room | on | Mix 18, Pre Delay 50, Decay 35, Trail 0 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 117 of 380 bytes
- Scene A: Chorus: MOD Depth 70, RVB Mix 25.
- Scene B: Solo: DST on, DLY Time 380, Mix 20.
- Scene C: Dry funk: MOD off, DLY off.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Love It If We Made It

- File: `07-Love-It-If-We-Made-It.prst` (patch name `75 Love It If We`)
- Album: A Brief Inquiry into Online Relationships (2018)
- Approx. tempo: 103 BPM
- Guitar: Bridge pickup, driven 8th-note rhythm.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | off | Sustain 30, Volume 50 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | on | Gain 25, Tone 55, Volume 65 |
| AMP | Foxy 30TB | on | Gain 50, Tone Cut 40, Volume 55, Bass 50, Treble 60, Char 1 |
| NR | Gate 2 | on | Threshold 25, Attack 25, Release 60 |
| CAB | FOXY 2 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | off | Depth 40, Rate 0.6, Volume 50, Sync 0 |
| DLY | Digital Delay S | on | Mix 15, Time 290, Feedback 20, Time R% 61.8, Spread 100, Level 50, Sync 0, Trail 0 |
| RVB | Plate | on | Mix 22, Decay 45, High Damp 50, Trail 0 |
| VOL | Volume | on | Volume 80 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 115 of 380 bytes
- Scene A: Chorus wall: AMP Gain 60, RVB Mix 30.
- Scene B: Clean break: DST off, AMP Gain 25, MOD on.
- Scene C: Bridge: DLY Mix 25, Feedback 35.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Give Yourself a Try

- File: `08-Give-Yourself-A-Try.prst` (patch name `75 Give Yourself`)
- Album: A Brief Inquiry into Online Relationships (2018)
- Approx. tempo: 125 BPM
- Guitar: Bridge single coil, tight muted single-note riff high on the neck.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | off | Sustain 30, Volume 50 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Sora Fuzz | on | Fuzz 65, Volume 55 |
| AMP | Foxy 30N | on | Gain 35, Tone Cut 40, Volume 50, Bright 1 |
| NR | Gate 2 | on | Threshold 35, Attack 10, Release 30 |
| CAB | FOXY 1 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | on | 125Hz -12, 400Hz -5, 800Hz 6, 1.6kHz 10, 4kHz 6, Volume 50 |
| MOD | G-Chorus | off | Depth 40, Rate 0.6, Volume 50, Sync 0 |
| DLY | Pure | off | Mix 10, Time 120, Feedback 10, Sync 0, Trail 0 |
| RVB | Room | on | Mix 12, Pre Delay 50, Decay 30, Trail 0 |
| VOL | Volume | on | Volume 80 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 97 of 380 bytes
- Scene A: Chords: EQ off, DST Fuzz 50.
- Scene B: Slap room: DLY on.
- Scene C: Clean: DST off, EQ off, MOD on.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## It's Not Living (If It's Not with You)

- File: `09-Its-Not-Living.prst` (patch name `75 Not Living`)
- Album: A Brief Inquiry into Online Relationships (2018)
- Approx. tempo: 114 BPM
- Guitar: Neck+middle single coil, bright jangly 80s strumming.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 45, Volume 55 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Blues OD | off | Gain 30, Tone 60, Volume 60 |
| AMP | J-120 CL | on | Gain 40, Bass 40, Middle 50, Treble 65, Bright 1 |
| NR | Gate 2 | on | Threshold 15, Attack 25, Release 60 |
| CAB | J-120 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | M-Chorus | on | Mix 45, Rate 0.7, Filter 50, Depth L 50, Depth C 50, Depth R 50, Sync 0 |
| DLY | Digital Delay S | on | Mix 18, Time 330, Feedback 25, Time R% 61.8, Spread 100, Level 50, Sync 0, Trail 0 |
| RVB | Plate | on | Mix 25, Decay 45, High Damp 50, Trail 0 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 109 of 380 bytes
- Scene A: Chorus: MOD Mix 60, DLY Mix 22.
- Scene B: Solo: DST on.
- Scene C: Dry: MOD off, DLY off.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## About You

- File: `10-About-You.prst` (patch name `75 About You`)
- Album: Being Funny in a Foreign Language (2022)
- Approx. tempo: 87 BPM
- Guitar: Neck humbucker or neck single coil, slow strums that ring out.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 35, Volume 50 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Lazaro | off | Sustain 45, Tone 40, Volume 50 |
| AMP | Dark Twin | on | Gain 35, Volume 55, Bass 50, Middle 45, Treble 55, Bright 0 |
| NR | Gate 2 | off | Threshold 20, Attack 25, Release 60 |
| CAB | Dark Twin | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | on | Depth 60, Rate 0.3, Volume 50, Sync 0 |
| DLY | Tape Delay S | on | Mix 30, Time 520, Feedback 45, Time R% 61.8, Spread 100, Wow & 50, Age 0, Scrape 100, Drive 0, Level 50, Sync 0, Trail 1 |
| RVB | Sweet Space | on | Mix 45, Pre Delay 30, Decay 80, Lo End 0, Hi End 0, Trail 1 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 106 of 380 bytes
- Scene A: Wall of sound: DST on, RVB Mix 55.
- Scene B: Clearer verse: RVB Mix 30, DLY Mix 20.
- Scene C: Outro: DST on, DLY Feedback 60, RVB Decay 95.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## I'm in Love with You

- File: `11-Im-In-Love-With-You.prst` (patch name `75 Im In Love`)
- Album: Being Funny in a Foreign Language (2022)
- Approx. tempo: 120 BPM
- Guitar: Middle single coil, bright pop strumming.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 45, Volume 55 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 30, Tone 60, Volume 60 |
| AMP | Foxy 30N | on | Gain 30, Tone Cut 45, Volume 55, Bright 1 |
| NR | Gate 2 | on | Threshold 15, Attack 25, Release 60 |
| CAB | FOXY 2 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | on | Depth 40, Rate 0.7, Volume 50, Sync 0 |
| DLY | Pure | on | Mix 12, Time 250, Feedback 15, Sync 0, Trail 0 |
| RVB | Room | on | Mix 20, Pre Delay 50, Decay 40, Trail 0 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 112 of 380 bytes
- Scene A: Chorus: MOD Depth 55, RVB Mix 28.
- Scene B: Solo: DST on, DLY Mix 20.
- Scene C: Dry: MOD off, DLY off.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Settle Down

- File: `12-Settle-Down.prst` (patch name `75 Settle Down`)
- Album: The 1975 (2013)
- Approx. tempo: 118 BPM
- Guitar: Neck+middle single coil, choppy 16th-note funk.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | S-Comp | on | Threshold 30, Ratio 50, Volume 55, Attack 30, Release 40, Tone 60, Blend 65 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 30, Tone 60, Volume 60 |
| AMP | J-120 CL | on | Gain 35, Bass 40, Middle 50, Treble 65, Bright 1 |
| NR | Gate 2 | on | Threshold 15, Attack 25, Release 60 |
| CAB | J-120 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | on | Depth 55, Rate 0.9, Volume 50, Sync 0 |
| DLY | Pure | on | Mix 10, Time 125, Feedback 10, Sync 0, Trail 0 |
| RVB | Room | on | Mix 18, Pre Delay 50, Decay 35, Trail 0 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 117 of 380 bytes
- Scene A: Chorus: MOD Depth 70, RVB Mix 25.
- Scene B: Lead: DST on, DLY Time 380, Mix 20.
- Scene C: Dry funk: MOD off, DLY off.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## I Always Wanna Die (Sometimes)

- File: `14-I-Always-Wanna-Die.prst` (patch name `75 Always Wanna`)
- Album: A Brief Inquiry into Online Relationships (2018)
- Approx. tempo: 96 BPM
- Guitar: Clean neck pickup, slow arpeggios and open chords; let the notes ring. Use EXP 1 for volume swells.
- Dual Chain (Custom firmware): before the split PRE WAH DST AMP NR CAB · path A EQ · path B MOD DLY · after the merge RVB VOL
- Dual Chain values: BLEND 45 (0 = path A, 100 = path B), ALIGN 0, phase normal
- Live pan (not stored in the preset; load_song sets it when this preset is the active one): A -30, B 30
- **Unverified draft:** Dual Chain design draft, not researched against the recording: the routing is a tone-design idea, and the tempo and settings are approximate. Unverified: check by ear and on the pedal before using it live.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 45, Volume 50 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 20, Tone 50, Volume 55 |
| AMP | Dark Twin | on | Gain 22, Volume 55, Bass 50, Middle 45, Treble 55, Bright 1 |
| NR | Gate 2 | off | Threshold 20, Attack 25, Release 60 |
| CAB | Dark Twin | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | on | 125Hz 0, 400Hz -3, 800Hz 0, 1.6kHz 0, 4kHz -6, Volume 50 |
| MOD | M-Chorus | on | Mix 100, Rate 0.4, Filter 50, Depth L 45, Depth C 40, Depth R 45, Sync 0 |
| DLY | Ambience 1 | on | Mix 100, Time 469, Feedback 45, Level 50, Mod 100, Tone 50, Sync 0, Trail 1 |
| RVB | Shimmer | on | Mix 25, Pre Delay 40, Decay 75, Lo End 0, Hi End 0, Trail 1 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 107 of 380 bytes
- Scene A: Verse: blend 35 (mostly dry path A), RVB Mix 20.
- Scene B: Build: blend 60, DLY Feedback 55.
- Scene C: Wash: blend 85 (mostly wet path B), RVB Mix 45, Decay 90.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Oh Caroline

- File: `15-Oh-Caroline.prst` (patch name `75 Oh Caroline`)
- Album: Being Funny in a Foreign Language (2022)
- Approx. tempo: 124 BPM
- Guitar: Bright clean chords, bridge pickup; the parallel chorus path (B) adds the width.
- Dual Chain (Custom firmware): before the split PRE WAH DST AMP NR CAB · path A EQ · path B MOD · after the merge DLY RVB VOL
- Dual Chain values: BLEND 50 (0 = path A, 100 = path B), ALIGN 0, phase normal
- Live pan (not stored in the preset; load_song sets it when this preset is the active one): A -50, B 50
- Drums: pattern 49 "Pop 2" at 124 BPM (load_song leaves the pedal on it)
- **Unverified draft:** Dual Chain design draft, not researched against the recording: the routing is a tone-design idea, and the tempo and settings are approximate. Unverified: check by ear and on the pedal before using it live.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 40, Volume 55 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 30, Tone 60, Volume 60 |
| AMP | J-120 CL | on | Gain 35, Bass 40, Middle 55, Treble 65, Bright 1 |
| NR | Gate 2 | on | Threshold 15, Attack 25, Release 60 |
| CAB | J-120 | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | M-Chorus | on | Mix 100, Rate 0.7, Filter 50, Depth L 50, Depth C 35, Depth R 50, Sync 0 |
| DLY | Digital Delay S | on | Mix 12, Time 363, Feedback 18, Time R% 61.8, Spread 100, Level 50, Sync 0, Trail 0 |
| RVB | Plate | on | Mix 20, Decay 40, High Damp 50, Trail 0 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 123 of 380 bytes
- Scene A: Verse: blend 35 (less chorus), MOD Rate 0.5.
- Scene B: Chorus: blend 65 (wider), DLY Mix 20.
- Scene C: Breakdown: blend 20 (nearly dry), DLY off, RVB Mix 12.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.

## Fallingforyou

- File: `16-Fallingforyou.prst` (patch name `75 Fallingforyou`)
- Album: The 1975 (2013)
- Approx. tempo: 90 BPM
- Guitar: Clean, soft picking near the neck; delay (path A) and reverb (path B) run side by side so the echoes stay clear.
- Dual Chain (Custom firmware): before the split PRE WAH DST AMP NR CAB EQ MOD · path A DLY · path B RVB · after the merge VOL
- Dual Chain values: BLEND 50 (0 = path A, 100 = path B), ALIGN 0, phase normal
- Live pan (not stored in the preset; load_song sets it when this preset is the active one): A -60, B 60
- **Unverified draft:** Dual Chain design draft, not researched against the recording: the routing is a tone-design idea, and the tempo and settings are approximate. Unverified: check by ear and on the pedal before using it live.

| Block | Effect | On | Settings |
| --- | --- | --- | --- |
| PRE | COMP | on | Sustain 40, Volume 50 |
| WAH | V-Wah | off | Range 50, Q 50, Volume 50, Position 50 |
| DST | Green OD | off | Gain 20, Tone 50, Volume 55 |
| AMP | Silver Twin | on | Gain 20, Volume 55, Bass 45, Middle 50, Treble 55 |
| NR | Gate 2 | off | Threshold 20, Attack 25, Release 60 |
| CAB | Dark Twin | on | Volume 50, Low Cut 19, High Cut 20001 |
| EQ | Guitar EQ 1 | off | 125Hz 0, 400Hz 0, 800Hz 0, 1.6kHz 0, 4kHz 0, Volume 50 |
| MOD | G-Chorus | off | Depth 30, Rate 0.5, Volume 50, Sync 0 |
| DLY | Tape | on | Mix 35, Time 500, Feedback 40, Sync 0, Trail 1 |
| RVB | Hall | on | Mix 35, Pre Delay 30, Decay 70, Trail 1 |
| VOL | Volume | on | Volume 85 |

**Documented scenes (Custom firmware):** BASE is the saved preset.

- Scene memory (estimate): 98 of 380 bytes
- Scene A: Verse: blend 35 (more echoes than reverb).
- Scene B: Chorus: blend 60 (more reverb), DLY Feedback 50.
- Scene C: Ambient tail: blend 80, RVB Mix 55, Decay 90.
- Scene D: Solo/level boost: VOL Volume +10 over the base value.
