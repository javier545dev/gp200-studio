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

- **S8** (L11-L12) The inspector tile of S6 is removed ("hoirrible eso"). Instead, the selected block's artwork is the
  inspector BACKGROUND, blurred ("difuminado") and uncropped ("que no se recorte"): the whole device box is shown
  (Uniform/contain of the content box, never cover), scaled large and centred in the empty area of the panel (the knob
  cards and labels stay on top, unchanged and fully readable), with a blur (~16-24 px radius) and low opacity so it
  reads as ambience, not as a picture; no hard edges (soft fade at the image borders). Files whose device is cut at
  the file edge (many PRE images, e.g. COMP) must not show a hard cut: the fade hides it. Fallback: plain panel.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S4 | gentle-ai-worker | implemented, uncommitted (awaiting review) | |
| T2 | S5 | gentle-ai-worker | implemented, uncommitted (awaiting review) | |
| T3 | S6, S7 | gentle-ai-worker | done | 2b31ed5 |
| T4 | S8 | gentle-ai-worker | done | feat(studio) blurred inspector background |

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
- **L11** (T3, 2026-12-31) S6 implemented: the pictures are shown whole in areas of their own. **Background finding** (script in a temp dir, not committed): all 323 shipped
  files are 1148x580 with a TRANSPARENT background (291 RGBA, 32 palette+tRNS, e.g. PRE/COMP, PRE/A-Wah; every corner has alpha 0; the only near-white opaque pixels are
  parts of a few devices, 11 files above 2 %); none is white-background. The device box varies from 20 % to 99.6 % of the width (median 86 %). The upstream PRE pictures are
  themselves cut at the picture's edge (COMP's pedal touches the top, left and bottom edges; the tile shows all of what the file has). New: `ArtworkContent.cs` (content box:
  alpha < 16 ignored; when the outer ring is >= 90 % opaque near-white the file counts as white-background and near-white is ignored too, then it is drawn on a neutral
  `#E4E7EC` rounded tile; an empty/unreadable picture = whole area), `ArtworkImage.cs` (control: `DrawImage(bitmap, contentBox, placement)`, Uniform and centred, so nothing
  is cropped; decodes at the smallest of 192/288/384/576/864/1148 px that keeps the crop sharp for its area and display scale, and again only on a large change),
  `EffectArtwork.ContentOf(path|model)` (decoded at 288 px once, measured, cached by path, cleared with the own folder, `ContentMeasured` counter for tests).
  `ArtworkBackdrop.cs` is now only `AttachThumb`; `ArtworkPanelLayer.cs` is the inspector tile (both keep their S1-S5 file names: files cannot be renamed or deleted by the
  worker; the owner may rename them). Placements: chain card body = grid rows `Auto,*,Auto` (caption+name / picture / ON-OFF), the picture in row 1, bypassed card keeps
  opacity 0.4; inspector = `InspectorArtTile` (`InspectorArt` inside) at the left of the knob cards or the EQ graph, Surface1 + Line, 28 % of the inspector width
  (130-280), max height 0.78 x width and centred, shrinks so the cards keep 116 px each and hides under 110 px, cards opaque again, `InspectorArtShade`/`ArtworkStyle`/shade
  gradients/`WorstCaseContrast` and the S5 full-panel overlay are gone; picker and Efectos rows = a 44 px thumbnail column reserved on every row (names line up), the
  thumbnail lazy as before, no highlight dimming and no lifted source-mark colour (nothing is under the text any more). Contrast tests: removed with the shade (no text sits on
  art anywhere now). RED (tests first): `EffectArtworkLayoutTests` on the old code 3 failed / 1 passed (card area overlapped the name: "image area 105, 87, 90, 126 overlaps the model
  name"; no `InspectorArtTile`; the picker thumbnail was a 286 px backdrop under the name; the passing one is the negative "no picture, no tile"), and `ArtworkContentTests` did
  not compile (`ArtworkContent`, `ArtworkImage`, `ContentOf` missing). GREEN: `dotnet test Studio.Tests --filter Artwork` 76/76, including content box on synthetic pixels
  (transparent margins, off-white margins + white face inside an outline, no margins, white device on transparent, empty/short buffers) and on real Skia PNGs, Uniform placement
  (whole crop inside the area, centred, undistorted), chain card area not overlapping any text, inspector tile present/absent and beside the cards at window widths 760-1440, picker
  thumbnail left of the name. Mutations (fail with the fault, pass without): `Math.Max` (cover) in `Place` fails 5, no content cache fails 1, white margins not ignored fails 3.
  Tests updated: `EffectArtworkTests` (contrast/shade/panel-step tests removed, `TestPng.WriteRgba` added), `EffectArtworkUiTests` (card rows, tile, opaque cards, cards pushed
  right by exactly the tile, `ArtworkImage` decode/resize/failed-decode tests, picker/Efectos thumbnails undimmed).
- **L12** (T3) S7 implemented: the legend row under the canvas is gone (`SignalFlowView` rows `Auto,*`). New `Studio/UI/Flow/FlowLegend.cs`: a 28 px "Leyenda" info button
  (`FlowLegendButton`, `Icons.Info`, tooltip and automation name from `MacText.T("Leyenda")`) in the flow header next to "Ajustar" (chosen over a bottom-left
  overlay because the stage's bottom-left can hold jacks/lane labels; the popover hangs under it, right-aligned) and a `FlowLegendPopup` with the HeaderMenu frame (Surface1, Line2,
  radius 10, `HeaderMenu.Shadow`, 4 px padding) whose rows are a glyph and a text (`FlowLegendText`), not buttons, same glyphs and same `MacText` texts in the same order (the
  dual chain adds its "A B" row); light dismiss, Escape, the button toggles it, the button is a normal focusable button (Tab, Space/Enter). The zoom / invalid-drop message that
  shared that row is now a toast `FlowMessage` over the canvas's bottom-left (`Message` unchanged). The drag-hint shortening at widths <= 1240 went with the row (the popover has
  room). Not done: "expanded the first time then collapsed" (optional in S7; no preference added). RED (`FlowLegendTests` on the old code): 6 failed / 0 passed (3 rows not 2, no
  `FlowLegendButton`, no popup, no toast). GREEN: 6/6 (row gone and canvas reaches the flow's bottom; button inside the flow, named Leyenda, focusable; popover lists the four items in
  order ES and EN and has no buttons; opens/closes with the button and Escape; toast inside the canvas). Updated: `SignalFlowTests` (legend test now reads the popover; toast test
  renamed), `DualChainFlowTests` (lane B and summaries must end above the canvas's bottom, not above the old legend row), `FlowCanvasTests.Dragging_empty_canvas_space_pans_the_view`
  (host 270 px instead of 330: the canvas gained ~30 px, the same overflow needs a shorter host). **Open item**: the English pair `["Leyenda"] = "Legend"` must be added to `CatalogFlow` in `app/Studio/Infrastructure/Text/MacText.Flow.cs`, which is outside T3's edit surface, so the
  worker did not add it; until then `LanguageTests.Every_shown_literal_has_spanish_and_english_text` fails. Final (without it): `dotnet test Studio.Tests` 1289 passed / 1 failed (that test; with the
  line added the suite was 1290/1290, exit 0); `dotnet build Studio` and `tools/Screenshots` 0 warnings / 0 errors. Screenshots regenerated (26 PNGs; changed: `area-editor.png`, `area-editor-compacto.png`, `area-efectos.png`): the editor shows
  whole device pictures in every card between the names and ON/OFF, COMP's picture in a rounded tile beside Sustain/Volume, no legend row (the info button sits after "Ajustar", the
  inspector is ~48 px taller); Efectos rows show a 38x24 thumbnail before each name. `area-ajustes.png` was written again by the tool (untracked, not deletable by the worker).
