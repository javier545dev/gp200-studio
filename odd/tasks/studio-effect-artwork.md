# Studio: effect artwork as block backgrounds

Branch `feat/effect-artwork` (from develop 840c38d).

## Specs

- **S1** (L1-L2) "agregar las imagenes que tiene la app oficial para cada modulo de efecto ampl cab y todo lo demas y de
  esa forma lo podemos poner como background en cada modulo segun su tipo": GP200 Studio uses the per-model artwork
  already in the repo (`app/Editor/Data/OfficialImages/effects_bg/<MODULE>/<ResourceName>.png`, NAM as
  `NAM/NAM_<ResourceName>.png`; 323 files, 1148x580; resolved like upstream `Editor/Source/UI/EffectArtwork.cs`) as the
  background of: each signal-chain block card, the inspector header of the selected block, and each model row/tile in
  the effect picker. A dark gradient keeps the text readable (WCAG-ish contrast on the labels); models without an image
  fall back to today's module color. Images are decoded at display size and cached (bounded).
- **S2** (L2) Own images folder: Ajustes gets "Carpeta de imágenes propia" (choose / clear); files there with the same
  relative names (`effects_bg/<MODULE>/<ResourceName>.png`, `NAM/NAM_<name>.png`) take priority over the repo images.
  The folder is only referenced by path in the app preferences; nothing is copied into the repo. Missing/invalid folder
  = repo images, no error.
- **S3** Coverage report: a test or dev check lists catalog models without artwork (by module) so the gaps are known.
- **S4** Strings via MacText.T; headless tests; screenshots regenerated (images must appear in the offscreen tool too).

- **S5** (L7) "podemos poner la imagen de fondo completo" (screenshot of the inspector for V-Wah: the artwork shows only
  as a thin band behind the header row): the inspector shows the selected block's artwork as the background of the
  WHOLE inspector panel (header, knobs area and the "En cada escena" row), not just the header band. A dark overlay
  keeps knobs, labels and values readable (contrast as in S1); the image covers the panel without distortion
  (UniformToFill, anchored so the pedal/amp stays visible, i.e. the left part of the upstream images where the device
  is drawn) and the white upstream background never shows as a bright area. Knob cards may get a slightly translucent
  surface so the art reads through. Fallback without image: today's look. The header band of S1 is replaced by this.

- **S6** (L9) "como hacemos que las imagenes no se vean cortadas sino que se puedan ver completamente bien": the
  artwork is shown whole and clearly, never cropped or dimmed behind a dark overlay. Upstream images are 1148x580 with
  the device centred (check whether the background is transparent or white per file). Replace the cover/overlay
  approach of S1/S5 with "contain" (Uniform) placements that do not overlap text:
  - chain block cards: the device image fully visible in its own area of the card (between the module/model labels and
    the ON/OFF row), centred, Uniform; bypassed cards keep a dimmed look;
  - inspector: a clearly visible, uncropped device image (Uniform) in a dedicated area of the inspector (e.g. a tile at
    the left of the knob cards or a band above them), sized so the device reads well; knobs and labels on the plain
    surface (no overlay);
  - effect picker / Effects list rows: a Uniform thumbnail at the left of each row (not a background band).
  If a file has a white background, auto-crop to the device bounds (content box ignoring near-white/transparent
  margins) and present it on a neutral rounded tile so it does not look like a bright hole; transparent files are
  placed directly. Missing image: current fallback. The S2 own folder and the S3 coverage keep working.

- **S7** (L10) "esto podemos ponerlo como una leyenda dentro del canva para que no quede ocupando espacio horizontal y
  se ve poco pulido tenerlo alli" (screenshot of the legend row under the signal chain: "De izquierda a derecha…",
  "Punteado…", "Ámbar…", "Arrastra para reordenar…"): the legend row below the signal-flow canvas
  (`app/Studio/UI/Flow/SignalFlowView.cs` ~l.420) is removed from the layout and becomes a compact legend inside the
  canvas: a small "?"/info button in a canvas corner (next to the zoom controls or the bottom-left corner) that opens a
  themed popover (HeaderMenu-like surface) listing the four items with their glyphs; optionally shown once expanded
  the first time, then collapsed (remember in preferences). The canvas gains the freed vertical space. Same texts
  (MacText), keyboard reachable, tooltip/automation name "Leyenda".

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S4 | gentle-ai-worker | implemented, uncommitted (awaiting review) | |
| T2 | S5 | gentle-ai-worker | implemented, uncommitted (awaiting review) | |

