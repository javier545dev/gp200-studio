# GP-200 Mac editor: design review against artboard 04 (signal flow pro)

Author's review of `app.png` against `ref.png` (both 1480×923 CSS px) and of the app code against
`design/editor-signal-flow/04-signal-flow-pro.html`.

## How to read this

- **Artboard** = the CSS of the artboard (exact values). **App** = what the screenshot shows and what the code says.
  **Change** = what to do.
- Line references: plain `file:NN` were confirmed with `grep -n`; `file:~NN` are approximate (found by reading ranges).
  The code was mapped by a read-only explorer, I did not open every line myself. Where a cause is my inference
  from the screenshot, I say "probable cause".
- Not reviewable: the right half of the app header and the flow header's zoom group are covered by a macOS
  notification in `app.png`. For those I reviewed the code only.
- Text language (ES in the artboard, EN in the app screenshot) is not a difference; ignore it.
- Font: the artboard uses the system font (SF Pro). The glyph shapes in `app.png` look like Inter (Avalonia's
  bundled font), which is also why everything reads heavier. I did not confirm this in code. **MUST check**: the
  app must not call `.WithInterFont()`; set `FontFamily` of the window to the macOS system font
  (`.AppleSystemUIFont`, falling back to `Inter`).

### Tokens (already correct in `UiTheme.cs:11-27`, keep them)

`bg #0A0E13 · s1 #11171F · s2 #161E28 · s3 #1E2834 · line #263140 · line2 #3A4859 · tx #EEF2F7 · tx2 #AAB8C8 ·
tx3 #8797AA · acc #F5B942 · acc-ink #1C1400 · acc-bg rgba(245,185,66,.13) · live #4ADE80 · cable #CDD7E2 ·
danger #FF7B72`.

**MUST (G0)**: `EditorWindow.cs:24-27` keeps a second palette (`BackgroundBrush #10151C`, `PanelBrush #19212C`,
`TextBrush #EAF0F7`, `Muted #91A1B4`). None of these colours exist in the design. Replace every use with
`UiTheme.Bg`, `Surface2`, `Text`, `Text2`.

### Two size sets the app is missing (the artboard is responsive)

The artboard switches to **compact** when the area right of the rail and of the docked library is narrower than
1168 px. `ref.png` is in compact (1480 − 72 − 288 = 1120). The app only has the roomy set.

| Token | Roomy (≥ 1168) | Compact (< 1168) |
|---|---|---|
| main padding (`--pad`: scene bar, inspector) | 16 | 12 |
| flow side padding (`--pad − 4`) | 12 | 8 |
| side panel width | 392 | **336** |
| tile gap | 10 | 8 |
| jack width | 40 | 32 |
| serial tile name font | 15 / 18 line | 13 / 18 line (12 if window height ≤ 820) |
| tile side padding | 8 | 6 |
| summary under tiles font | 10.5 | 10 |
| table font / cell padding | 12 / 0 4 | 11.5 / 0 2 |
| table header chip min-width / padding | 30 / 0 5 | 26 / 0 3 |
| side panel body side padding | 10 | 8 |

**MUST (G1)**: add a `compact` flag computed on every size change (`MainArea.Bounds.Width < 1168`) and apply the
table above. Without it the 392 px side panel squeezes the inspector at the default window size.

---

## 1. Rail

Artboard: `.rail` 72 px wide, `s1`, right border 1 px `line`, column, `padding: 6px 0`, `gap: 2px`. Everything is
stacked from the top; nothing is docked at the bottom.

| # | | Artboard | App | Change |
|---|---|---|---|---|
| R1 MUST | Icons | Vector, 20×20, `fill none`, stroke `currentColor` 1.6, round caps and joins, viewBox 24 | Unicode text glyphs at FontSize 16 (`EditorWindow.cs:267`): ◎ ∿ ▥ ◉ ⚗ ⊙ ◍ ⇪ ▣ ⚙. They render about 10 px and with a different shape each | Replace the TextBlock with a `Viewbox` 20×20 holding a `Path` (`Stroke` = button foreground, `StrokeThickness=1.6`, `StrokeLineCap=Round`, `StrokeJoin=Round`, `Fill=null`) on a 24×24 canvas. Path data in section 12 |
| R2 MUST | Selected item | No background. Text and icon `tx`. A bar at the very left edge of the rail: 3 px wide, from 8 px below the button top to 8 px above its bottom, radius `0 3 3 0`, `acc` | Rounded `Surface3` box 64×52 with a 3 px accent left border, inset 4 px from the rail edge (`EditorWindow.cs:271-273`) | Button `Background=Transparent`, `BorderThickness=0`, `CornerRadius=0`. Add a `Border` child: `Width=3`, `HorizontalAlignment=Left`, `Margin=0,8,0,8`, `CornerRadius=0,3,3,0`, `Background=Accent`, visible only when selected |
| R3 MUST | Button box | Full rail width (72), no fixed height: `padding 7px 2px`, icon 20, `gap 3`, label. Result 50.5 px tall | Width 64, Height 52, radius 6, centred | `HorizontalAlignment=Stretch` (72 wide), `Height=50`, `Padding=2,7`, content `StackPanel Spacing=3`, both children `HorizontalAlignment=Center` |
| R4 MUST | Label | 10 px, weight 600, `tx2` (`tx` when selected or hover) | 10 px, normal weight (`EditorWindow.cs:268`) | `FontWeight=SemiBold` |
| R5 MUST | Separators | `hr`: 36 px wide, 1 px `line`, centred, `margin 4px auto`. One after Editor, one after FX Lab, one after Batería | None | Add `Border Width=36 Height=1 Background=Line Margin=0,4 HorizontalAlignment=Center` at those three places |
| R6 MUST | Order and docking | Editor · — · NAM, IR, SnapTone, FX Lab · — · Footswitch, Batería · — · Ajustes, Perfil. All from the top | Profile and Settings are docked at the bottom (grid rows `*,Auto`, `EditorWindow.cs:260-262`) and in the opposite order; a "Firmware" entry not in the artboard sits after Drums | One top-aligned `StackPanel Spacing=2`. Order: Editor, hr, NAM, IR, SnapTone, FX Lab, hr, Footswitch, Batería, hr, Ajustes, Perfil, Firmware. Firmware is a real feature, keep it as the last entry of the last group (icon in section 12) |
| R7 MUST | Top padding | 6 px | 10 px (`Margin 0,10,0,10`, `EditorWindow.cs:260-262`) | `Margin=0,6` |
| R8 NICE | Hover | Text and icon go to `tx`, no background | Not verified | Foreground `Text` on pointer over, no background |

## 2. Header

Artboard: `.top` 56 px, `s1`, bottom border 1 px `line`, row with `gap 10`, right padding 16.