- **L11** (user, screenshot of the COMP inspector tile): "hoirrible eso"
- **L12** (user, answer to how to show it): "puede estar de fondo difunidado pero que no se recorte"
- **L13** (T4, 2026-12-31) S8 implemented: the inspector tile is gone and the picture is the inspector's blurred background. Removed: `InspectorArtTile`, `WithArtTile`, the
  tile/gap term in `LayoutInspector` (the knob cards share `(width - 2 Pad - gaps - 1) / count` again, middle row added directly as before S6). `Studio/UI/Artwork/ArtworkPanelLayer.cs`
  (same file name, rewritten) is now a `Panel` named `InspectorArtLayer` placed in a grid behind `InspectorBox` (`BuildSceneStrip`, as in S5): it measures to nothing, takes no clicks and
  arranges one stage, `InspectorArtBackground` (a 3x3 grid, 1*/8*/1*, `BlurEffect` radius 20, opacity 0.30, `OpacityMask` = `RadialGradientBrush` opaque in the middle and alpha 0 at the
  edge), whose centre cell holds `InspectorArt` (`ArtworkImage`, content box Uniform). Stage = largest rectangle of the device's aspect that fits the panel (`StageIn`, centred), so the
  device (its inner 80 %) is always whole and inside the panel; the 10 % margin is the room for blur and fade, hiding the cut of files whose device touches the file edge (COMP). The
  image keeps the S6 decode (step for its size and display scale, again only on a large panel change, cached by the service); the layer is rebuilt only when the block or model changes.
  Chain cards, list thumbnails and the knob cards' opaque surface are unchanged. Opacity first 0.26, raised to 0.30 (top of the asked range) after the first screenshot was almost
  invisible. RED (tests first, `dotnet test Studio.Tests --filter FullyQualifiedName~InspectorBackgroundTests` on the S6 code): 7 failed / 3 passed (tile still present, no
  `InspectorArtBackground`, cards pushed by the tile in 3 widths, no swap; the 3 that passed are the negatives: no layer without a picture, opaque cards, small resize decodes nothing).
  GREEN: same filter plus `EffectArtwork`: 64/64 after adding triangulation tests (`StageIn` on wide/tall/empty panels; layer inside 1200x80, 200x600 and 500x250 panels with a 10 % margin;
  mask transparent at the edge and monotonic). Tests removed with the tile: 3 in `EffectArtworkLayoutTests`, 2 in `EffectArtworkUiTests` (replaced by the new class), plus the unused
  `output` parameter of the layout class. Full: `dotnet test Studio.Tests` exit 0, 1297 passed / 0 failed; `dotnet build Studio` and `tools/Screenshots` 0 warnings / 0 errors.
  Screenshots regenerated (26 PNGs; changed: `area-editor.png`, `area-editor-compacto.png`). In `area-editor.png` the COMP inspector shows the knob cards, hint and scene row exactly where
  they were and, behind the cards, a very faint soft lighter glow about the size of the pedal with no visible edge and faint smudges of the pedal's lettering to the right of the cards;
  it reads as ambience but is subtle (COMP is a dark grey device, most of the glow is hidden behind the opaque cards; brighter models should show more; the tool cannot select another
  block). `area-ajustes.png` reappeared (untracked, written again by the tool; not deletable by the worker). Not verified on a real display with the Skia radial-mask + blur combination beyond the offscreen render.