## Log

- **L1** (user, 2026-12-31): "como hacemos para agregar las imagenes que tiene la app oficial para cada modulo de efecto ampl cab y todo lo demas y de esa forma lo podemos poner como background en cada modulo segun su tipo"
- **L2** (user choice): "Sí: fondos en cadena, inspector y selector" (with the own-images folder option). Evidence: the
  repo images are project-created AI artwork, not Valeton's (upstream README "The source includes AI images in order to
  not distribute all original images"; docs/LIMITATIONS.md: original manufacturer illustrations omitted). Official
  Valeton images are never committed (copyright); the own-folder option covers them locally.
- **L3** (T1, 2026-12-31) Implementation. No csproj change was needed: Core already has `Content Include="../Editor/Data/**/*" LinkBase="Data"
  CopyToOutputDirectory`, which flows to Studio, Studio.Tests and `tools/Screenshots` (371 files under `Data/OfficialImages` in each output, 323 of them
  `effects_bg`). New: `Studio/UI/Artwork/EffectArtwork.cs` (service), `ArtworkBackdrop.cs` (layer), `Studio/UI/EffectArtwork.cs` (now
  `EffectArtworkPreferences`; the old unused port stub with that name was replaced, since files cannot be deleted by the worker the name stayed),
  `SettingsAreaWindow.Artwork.cs` (Ajustes → App → «Imágenes», one nav row after Audio: seven existing nav assertions in `SettingsAreaTests` /
  `AudioMonitorTests` were updated for the extra row). Backgrounds: `ChainBlock(..., model)` (`TileArt`), inspector header (`InspectorArt` in an
  `InspectorHeader` grid), `EffectPicker` rows (`PickerArt`, lazy: only rows near the viewport), Efectos list rows (`EffectsArt`, lazy).