| # | | Artboard | App | Change |
|---|---|---|---|---|
| H1 NICE | Brand block | 72 px wide block with right border 1 px `line`: "GP-200" 12 px/800 `tx` over "EDITOR" 10 px/800 `tx2`, letter-spacing .8, centred | Replaced by the traffic lights (80 px column, `EditorWindow.cs:185`) | Accepted: the traffic lights take the brand's place. Make that column 72 px wide (`TrafficLightsWidth 80 → 72`, `UiTheme.cs:32`) and give it a right border 1 px `Line`, so the rail's edge continues to the top as in the artboard |
| H2 MUST | Presets toggle | `.btn.libtog`: height 30, `padding 0 10px 0 8px`, `margin-left 6`, radius 8, icon 16×16 + `gap 6` + label 12.5/600. Shown state: `s3` background, border `tx2`, text `tx`, left pane of the icon filled. Hidden state: `s2`, border `line2`, text `tx2`, pane empty | Sizes match (`EditorWindow.cs:~376-385`). The icon is hand-built from Borders, 15×13 (`:~320`) | Draw the icon as vector at 16×16, stroke 1.5 (data in section 12). Check both states use the colours on the left |
| H3 NICE | Slot chip | `padding 4px 8px`, radius 6, `s3`, border `line2`, 12/700 `tx2`, tabular figures | Matches | Add `FontFeatures="tnum"` if missing |
| H4 MUST | Title | 19 px, line-height 22, weight 700, letter-spacing .1 | 18 px (`EditorWindow.cs:~405`) | `FontSize=19`, `LetterSpacing=0.1` |
| H5 NICE | Subtitle | 11.5, `tx2` | Matches | none |
| H6 NICE | Chips (saved, connection) | height 24, `padding 0 9`, radius 12, border 1 `line`, dot 7×7 `tx3`, `gap 6`, 11.5 `tx2`. Unsaved: text/border `acc`, background `acc-bg`. Live: text `live`, border rgba(74,222,128,.5), dot `live` with 8 px glow | Sizes match (`:~322-324`) | Check the three states use those colours |
| H7 MUST | Buttons Connect / AI / Save | `.btn`: height 30, `padding 0 12`, radius 8, border 1 `line2`, `s2`, 12.5/600 `tx`; hover `s3`. Primary: `acc` background and border, `acc-ink` text | `HeaderButton` matches (`EditorWindow.cs:304-317`) but sets no `HorizontalContentAlignment` and no `MinHeight` | Apply the global button rule (section 10) |
| H8 MUST | Separator | 1×22 `line` between Connect and "Preset con IA" | Present (`:389`) | none |
| H9 MUST | Language switch | `.seg`: container border 1 px `line2`, radius 7, clipped. Buttons: no border, transparent, `tx2`, `padding 3px 9px`, 11.5, line-height 16 (total height 24). Pressed: `s3`, `tx`, 700 | Buttons match, no container border reported (`:~340-370`) | Wrap both in a `Border BorderThickness=1 BorderBrush=Line2 CornerRadius=7 ClipToBounds=True`, each button `Height=22` |
| H10 MUST | "⋯" More button | Does not exist in the artboard | Extra button after the language switch, text glyph at FontSize 15 (`EditorWindow.cs:398-414`) | Keep the menu (Import, Save as, Export, Undo, Redo have no other home) but as an icon button: 30×30, `Padding=0`, radius 8, border `Line2`, `Surface2`, with a 16×16 vector of three dots (section 12). Place it **before** the language switch so the language switch stays last, as in the artboard |
| H11 MUST | Order and gaps | brand · toggle · slot chip · title block · saved chip · flexible space · connection chip · Connect · separator · AI · Save · language. `gap 10` everywhere, right padding 16 | Same order plus More | Keep `Spacing=10`, `Margin=0,0,16,0` |

## 3. Scene bar

Artboard: `.scenes` 46 px, bottom border 1 px `line`, row, `gap 10`, `padding 0 var(--pad)`.

The bar itself is close to the artboard. The "scene menu and its selector are misplaced" complaint is mostly item
I9 (the per-scene strip at the bottom of the inspector is cut by the status bar) and S5 (side panel width).

| # | | Artboard | App | Change |
|---|---|---|---|---|
| S1 NICE | Side padding | 16 roomy, 12 compact | 16 always (`EditorWindow.cs:538`) | Use `--pad` from G1 |
| S2 MUST | Bottom border | 1 px `line` under the whole bar | Not confirmed in code; in the screenshot a line exists | Confirm it is a `Border BorderThickness=0,0,0,1 BorderBrush=Line` on the bar, 46 px including the border |
| S3 MUST | Scene button with a stored scene | height 28, `padding 0 10`, radius 7, border 1 `line2`, `s2`, letter 12/800 `tx`. `gap 4` between buttons | Matches (`SceneToolbar.cs:79-83`) | Apply global button rule (MinHeight, see section 10) |
| S4 MUST | Empty scene (E–H) | transparent, border `line`, text `tx3`, `padding 0 9` | Matches | none |
| S5 MUST | Selected scene | `acc` background and border, `acc-ink` text. While editing a scene (unsaved scene change): `acc-bg` background, `acc` text, border **dashed** `acc` | Solid state matches. No dashed "editing" state (`SceneToolbar.cs` Paint) | Add the editing state: background `AccentBg`, foreground `Accent`, dashed 1 px `Accent` border (draw with a `Rectangle StrokeDashArray="3,2" RadiusX=7`) |
| S6 NICE | Scene name beside the letter | `<b>A</b> <span>name</span>`: name 11.5 `tx2`, `gap 6`; hidden in compact for non-selected scenes | Letters only | Add when scenes get names |
| S7 MUST | Summary | flex 1, 12 px `tx2`, bold part `tx`, single line with ellipsis, `gap 6`. Change chips (`.dchip`): `padding 2px 7px`, radius 5, `acc-bg`, border rgba(245,185,66,.45), 11.5/600 `acc`; old value struck through in `tx2`/500 | Text matches (`EditorWindow.cs:545-547`). Chips not found | Add the change chips when a scene other than BASE is selected |
| S8 MUST | "ESCENAS" caption | 10.5/700, letter-spacing .9, uppercase, `tx2` | Matches (`EditorWindow.cs:539`) | none |

## 4. Library column

Artboard: `.lib` 288 px, `s1`, right border 1 px `line`, column, `gap 6`, `padding-top 10`. The top (header, source
switch, search) already matches to the pixel. The differences are below.

| # | | Artboard | App | Change |
|---|---|---|---|---|
| L1 MUST | Hide button (`«`) | 24×24, border 1 px `line2`, `s2` background, radius 6, icon 14×14 `tx2`; hover `s3`, `tx` | No border, transparent (`lib-ib`, `LibraryLook.cs:~112-115`); the chevrons look larger than 14 | `BorderThickness=1 BorderBrush=Line2 Background=Surface2`, icon in a 14×14 `Viewbox` |
| L2 MUST | Backup button | `.btn.sm.ico`: height 24, `padding 0 9`, radius 6, 11.5/600, icon 14×14 + `gap 5` | Matches (`LibraryPanel.cs:~106-108`) | none |
| L3 MUST | Source when no pedal is connected | "En la GP-200" stays selectable and selected. Under it a note box, then the bank list read last time, greyed actions | The app shows "On this Mac" selected and one row (`LibraryPanel.cs:202-216`) | Do not switch source automatically. With no pedal, "On the GP-200" shows the note (L4) and the last read list (cache); if there has never been a read, the list is empty and the note says "never" |
| L4 MUST | Note box | `margin 0 12`, `padding 5px 8px 6px`, radius 7, border 1 px `line` (**dashed** offline), background `bg`, 11/14 `tx2`. First line: dot 7×7 (border 1.5 `tx3`, filled `live` online) + "Última lectura: **hoy 15:42** · **sin conexión**" (bold parts `tx`/600). Second line 10.5/13 `tx2` | Implemented (`LibraryPanel.cs:251-285`) but hidden on "On this Mac" | Second line must be 10.5/13. Otherwise fine |
| L5 MUST | Row | height 26, left border 3 px transparent, right padding 6. Inside: slot 11 px `tx3` tabular, width 30, left padding 9; `gap 8`; name 12.5 `tx2` with ellipsis; kebab at the right. Hover: `s2`, name `tx` | Pedal rows follow this (`LibraryPanel.cs:424-432`). The "On this Mac" row in the screenshot is 35 px tall, text about 14 px, slot in `tx`, with side margins of about 4 px and an amber-brown fill | Make the local list use the same row template: `Height=26`, no outer margin, slot `FontSize=11 Foreground=Text3 Width=30`, name `FontSize=12.5` |
| L6 MUST | Current preset row | background `s3`, left border 3 px `acc`, name `tx`/700. Amber dot 7×7 before the kebab when unsaved | Amber-tinted fill, no visible 3 px bar | `Background=Surface3`, `BorderThickness=3,0,0,0 BorderBrush=Accent`, name `Bold` |
| L7 MUST | Empty slot row | name "vacío" italic `tx3` | Not visible in the screenshot | Confirm |
| L8 MUST | Bank header | row height 24, `margin-top 3`, `padding 0 6px 0 5px`. Button: height 22, `padding 0 5`, radius 5, chevron 10×10 (rotated 90° when open) + `gap 5` + "BANCO 01" 10.5/700 letter-spacing .9 `tx2` + " · 4 de 4" 10.5/500 letter-spacing .2. Kebab at the right | Implemented (`LibraryPanel.cs:381-406`) | none |
| L9 NICE | Kebab | 26×22, radius 5, transparent, `tx2`, text "···" 15/800, letter-spacing .5, `padding-bottom 5`; hover `s3` | Text glyph "⋯" (`LibraryLook.cs:118`) | Draw three 3 px dots, 3 px apart, as vector, centred. A text glyph sits low or high depending on the font |
| L10 MUST | Search + Select | input: height 26, `padding 0 9`, radius 7, border `line2`, `bg`, 12 px, placeholder `tx3`. Button: `.btn.sm` at height 26. `gap 6`, `margin 0 12`. Disabled button: `tx3`, transparent, border `line` | Matches | none |

## 5. Signal flow

This is the region that differs most. Root cause: the app lays the chain out at fixed sizes and then shrinks the
whole stage with a `ScaleTransform` (80 % in the screenshot), so tiles, text, icons, jacks and meters are all 20 %
smaller than designed and the chain does not use the width.

### 5.1 Container and header row