- **L4** (T1) Coverage report (S3, `EffectArtworkTests.Coverage_of_the_default_MX42_catalog_...`, default MX42 catalog, unique module+resource pairs,
  resolved against the build output's `Data/OfficialImages`): **286/308 models have a picture (92.9 %)**; the test only asserts ≥ 80 % and > 250 models.
  Missing per module: AMP 72/73, CAB 61/72, DLY 22/23, DST 39/40, EQ 6/7, MOD 28/29, NAM 1/2, NR 4/5, PRE 31/32, RVB 15/16, VOL 1/2, WAH 6/7.
  Every module's gap includes `NONE` (12 in all); the only other gaps are ten CAB models: AC, AC Dream, OM, JUMBO, Bird, GA, Classic AC, Mandolin,
  Fretless Bass, Double Bass. Those keep today's module colour.
- **L5** (T1) Evidence. Contrast guard (`Over_the_brightest_possible_picture_...`): over pure white (the pictures have a white background on their
  right half) the shade keeps Text ≥ 8.6:1 (tile 9.3), Text2 ≥ 4.8:1 (tile 5.2), Accent ≥ 5.5:1 in the text zones of every style. RED/GREEN: the
  worker wrote the implementation before the tests, so there is no test-first RED. Instead each test group was checked by mutation (tests fail with the
  fault, pass without it): own folder ignored → `The_own_folder_wins...` and the corrupt-own-file test fail; cache bound removed → the entries, bytes
  and threads tests fail; `ChainBlock` ignoring its model → 4 UI tests fail; picker decoding every row up front → the lazy/scroll tests fail; decoder
  exceptions escaping → the missing/corrupt-file tests fail. A first run also caught a real bug (`AttachToRow` re-parented a control that still had its
  parent: picker and Efectos rows threw). Final: `dotnet test Studio.Tests` exit 0, 1220 passed / 0 failed (45 new: 27 in `EffectArtworkTests` and
  `EffectArtworkDecodeTests`, 18 in `EffectArtworkUiTests`); `dotnet build Studio` and `dotnet build tools/Screenshots` exit 0, 0 warnings.
- **L6** (T1) Screenshots regenerated in Spanish (`docs/screenshots`, 26 PNGs; the tool now stops if the pictures are not in its build output):
  the editor, compact editor and Efectos captures show the pictures; the new `settings-imagenes.png` is the Imágenes page; the other Settings captures
  changed only by the extra nav row. `area-ajustes.png` was written again by the tool (untracked, the worker cannot delete it).
- **L7** (user, 2026-12-31, screenshot of the V-Wah inspector): "podemos poner la imagen de fondo completo"
- **L8** (T2, 2026-12-31) S5 implemented. The inspector's picture is now ONE layer behind the whole panel: `Studio/UI/Artwork/ArtworkPanelLayer.cs` (new)
  is `InspectorArt` (+ `InspectorArtShade`), a sibling placed behind `InspectorBox` in a grid that `BuildSceneStrip` sets as the inspector content (the layer
  measures to nothing, so the box lays out exactly as before; a test compares the rectangles with and without a picture). `ArtworkStyle.Header` and the
  `InspectorHeader` grid are gone (`ArtworkStyle.Panel` replaces it). Brush: `UniformToFill`, `AlignmentX.Left` (the device is drawn on the left of the 1148x580
  pictures), `AlignmentY.Center`. Shade: vertical gradient, alpha 0.88 / 0.84 / 0.82 / 0.88 (floor 0.82 everywhere, because there is text everywhere);
  the knob cards use `ArtworkBackdrop.CardSurface` / `ChangedCardSurface` (Surface1 at alpha 0xCC) while a picture shows and the old opaque colours without one.
  Decode: at the panel's pixel size in four steps (384 / 576 / 864 / 1148 px wide, covering max(width, height x 1.98) x render scale, never past 1148);
  `Fit` (from the layer's `SizeChanged`) decodes again only when the panel outgrows the decoded picture or the held one is more than 1.5x what is needed;
  `EffectArtwork` caches every (file, width) pair, and a failed later decode keeps the picture on screen. Contrast over pure white (`WorstCaseContrast(Panel,
  colour, onCard)`): no card Text 10.0:1, Text2 5.6:1, Accent 6.4:1; on a card Text 12.5, Text2 7.0, Text3 4.7, Accent 8.0 (checks: main >= 7, secondary >= 4.5;
  bare Accent is only checked at 4.5 because amber values sit on cards).
  RED (before the implementation, `dotnet test Studio.Tests --filter FullyQualifiedName~EffectArtwork`): 5 failed / 45 passed: `Panel` style missing in the
  contrast theory, `Tiles_and_the_inspector_header...` (InspectorHeader still present), `The_inspector_panel_is_one_picture...` (layer rectangle != panel),
  `With_a_picture_the_knob_cards_are_slightly_translucent...` (alpha 255), `Switching_blocks_swaps...` (that one also held a stale workspace reference, fixed in
  the test: a redraw can replace the workspace). GREEN: same filter 50/50, then with the S5 unit tests (contrast with and without card, shade geometry, decode
  steps, resize/cache, failed decode) 61/61; full `dotnet test Studio.Tests` exit 0, 1236 passed / 0 failed; `dotnet build Studio` exit 0, 0 warnings. Mutation
  check: `InspectorArtwork ??=` (picture not rebuilt per block) fails three of the new UI tests. Screenshots regenerated (`docs/screenshots`, 26 PNGs, only
  `area-editor.png` and `area-editor-compacto.png` changed): COMP's compressor drawing fills the panel from the left under the dark shade, header, both knob
  cards, hint and "EN CADA ESCENA" row stay legible; the tool has no way to select another block. `area-ajustes.png` was written again by the tool (untracked, not
  deletable by the worker). Note for the AGENTS.md owner: `app/AGENTS.md` still says "inspector header" in the effect-artwork paragraph (outside T2's edit surface).
- **L9** (user, 2026-12-31): "como hacemos que las imagenes no se vean cortadas sino que se puedan ver completamente bien"
- **L10** (user, 2026-12-31, screenshot of the legend row): "esto podemos ponerlo como una leyenda dentro del canva para que no quede ocupando espacio horizontal y se ve poco pulido tenerlo alli"