| # | | Artboard | App | Change |
|---|---|---|---|---|
| F1 MUST | Flow padding | `padding: 6px (pad−4) 6px` → 12 px sides roomy, 8 compact. No bottom margin | Caption starts 20 px from the main edge (artboard: 12 compact / 16 roomy, including the header row's own 4 px margin); `flowHost` has `Margin 0,0,0,10` (`EditorWorkspace.cs:~38-40`) | Flow `Padding = pad−4, 6, pad−4, 6`; remove the bottom margin of 10 |
| F2 NICE | Background | `radial-gradient(120% 140% at 50% 0%, #131B25 0%, #0A0E13 70%)` | Flat | `RadialGradientBrush Center=50%,0% GradientOrigin=50%,0% RadiusX=120% RadiusY=140%`, stops `#131B25` at 0 and `#0A0E13` at 0.7 |
| F3 MUST | Header row | height 32, `margin 0 4`, `gap 10`. Order: caption · mode text 11.5 `tx2` · note · space · USB chip · separator · zoom group · separator · "Cadena doble" 12/600 + switch | Present (`SignalFlowView.cs:182-186`, `~400-470`) | Separators: `1×22` (the app uses 1×18 with margin 10,0) |
| F4 MUST | Zoom buttons | 28×28, `padding 0`, radius 7, border `line2`, `s2`, `tx`; hover `s3`. Disabled (at 60 or 150): `tx3`, transparent, border `line`. `gap 4` inside the group. Value: 11.5/700 tabular, min-width 42, centred | Size matches (`SignalFlowView.cs:708-716`). "−" and "+" are text glyphs at FontSize 16, which do not sit on the centre | Draw them as vector: minus = line 10 px long, plus = two 10 px lines, stroke 1.8, round caps, `tx`, centred in the 28×28 box |
| F5 MUST | Fit button | height 28, `padding 0 9`, 11.5/600. **Pressed while zoom = 100**: `s3`, border `tx2` | No pressed state found | Add the pressed look when zoom is 100 |
| F6 MUST | USB chip | dot 8×8, border 1.5 `tx3` (filled `live` when live), `gap 6`, text 11.5 `tx2` | Matches | none |
| F7 MUST | Dual switch | 34×20, radius 10, border `line2`, `s3`; thumb 14×14 `tx2` at 2,2. On: `acc` fill/border, thumb `acc-ink` moved 14 px | Matches (`SignalFlowView.cs:~480-505`) | none |

### 5.2 Layout and zoom (MUST, F8)

Artboard, serial chain, zoom 100 % = "the chain fits the width":

```
W        = stage inner width = flow width − 2·(pad−4) − 2·4
tw100    = min(112, (W − 2·jackW − (n+1)·gap) / n)      n = number of blocks (11)
row      = jack(in) · gap · tile₁ · gap · … · tileₙ · gap · jack(out), centred in the stage
tile     = tw100 wide × 128 tall, through-line at y = 87, summary block of 48 px under each tile
canvas   = padding-top 24, padding-bottom 10
```

At 1480 px with the library docked (compact): W = 1096, tw100 = (1096 − 64 − 96) / 11 = **85 px**. With the library
hidden the tiles reach the 112 px cap and the chain is centred.

Zoom z (60 %–150 %, step 10, ⌘+ ⌘− ⌘0, wheel/pinch):

```
tile width  = max(z<1 ? 60 : 0, z · tw100)        gap = max(6, gap·z)      jack width = max(jackW, jackW·z)
zh = z<1 ? 1 − (1−z)·0.8 : 1 + (z−1)·0.5          tile height = max(70, round(128·zh))
zf = z<1 ? max(0.8, z)   : 1 + (z−1)·0.4          through-y   = round(tileH · 87/128)
summary height = z<0.8 ? 0 : max(round(5 + 26·max(1,zf)), round(48 · (z>1 ? 1+(z−1)·1.2 : zh)))
fonts: slot 9.5·max(1,zf) · name clamp(10.5, nameSize·zf, 19) · ON/OFF 10·max(1,zf) · summary 10.5·max(1,zf)
```

Text never gets smaller than its 100 % size, except the block name (down to 10.5). Above 100 % the stage scrolls
sideways. Under 100 %: tile side padding 3. Under 80 %: no summary, no position number, tile top padding 4, name
10.5/12, status row 3 px from the bottom.

App: `TileWidth = 92` fixed (`WorkspaceControls.cs:19`), `Gap 10`, `JackWidth 40`; `SetZoom` applies
`LayoutTransform = ScaleTransform(z/100)` (`SignalFlowView.cs:694-700`); `ZoomToFit` sets
`floor(viewport/stage·100)` (`:687-692`); the first size change auto-fits (`:137-141`), which is why the label reads
80 %; the chain is left-aligned in the ScrollViewer.

Change:
1. Delete the `LayoutTransform` scaling. `SetZoom(z)` recomputes the metrics above and re-lays out the canvas.
2. Make `TileWidth` a computed value (`tw100·z` with the floor), recomputed on every `viewport.SizeChanged`.
3. Default and "Fit" = 100. Remove the auto-fit at `:137-141` (100 % already fits by definition).
4. Centre the chain horizontally when it is narrower than the viewport.
5. `ScrollViewer`: horizontal `Auto`, vertical `Auto` (vertical only appears when the splitter makes the flow
   shorter than its content).

### 5.3 Tiles

| # | | Artboard | App | Change |
|---|---|---|---|---|
| T1 MUST | Box | height 128, radius 9, border 1 `line2`, background vertical gradient `#212C3A → #18212C`, shadow `inset 0 1px 0 rgba(255,255,255,.06)` + `0 6px 14px rgba(0,0,0,.4)`, content clipped. Padding `13px 8px 0` (6 px sides compact) | Colours match (`WorkspaceControls.cs:~62-168`); drawn at 80 % | After F8 the sizes come back. Add the outer shadow `0 6 14 0 #66000000` if missing |
| T2 MUST | Colour strip | 3 px at the top, full width, category colour | Matches | none |
| T3 MUST | Slot line | 9.5/12, letter-spacing .6, `tx2`; number weight 500, category 700; one line | Matches | none |
| T4 MUST | Name | 15/18 roomy, 13/18 compact; 700; letter-spacing −.1; max 2 lines, balanced, break anywhere; `margin-top 2` | 15/18 with a 92 px tile, so "Guitar EQ 1" wraps (`WorkspaceControls.cs:~62-168`) | Size from G1. With the computed width and 13 px it fits on one line at 85 px |
| T5 MUST | Status row | absolute, 8 px from left/right (6 compact), **11 px from the bottom**; LED 7×7 + `gap 5` + "ON"/"OFF" 10/12, 700, letter-spacing .5, `tx2` | Margin `8,0,8,11` plus an inner padding `0,3,6,0` (`WorkspaceControls.cs:~62-168`) | Remove the inner padding so the text block's bottom is exactly 11 px above the tile bottom |
| T6 MUST | LED | on: category colour with glow `0 0 7px` of the same colour. Off: transparent, border 1.5 `tx3` | Flat dot | Add `BoxShadow="0 0 7 0 <category colour>"` when on |
| T7 MUST | Off tile | background rgba(22,30,40,.55), border **1 px dashed `line2`**, no shadow, strip at 45 % opacity, name `tx2`/600 | Dashed border in `Text3` with dash 3,2 (`WorkspaceControls.cs:~62-168`) | Border colour `Line2`, dash 3,2 |
| T8 MUST | Selected tile | ring: 2 px solid `tx` outside the 1 px border, plus shadow `0 8px 18px rgba(0,0,0,.5)`. On tiles also change the gradient to `#2A384A → #1F2A38` | In the screenshot the ring only shows at the corners of tile 01 (probable cause: the spread shadow is clipped by the tile's parent or covered by the neighbours' hit areas) | Draw the ring as a real `Border` 2 px `Text`, radius 11, placed 2 px outside the tile, and make sure the tile's parent does not clip (`ClipToBounds=False`) |
| T9 MUST | Changed by the scene | border `acc` (dashed if pending). Badge top-right at 7,6: min-width 15, height 15, radius 8, `acc`, 9.5/800 `acc-ink`, with the number of changes | Border implemented; badge not found | Add the badge |
| T10 MUST | Summary under the tile | height 48, `padding-top 5`, 10.5/13 (10 compact), names `tx3`, values `tx2`/600, `gap 5`, tabular, one parameter per line, clipped | Values look near white and bold (`WorkspaceControls.cs` SummaryBlock) | Values `Foreground=Text2 FontWeight=SemiBold`; order of the parameters must be the pedal's order (the app shows "Pre Delay, Decay", the artboard "Decay, Pre Delay") |
| T11 MUST | Changed line in the summary | `acc`/700, 10 px, letter-spacing −.3, "name ~~old~~→new" with the old value struck, `tx2`/500, 9 px | Not found | Add |

### 5.4 Cables and ports

Artboard: one SVG layer under the tiles. Every segment is drawn twice: shadow `#05080B`, 6 px, round caps, opacity
.7; then the cable `#CDD7E2`, 2 px, round caps. Through a block that is off the line is dashed: `tx3`, 1.5 px, dash
2 on / 4 off across the gaps, and inside the off tile a 2 px dashed `tx3` line at the through-line. All at
y = tile top + 87.

- Segment 1: from the right edge of the input plug to the left edge of tile 1.
- Segment i: from the right edge of tile i to the left edge of tile i+1 (across the gap). Solid if both are on;
  dashed from the last on block, through the off tiles and their gaps, to the next on block.
- Last: from the right edge of the last tile to the left edge of the output plug.
- Port stubs on tiles that are on: 5×8 px, `cable`, at the left and right inner edges, vertically centred on the
  through-line (top = 87 − 4 − 1), inner corners radius 2.
- Live: a second dashed layer in `live` (2 px, dash 1/17) that runs along the cables.

| # | | App | Change |
|---|---|---|---|
| C1 MUST | Cables | **No cable is visible in the screenshot**: nothing between the input jack and tile 1, nothing across the gaps, nothing to the output. `CableLayer` exists (`SignalFlowView.cs:~660-690`) with the right colours | Find why it does not paint (probable causes: the layer has zero size, sits under an opaque element, or its coordinates are not in the scaled space). After F8, compute its points from the same metrics as the tiles |
| C2 MUST | Off tiles | The dashed line stops at the tile edges and shows a small solid mark in the middle of tiles 03 and 07 | Dashed line continues across the gaps (dash 2/4, 1.5 px, `Text3`); remove the stray mark |
| C3 MUST | Stubs | Present, scaled to 80 % | Correct after F8; top = through-y − 5, height 8, width 5 |

### 5.5 Jacks and meters

Artboard: each jack is a column `jackW` wide (40, 32 compact) and 128 tall.

- Plug: 20×20 circle centred on the through-line, border 2 px `cable`, fill radial `#05080B` up to 4 px, `#5B6878`
  from 5 px.
- Label ("Entrada" / "Salida"): 14 px under the plug centre, 10/13, 600, `tx2`. Input label left-aligned to the
  jack, output label right-aligned.
- Meter above **both** jacks, centred on the plug: from the top of the jack to 15 px above the through-line
  (72 px tall in serial). Column with `gap 2`: reading 9.5/11, 700, `tx2` ("—" without USB audio) · two bars 5 px
  wide, `gap 2`, radius 2, `line2` track and `live` fill from the bottom · "L R" 8.5/9, 700, letter-spacing 2.5.
  Without USB audio the bars are empty with a 1 px dashed `tx3` outline.

| # | | App | Change |
|---|---|---|---|
| J1 MUST | Input meter | Only the output jack has a meter (`SignalFlowView.cs:564`). The input shows a lone "—" to the left of the plug | Create the same meter for the input jack and place it above the plug |
| J2 MUST | Meter position and size | Output meter is at left 0 / top 0 of the jack canvas with bar height 48 (`SignalFlowView.cs:568-575`) | Centre it horizontally on the plug; total height = through-y − 15 (72); bars take what is left after the reading (11) and "L R" (9) and two gaps: 48 |
| J3 MUST | Labels | Centred under the plug | Input: left edge of the jack column. Output: right edge |
| J4 NICE | Meter colours | Good `live`, hot `acc`, clipping `danger` (`UsbAudioMeter.cs:~142-149`) | The artboard only defines `live`. Keep the app's three levels |

### 5.6 Legend

Artboard: `.flow-f` `margin 4px 4px 0`, `padding-top 5`, top border 1 px `line`, min-height 22. Items 11.5/16
`tx2`, `gap 3px 14px`, icon + `gap 6`. Icons: arrow (line 18×2 `cable` with a 6 px head) · dashed box 16×11,
radius 3, 1 px dashed `tx3` · amber dot 13×13 · grip 8×12 (2×3 dots, 2.2 px, `tx2`). The keyboard hint
(" · con teclado, ⌥ y flechas") is hidden when the window is 1240 px or narrower and in dual chain.

App: matches (`SignalFlowView.cs:~490-535`). **NICE (LG1)**: hide the keyboard hint at window width ≤ 1240.
**MUST (LG2)**: the legend row is replaced for a few seconds by the result of the last move/zoom/invalid drop
(11.5/16 `tx`, `danger` when invalid, one line with ellipsis); not found in the app.

### 5.7 Dual chain lanes

Not in the screenshots; review of the code constants only.

| # | | Artboard | App | Change |
|---|---|---|---|---|
| D1 MUST | Tile metrics in dual | tile 104 tall, through-line 72, summary 44, name 13/16 (11 compact), top padding 10, status 7 px from the bottom; canvas padding 6 top / 2 bottom; tile width cap 100 | Uses the serial metrics (128/87/48, `SignalFlowView.cs:~42-48`) | Add the dual set |
| D2 MUST | Lane | height = 18 (label) + 104 + 44 + 4; `padding 0 8` (4 compact); radius 10; fill rgba(255,255,255,.03); 1 px dashed `line2`; `gap 12` between lanes. Label 9.5/700, letter-spacing .7, uppercase, `tx2`, 18 px tall | Label 10.5, letter-spacing .6, lane label height 20 (`SignalFlowView.cs` PlaceLaneBox) | `FontSize=9.5 LetterSpacing=0.7`, label height 18 |
| D3 MUST | Space around the lanes | 36 px before (split), 30 px after (merge); 24/18 compact | `ForkSpace 36` both sides | Merge side 30 |
| D4 MUST | Mix box | 122 wide (96 compact) × 124 tall, centred on the middle between the lanes; `padding 8px 8px 0 22px`; radius 10; border `line2`; `s2`; shadow `0 6px 14px rgba(0,0,0,.4)`; text 10.5/13 `tx2`. "A"/"B" port labels at 28 % and 72 % of the height, 7 px from the left, 10/800 `tx`. Big value 16/800 | 122×128, padding 10,8 (`SignalFlowView.cs:~610-625`) | Height 124, padding `22,8,8,0`, add the A/B port labels |
| D5 MUST | Empty lane | placeholder as wide as a tile and 104 tall, 1 px dashed `line2`, radius 9, dashed through-line, text 10/13 `tx2` centred 22 px above the line | 92×128, text 11 `Text3` | Use the tile metrics, text 10 `Text2` |
| D6 MUST | Meters in dual | they rise 40 px above the jack (`--mtr-up`) | not found | Add |
| D7 MUST | SEND / RETURN | pills in the row: 40 (SEND) and 54 (RETURN) wide, 20 tall, radius 10, border 1.5 `cable`, `s2`, 9/800 `tx`, letter-spacing .4, centred on the through-line | Amber badges offset ±13 px (`PlaceBadge`) | Pills as on the left: `Cable` border, `Text` foreground. Amber is reserved for "differs from saved" |

## 6. Splitter between flow and inspector (MUST)

Artboard (`.main` rows: `46px · flow · 9px · minmax(176px, 1fr)`):

- **Bar**: 9 px tall, full width of the main area, background `s1`, top and bottom border 1 px `line`.
- **Grip**: 40×3 px, radius 2, centred horizontally, 2 px below the bar's top edge. Colour `line2`; `tx` on hover,
  while dragging and with keyboard focus.
- **Cursor**: row-resize. **Hit area**: 32 px tall (15 px above the bar, 8 px below).
- **Behaviour**: dragging sets the height of the flow. Minimum flow height **132 px**. Maximum = main height −
  46 (scene bar) − 9 (splitter) − **176** (the inspector never gets smaller than 176). Until the user drags, the
  flow is as tall as its content (auto). **Double-click** (or Enter with focus) goes back to auto.
- **Keyboard**: focusable. ↑/↓ move 16 px (48 with Shift), Home = minimum, End = maximum.
- The height is remembered per routing (serial and dual separately) for the session.
- When the flow is shorter than its content, only the stage scrolls vertically; the header row and the legend stay.
- The inspector reacts to its height (section 7, I5).

App: no splitter. `EditorWorkspace.cs:45` has `RowDefinitions "Auto,*"`; `grep GridSplitter` finds nothing in
`Mac/`. The inspector's top rule is a 1 px border (`EditorWorkspace.cs:53`).

Change:
1. `EditorWorkspace` root grid: `RowDefinitions="Auto,9,*"`; row 2 `MinHeight=176`. Flow in row 0, splitter in
   row 1, bottom in row 2. Remove the top border at `:53` (the splitter draws both lines).
2. Splitter = a custom `Border` (name `FlowSplitter`), not a stock `GridSplitter` (the stock one cannot return to
   `Auto` nor clamp to 132): `Height=9 Background=Surface1 BorderBrush=Line BorderThickness=0,1
   Cursor=SizeNorthSouth Focusable=True`, child `Border Width=40 Height=3 CornerRadius=2 Background=Line2
   HorizontalAlignment=Center VerticalAlignment=Top Margin=0,1,0,0`.
3. Larger hit area: a transparent `Border` in the same grid with `Grid.RowSpan=3 Height=32
   VerticalAlignment=Top`, `Margin=0,(flow height − 15),0,0`, `ZIndex` above flow and inspector, which forwards
   the pointer events.
4. `PointerPressed` (left button): capture, store `startY` and the flow's `Bounds.Height`, grip `Text`.
   `PointerMoved`: `h = clamp(start + Δy, 132, root.Bounds.Height − 9 − 176)`;
   `RowDefinitions[0].Height = new GridLength(h, GridUnitType.Pixel)`. `PointerReleased`: release, grip `Line2`.
   `DoubleTapped` / Enter: `RowDefinitions[0].Height = GridLength.Auto`.
5. `KeyDown`: Up/Down ±16 (±48 with Shift), Home 132, End max.
6. Keep `Dictionary<bool dual, double?>` for the session and apply it when the routing changes; re-clamp on window
   resize.

## 7. Inspector

Artboard: `.insp` column, `justify-content: space-between`, `gap 8`, `padding 10px var(--pad)`. Three parts: header
(top), parameters (middle), scene strip (bottom).

| # | | Artboard | App | Change |
|---|---|---|---|---|
| I1 MUST | Side padding | 16 roomy / 12 compact from the main edge | The category bar starts 32 px from the main edge (the code says `Margin 16,10`, `EditorWorkspace.cs:123`; there is another 16 px from a parent I did not find) | Total inset must be `--pad`. Remove the extra 16 |
| I2 MUST | Overflow | Content fits exactly; no scrollbar | A scrollbar thumb as tall as the panel shows between the inspector and the side panel, and the scene strip sits 2 px above the status bar instead of 10, with its lower edge cut. Probable cause: `content.MinHeight = viewport height` (`EditorWorkspace.cs:306-307`) plus the 10 px top and bottom margin makes the content 20 px taller than the viewport | Put the 10 px in the ScrollViewer's `Padding`, or set `MinHeight = viewport.Height − 20`. The scrollbar must only appear when the content really does not fit, and must be the thin style (6 px, `Line2` thumb, transparent track) |
| I3 MUST | Block header | row, `gap 10`, min-height 36. Bar 4 px wide, full row height, radius 2, category colour. Two lines 11/15: "Bloque 09 · DLY" `tx`/700, "Delay · 22 modelos" `tx2`. Then the model select, then the routing tag, flexible space, "Encendido" 12/600 + switch 34×20 with `gap 8` | Matches (`EditorWorkspace.cs:~250-279`) | none |
| I4 MUST | Model select | height 32, min-width 96, max-width 230, `padding 0 28px 0 10px`, radius 8, border `line2`, `s2` (hover `s3`), 16/700, ellipsis. Chevron: 10×6, stroke 1.6 `tx2`, 10 px from the right edge, vertically centred | `Padding 10,0,4,0`; the stock ComboBox chevron is about 14 px wide and brighter | Restyle the drop-down glyph: `Path Data="M1 1l4 4 4-4" Width=10 Height=6 Stroke=Text2 StrokeThickness=1.6` round caps, `Margin=0,0,10,0`; content `Padding=10,0,8,0` |
| I5 MUST | Parameter cells: three layouts by inspector height | **< 208 px**: one row, cells 62 px tall, `padding 0 9px 0 5px`, `gap 6`, knob 52 at the left, text at the right (name 11/13, value 15/18, range 10/12), cell max-width 196, horizontal scroll if needed. **208–329 px**: column cards, knob = `clamp(52, height − 156, 88)`, `gap 8`, card width 104 (min 76), `padding 8px 6px 7px`, name 11.5/14, value 16/19, range 10/12, centred. **≥ 330 px**: same with knob **96** and card width **116**, plus the hint line; when the library is hidden (wide) the knob is 104 and cards grow up to 200 | One layout: card 116, knob 84 (`EditorWorkspace.cs:176`), in a `WrapPanel` (`:173`) | Knob 96 in the tall layout (the screenshot case). Add the other two layouts; they are required once the splitter can shrink the inspector to 176 px. Use a single row with horizontal scroll, never wrap |
| I6 MUST | Card | radius 10, border 1 `line`, `s1`. Changed by the scene: border `acc`, background gradient rgba(245,185,66,.1) → `s1`, value `acc`, range `tx2`; pending: dashed border. Inside, top to bottom with `gap 4`: knob, name `tx2`, value 700 tabular, range `tx3` | Matches except the knob size; height is 156 instead of 162 | Follows from I5 |
| I7 MUST | Knob | viewBox 60: track arc radius 23 from 135° to 405°, stroke 5, round, `line2`; value arc same radius, category colour (`acc` if changed); cap circle r 15 `s3` with 1 px `line2`; pointer from r 6 to r 13, 2.5, `tx`, round. Base-value tick when the scene changed it: line from r 26.5 to r 30 at the saved value's angle, 2 px `tx` | Matches (`RotaryKnob.cs:142-146`), no tick | Add the tick |
| I8 MUST | Switch parameter | card with the 34×20 switch centred where the knob would be (vertical margin = (knob − 20)/2), name, "ON"/"OFF" as value, "interruptor" as range | Not visible in the screenshot | Confirm the switch box has the knob's height so the text lines up across cards |
| I9 MUST | Vertical placement | header at the top, scene strip at the bottom with 10 px under it, cards + hint centred in the space left; hint 7 px under the cards, 11/14 `tx2` | Same intent (`EditorWorkspace.cs:276-287`) but shifted by I2 | Fix I2 |
| I10 MUST | Scene strip | row, `gap 5`, no wrap. Caption "EN CADA ESCENA" + 3 px. Pill: height 32, `padding 0 11`, radius 16, border 1 `line`, `s1`, 11.5 `tx2`, `gap 6`: letter `tx`/800 · ON/OFF · changes in `acc`/600 with ellipsis. Scene that differs: border rgba(245,185,66,.55). Selected: `s3`, border `tx2` (`acc` if it differs). Trailing note 11 `tx2`, 4 px left margin | `WrapPanel`, pills with `Margin 0,0,5,5` (`EditorWorkspace.cs:~402-409`) | `StackPanel Orientation=Horizontal Spacing=5`, pill margin 0. The 5 px bottom margin is part of why the strip is cut |

## 8. Side panel

Artboard: `.side` `s1`, left border 1 px `line`, `padding 10px 10px 8px`, column `gap 6`.

| # | | Artboard | App | Change |
|---|---|---|---|---|
| P1 MUST | Width | 392 roomy / **336 compact** | 392 always (`EditorWorkspace.cs:49`) | Bind the column width to G1 |
| P2 MUST | Tabs | 2 equal columns in one box: border 1 `line2`, radius 8, clipped; 1 px `line2` divider between them. Tab: height 32, `padding 0 6`, 11.5/600 `tx2`, ellipsis. Selected: `s3`, `tx`, 700, and a 2 px `tx` line along the **whole bottom edge of the tab, inside the box** | Sizes match (`EditorWorkspace.cs:358-380`). The selected underline is inset about 8 px on each side and floats above the bottom edge (stock TabItem indicator) | Hide the stock selection pipe (`PART_SelectedPipe IsVisible=False`). Draw a `Border Height=2 Background=Text VerticalAlignment=Bottom` across the full tab width, inside the rounded clip |
| P3 MUST | Body | flex 1, `padding 3px 10px 6px` (8 px sides compact), border 1 `line`, radius 10, `bg`, thin scrollbar | Matches (`EditorWorkspace.cs:389-392`) | none |
| P4 MUST | Row height | `clamp(24, (panel height − 58) / (rows + 1), 33)`: 33 px when there is room, never under 24 | Fixed 32 (`EditorWorkspace.cs:404`) | Compute it; needed once the splitter shrinks the panel |
| P5 MUST | Header row | first cell "Bloque" 11/500 `tx2`, left. Scene chips: min-width 30 (26 compact), height = row − 6 (27), radius 5, border `line2`, `s2`, 11/800 `tx`, `padding 0 5`; selected `acc`/`acc-ink`. No rule above the header row | Chip height 26 (`EditorWorkspace.cs:420`) | Height = row height − 6 |
| P6 MUST | Rows | top rule 1 px `line` on every body row. Label: "**DST**" `tx`/700 + " · estado" `tx2`/500, 12 px, left. Cells 12 px tabular, centred, `tx2`. Current scene column: background rgba(255,255,255,.05), text `tx`. Changed value: `acc`/800; changed in the current column: `acc-bg` | Matches (`EditorWorkspace.cs:439-457`); cells have `Margin 0,1,0,0` | Fine. Add `FontFeatures="tnum"` |
| P7 NICE | Column widths | auto: at 336 px BASE is about 49 px and each scene 34 px | BASE 50 + 37 per scene (`EditorWorkspace.cs:403`) | 50 / 34 in compact |
| P8 MUST | Footnote | 11/14 `tx2`, `margin-top 6`. Shown only when the side panel is at least 372 px tall | Always shown (`EditorWorkspace.cs:468`) | Hide under 372 px |

## 9. Status bar

Artboard: 24 px, `s1`, top border 1 px `line`, `padding 0 16`, 11.5 `tx2`, left and right texts, one line.

App: matches (`EditorWindow.cs:184`, `203-222`). No change.

## 10. Buttons, globally (MUST)

The artboard has only these button shapes. Text is always centred on both axes.

| Kind | Height | Padding | Radius | Font | Colours |
|---|---|---|---|---|---|
| `.btn` (header) | 30 | 0 12 | 8 | 12.5 / 600 | `s2`, border `line2`, `tx`; hover `s3`; primary `acc`/`acc-ink`; disabled transparent, border `line`, `tx3` |
| `.btn.sm` (library, 26 in the search row) | 24 | 0 9 | 6 | 11.5 / 600 | same |
| `.btn.ico` | as above | as above | | | icon + `gap 5` |
| scene `.sc` | 28 | 0 10 (0 9 empty) | 7 | 12 / 800 | section 3 |
| zoom `.zb` | 28×28 | 0 (0 9 for Fit) | 7 | 11.5 / 600 for Fit | section 5.1 |
| icon button `.ib` | 24×24 | 0 | 6 | | `s2`, border `line2` |
| segments (source, tabs) | 28 / 32 | 0 | box 8 | 11.5 / 600, selected 700 | sections 4 and 8 |
| language segment | 22 + border | 3 9 | box 7 | 11.5 | section 2 |
| scene pill `.isc` | 32 | 0 11 | 16 | 11.5 | section 7 |

Rules for every `Button`, `ToggleButton`, `TabItem` and `ComboBox` in the app (make one factory in `UiTheme` and
route `HeaderButton`, `SceneButton`, `ZoomButton`, `lib-sm`, `lib-ib` and the pills through it):

1. Set `Height` **and** `MinHeight` to the same value (the Fluent theme's own `MinHeight`/`MinWidth` otherwise
   win on small buttons), and `MinWidth=0` unless the table gives one.
2. `Padding = <horizontal>,0`. Never leave the theme's default `8,5,8,6`: it is 1 px taller below than above and
   pushes the text up.
3. `HorizontalContentAlignment=Center` and `VerticalContentAlignment=Center`, always both. `HeaderButton`
   (`EditorWindow.cs:304-317`) sets only the vertical one.
4. The content is a `TextBlock` with `VerticalAlignment=Center`, `TextAlignment=Center` and **no `LineHeight`**.
   A `LineHeight` larger than the font puts the extra space under the text in Avalonia, which moves the label up.
5. Icon + text: `StackPanel Orientation=Horizontal Spacing=<gap>`, both children `VerticalAlignment=Center`. The
   icon goes in a fixed box (`Width=Height=14` or 16).
6. Never a text glyph as an icon (− + ⋯ « and the rail glyphs): the glyph's position depends on the font metrics
   and it is never centred.
7. `BorderThickness=1` on every bordered button; the height in the table includes the border.
8. Focus: 2 px `acc` outline, 2 px outside (inside for segments and tabs).

## 11. Icons, globally (MUST)

All icons are line icons: `Fill=null` (unless noted), `Stroke` = the control's foreground, round caps and joins.
Draw each as a `Path` on a `Canvas` of the viewBox size inside a `Viewbox` of the rendered size.

| Family | viewBox | Rendered | Stroke |
|---|---|---|---|
| Rail | 24 | 20×20 | 1.6 |
| Presets toggle (header) | 16 | 16×16 | 1.5 |
| Library and buttons (`.ic`) | 16 | 14×14 | 1.5 |
| Bank chevron | 16 | 10×10 | 1.5 |
| Select chevron | 10×6 | 10×6 | 1.6, `tx2` |

Sizes in the app today: rail glyphs are text at FontSize 16 (about 10 px of ink); the Presets icon is 15×13 built
from Borders; everything inside the flow is drawn at 80 % because of the stage scaling (F8).

## 12. Path data (ready for `Geometry.Parse`)

Circles and rounded rectangles of the SVG are converted to path commands so each icon is one string.

Rail, viewBox 24:

- Editor: `M2 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M18 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M11 7.5h2a1.5 1.5 0 0 1 1.5 1.5v6a1.5 1.5 0 0 1-1.5 1.5h-2a1.5 1.5 0 0 1-1.5-1.5v-6A1.5 1.5 0 0 1 11 7.5zM6 12h3.5M14.5 12H18`
- NAM: `M7 4h10a3 3 0 0 1 3 3v10a3 3 0 0 1-3 3H7a3 3 0 0 1-3-3V7a3 3 0 0 1 3-3zM7.5 13l2-4 2.5 7 2-9 2.5 6`
- IR: `M3 18h18M6 18V5M10 18v-8M14 18v-5M18 18v-2`
- SnapTone: `M4 12a8 8 0 1 0 16 0a8 8 0 1 0-16 0M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0M12 4v2M12 18v2M4 12h2M18 12h2`
- FX Lab: `M9 3h6M10 3v6l-5 9a2 2 0 0 0 1.8 3h10.4a2 2 0 0 0 1.8-3l-5-9V3M7.5 15h9`
- Footswitch: `M8 4h8a4 4 0 0 1 4 4v8a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4V8a4 4 0 0 1 4-4zM8 12a4 4 0 1 0 8 0a4 4 0 1 0-8 0`
- Batería / Drums: `M4 8a8 3 0 1 0 16 0a8 3 0 1 0-16 0M4 8v8c0 1.7 3.6 3 8 3s8-1.3 8-3V8`
- Ajustes / Settings: `M4 7h10M18 7h2M4 17h2M10 17h10M14 7a2 2 0 1 0 4 0a2 2 0 1 0-4 0M6 17a2 2 0 1 0 4 0a2 2 0 1 0-4 0`
- Perfil / Profile: `M5 7h14a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2zM7 11h4M7 14h2M14.5 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0`
- Firmware (new, not in the artboard; same style): `M12 15V4M7.5 8.5L12 4l4.5 4.5M5 15v3a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-3`

Header and library, viewBox 16:

- Presets toggle, outline: `M3.5 2.5h9a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-9a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zM6 2.5v11`
- Presets toggle, left pane (second `Path`, `Fill` = foreground, no stroke, visible only when the library is
  shown): `M3.5 2.5H6v11H3.5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2z`
- Backup: `M2.5 8a5.5 5.5 0 1 0 1.8-4.1M2.5 2.5v3h3M8 5v3.2l2 1.3`
- Hide library («): `M8 4L4 8l4 4M12.5 4l-4 4 4 4`
- On the GP-200 (pedal): `M3.5 3.5h9a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-9a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2zM3.8 8a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0-2.8 0M9.4 8a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0-2.8 0`
- On this Mac (laptop): `M4 3.5h8a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1zM1.5 12.5h13`
- More (new; three dots, `Fill` = foreground, no stroke): `M2.5 8a1.3 1.3 0 1 0 2.6 0a1.3 1.3 0 1 0-2.6 0M6.7 8a1.3 1.3 0 1 0 2.6 0a1.3 1.3 0 1 0-2.6 0M10.9 8a1.3 1.3 0 1 0 2.6 0a1.3 1.3 0 1 0-2.6 0`

Other:

- Select chevron, viewBox 10×6: `M1 1l4 4 4-4`
- Zoom minus, in a 28×28 box: `M9 14h10`; zoom plus: `M9 14h10M14 9v10` (stroke 1.8, round caps)

---

## Ordered checklist

1. Font: system font, not Inter. Remove the second palette in `EditorWindow.cs:24-27` (G0).
2. One button factory with the rules of section 10; route every button through it.
3. Rail: vector icons 20 px, no selected background, 3 px edge bar, three separators, one top-aligned stack in the
   artboard's order, 6 px top padding, labels SemiBold (R1–R7).
4. Signal flow layout: remove the `ScaleTransform`; computed tile width, zoom model, centred chain, 100 % = fit
   (F8).
5. Cables visible, dashed through off blocks across the gaps (C1–C3).
6. Input meter; meters centred above the plugs; jack labels aligned to the outer edges (J1–J3).
7. Tiles: selection ring, off border colour, LED glow, status row at 11 px, summary colours, badge (T1–T11).
8. Splitter: 9 px bar with the 40×3 grip, 132 px minimum flow, 176 px minimum inspector, double-click = auto,
   keyboard (section 6).
9. Inspector: remove the 20 px overflow and the permanent scrollbar, inset = `--pad`, scene strip as a single row
   10 px above the status bar (I1, I2, I10).
10. Inspector: knob 96 in the tall layout and the two shorter layouts (I5); select chevron (I4); base tick (I7).
11. Compact size set under 1168 px of content width: side panel 336, paddings, gaps (G1, P1).
12. Side panel: full-width 2 px underline on the selected tab, computed row height, footnote rule (P2, P4, P5, P8).
13. Library: bordered hide button, same row template on "On this Mac", current row style, keep "On the GP-200"
    selected when offline with the dashed note (L1, L3, L5, L6).
14. Header: title 19 px, vector Presets icon, bordered language switch, More as an icon button before the language
    switch, 72 px traffic-light column with a right border (H1, H2, H4, H9, H10).
15. Scene bar: dashed "editing" state and change chips (S5, S7).
16. Flow header: 22 px separators, vector − and +, pressed "Fit" at 100 % (F3–F5); gradient background (F2).
17. Dual chain metrics, lanes, mix box, SEND/RETURN pills (D1–D7).
18. Legend: transient message row; hide the keyboard hint at ≤ 1240 px (LG1, LG2).
