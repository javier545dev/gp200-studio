# Review of the 9 area windows against `04-signal-flow-pro.html`

Scope: NAM, IR, SnapTone, FX Lab, Footswitch, Drums, Firmware, Profile, Settings. The main window is out of scope.

How to read this:

- **MUST** = visible incoherence with the artboard language. **NICE** = polish.
- Fix the kit (part 1) first. About two thirds of what the user sees as "nothing is coherent" comes from the kit and
  repeats in all 9 windows.
- CSS references are to `design/editor-signal-flow/04-signal-flow-pro.html`. CSS line numbers are approximate (±3);
  selectors are exact. `AreaKit.cs` line numbers 14-135 are exact; the style and helper lines (146-279) come from a
  code map and may be off by a few lines.
- Screenshot strings are English, code strings are Spanish. Every text change applies to both locales.

Limits of this review:

- All screenshots are offline. Loaded states (IR list rows, footswitch tiles, settings tabs, drum grid cells) are
  reviewed from code only. Those items are tagged *(code)*.
- Nothing was built or run. Every Avalonia change below is a specification, not a tested patch.
- Two items need a check on a running build before they are closed: K1.3 (traffic lights) and K5.3 (button text
  centring).

---

## 1. Kit (`Mac/UI/Areas/AreaKit.cs`, `Mac/UI/UiTheme.cs`)

What is already right and must not change: all colour tokens in `UiTheme.cs:10-26` equal `:root`; chip geometry
(24 high, padding 0 9, radius 12, 7 px dot); button font 12.5/600, radius 8, padding 0 12; body padding 16; card
radius 10 with 1 px `--line`; the system font (`App.cs:59`).

### K1. Header (= `.top`)

| # | Sev | Artboard | Now | Change |
|---|---|---|---|---|
| K1.1 | MUST | `.top` height 56 (`--top-h`) | 52 (`AreaKit.cs:21`) | `HeaderHeight = UiTheme.HeaderHeight` (56). Line 45 follows automatically. |
| K1.2 | MUST | Right cluster order is chip, then buttons (`GP-200 desconectada` → `Conectar` → …) | buttons, then chip (`AreaKit.cs:62-63`) | Swap the two `right.Children.Add` lines: chip first, `headerActions` second. Keep spacing 10 and right margin 16. Fix the comment at line 129. |
| K1.3 | MUST (verify) | Everything in `.top` is vertically centred | Traffic lights sit at y ≈ 14 pt, the title block is centred at 26 pt. The lights look detached from the header. | `ExtendClientAreaTitleBarHeightHint` (line 45) is already set and does not move them. Use the same solution as the main window so both match. If the main window has no solution, this needs a native call (move the three `standardWindowButton`s to `y = (56 − 16) / 2`) on open and on resize. Do not close this item without a screenshot. |
| K1.4 | MUST | No icon in `.top`, but each area has a rail icon (20×20) | No icon | Add the area icon between the traffic-light column and the title: 20×20, `Text2`, margin `4,0,10,0`. New constructor parameter `string iconData`. Header columns become `80,Auto,*,Auto`. Icons in K8. |
| K1.5 | MUST | `.ident h1`: 19 px, line-height 22, weight 700, letter-spacing .1, no wrap | 15 px Bold (`AreaKit.cs:22`) | `FontSize = 19, LineHeight = 22, LetterSpacing = 0.1, TextTrimming = CharacterEllipsis`. |
| K1.6 | MUST | `.ident p`: 11.5 px `--tx2` | 11.5 px `Text3` (`AreaKit.cs:23`) | `Foreground = UiTheme.Text2`. |
| K1.7 | MUST | Title is short, subtitle never cut | Titles like "Load NAM · 32 slots"; subtitle cut with "…" in NAM and Firmware | Title = the rail name only. Subtitle must fit at the default width with chip and buttons present. Exact texts per window in part 2. Names stack: spacing 0 (line 52). |
| K1.8 | MUST | One chip text for one state | "GP-200 disconnected" (NAM, FX Lab), "Offline" (IR, SnapTone), "Not connected" (the other five) | Only two texts, set by one kit method `SetConnection(bool live)`: "GP-200 connected" / "GP-200 disconnected" (ES: "GP-200 conectada" / "GP-200 desconectada"). Remove the per-window strings (`NamWindow.cs:106`, `IrAreaWindow.cs:60`, `SnapToneAreaWindow.cs:70`, `FxLabAreaWindow.cs:197`, `FootswitchAreaWindow.cs:126`, `DrumAreaWindow.cs:387`, `ProfileAreaWindow.cs:49`, Settings `ShowConnection`, Firmware). |
| K1.9 | MUST | `.app.live .connchip`: text `--live`, border `rgba(74,222,128,.5)`, dot `--live` with 8 px glow | Live only recolours the dot (`AreaKit.cs:119`) | In `SetChip`: when live, `chipText.Foreground = UiTheme.Live`, `chip.BorderBrush = #804ADE80`, dot `Effect = new DropShadowEffect { BlurRadius = 8, Color = #4ADE80, OffsetX = 0, OffsetY = 0 }`. When not live, restore `Text2`, `Line`, no effect. |
| K1.10 | MUST | One amber button per screen (`Conectar`) | Header "Read GP-200" is amber in Footswitch and Settings, grey in IR, SnapTone, FX Lab, Firmware | Rule: a header button is always a plain `.btn` with a 14 px icon. Amber is for the one commit action of the window, in the footer (K7) or in the empty state (K6.5). |

### K2. Status bar (= `.status`)

| # | Sev | Artboard | Now | Change |
|---|---|---|---|---|
| K2.1 | MUST | Height 24, padding 0 16, 11.5 px `--tx2`, no wrap | `MinHeight = 28` plus margin 5, text wraps (`AreaKit.cs:71-72, 107`). Profile's empty bar measures 29 pt. | `Height = UiTheme.StatusHeight` (24), `statusSlot.Margin = new Thickness(16, 0)`. In `UseStatus`: `TextWrapping = NoWrap`, `TextTrimming = CharacterEllipsis`, tooltip bound to the full text. |
| K2.2 | MUST | Status text is `--tx2`. Only a real error is `--danger` (`.flowmsg.bad`) | White (`Text`) in NAM, IR, SnapTone, Footswitch, Settings. Red in FX Lab and Drums just for being offline. Amber in FX Lab otherwise. | `UseStatus` sets `Foreground = Text2`. Add `SetStatus(string text, bool error = false)`: `Danger` only when `error`. Remove all colour assignments on status blocks in the windows (FX Lab `Message`, Drums status colours, Firmware declaration). "Not connected" is not an error. No amber status text. |
| K2.3 | MUST | Right slot is `--tx2` | `Text3` (`AreaKit.cs:27`) | `Foreground = Text2`. |
| K2.4 | MUST | Bar is never empty | Empty in Profile | Each window sets a default text. Texts in part 2. |

### K3. Body, sections, cards

| # | Sev | Artboard | Now | Change |
|---|---|---|---|---|
| K3.1 | MUST | `.cap`: 10.5 px, 700, letter-spacing .9, uppercase, `--tx2` | 11 px, .6, `Text3` (`SectionLabel`, ~`AreaKit.cs:208`) | `FontSize = 10.5, LetterSpacing = 0.9, Foreground = Text2`. |
| K3.2 | MUST | Gaps come from `--pad` 16 and `--gap` 10 | Section gap is 14 or 16 depending on the window; label to card 8 | Add `AreaKit.Stack(params Control[])` with `Spacing = 16` and use it in every window. `Section` spacing 8 → 6. Delete the per-window `Spacing = 14`. |
| K3.3 | MUST | Scrollbars do not cover content | SnapTone: the right border of every card is hidden under the scrollbar. Firmware and Footswitch: right gutter 20, left 16. | Add `AreaWindow.ScrollBody(Control content)`: sets body padding to `16,16,0,16`, wraps content in a `ScrollViewer` and gives the content `Margin = 0,0,16,0`. Use it in NAM, SnapTone, Footswitch, Firmware, Settings tabs. Delete the ad-hoc `Padding = 0,0,4,0`. |
| K3.4 | MUST | One frame per group. Surfaces alternate: `--bg` page → `--s1` card, or `--s1` pane → `--bg` panel | FX Lab and IR put a `Bg` list with its own border inside an `S1` card: two nested frames. Footswitch does the same with tiles *(code)*. | Rule: a list or table is itself the card. Add `AreaKit.TablePanel()`: `Surface1`, 1 px `Line`, radius 10, padding 0, `ClipToBounds`. Never place a bordered list inside `AreaKit.Panel`. |
| K3.5 | NICE | Card padding from `--pad`/`--gap` | 14 | 12. |

### K4. Fields

| # | Sev | Artboard | Now | Change |
|---|---|---|---|---|
| K4.1 | MUST | Disabled controls stay dark: `--tx3` text, `--line` border | Disabled `TextBox` and `ComboBox` fall back to the Fluent light-grey fill. See Drums: Meter, Bars, Tempo, Instrument, Tick, Value are grey slabs. | Add styles `TextBox:disabled /template/ Border#PART_BorderElement` and `ComboBox:disabled /template/ Border#Background`: `Background = Bg`, `BorderBrush = Line`; `Foreground = Text3` on the control. Also override the theme resources `TextControlBackgroundDisabled`, `TextControlBorderBrushDisabled`, `ComboBoxBackgroundDisabled`, `ComboBoxBorderBrushDisabled`. |
| K4.2 | MUST | Field and button on one row have the same height | `MinHeight = 30` only (~`AreaKit.cs:186-196`) | `Height = 30` for `TextBox` and `ComboBox`, padding `9,0`, `VerticalContentAlignment = Center`, `FontSize = 12.5`. Radius stays 8 to match the button next to it. |
| K4.3 | MUST | Placeholder is `--tx3` | Watermark uses theme colour | Set `TextControlPlaceholderForeground` (and the focused/pointerover variants) to `Text3`. |
| K4.4 | MUST | Focus = 2 px `--acc` outline, offset 2 (`:focus-visible`) | 1 px accent border on `TextBox` only | Add a kit `FocusAdorner` (2 px `Accent` border, radius +2, margin −3) and set it on `Button`, `TextBox`, `ComboBox`, `CheckBox`, `ToggleSwitch`, `ListBoxItem`. |
| K4.5 | MUST | Field caption is a short noun; rules go under the field | Captions carry the rules: "Name · 1–16 letters, numbers, spaces, _ or -", "Name (ASCII, up to 16)", "Name (1–16 ASCII characters)" — three wordings for one rule | New `AreaKit.Field(caption, control, note)`: caption 11.5/600 `Text2` (unchanged), note 11 px `Text3` under the control, margin-top 4. Caption is "Name" in all three windows; note is "1–16 characters: letters, numbers, spaces, _ or -". |
| K4.6 | MUST | On/off is a switch: `.tog` 34×20, radius 10, border `--line2`, bg `--s3`, 14 px knob `--tx2`; on = `--acc` with knob `--acc-ink` | Fluent `CheckBox`, 20×20, used for every on/off | Add `AreaKit.Toggle(string label)`: a `ToggleSwitch` restyled to those values, no On/Off content text, label 12.5 `Text` to its right with 8 px gap. Use it for settings-type options. Which controls change is listed per window. |
| K4.7 | MUST | Small controls sit at text scale | The remaining checkboxes are 20×20 next to 12.5 px text | `CheckBox` style: box 16×16, radius 4, border 1 px `Line2`, bg `Bg`; checked: bg and border `Accent`, glyph `AccentInk`; content margin-left 8. Used only for confirmations ("I already have a full backup"). |
| K4.8 | NICE | Select chevron 10×6, `--tx2` (`.msel`) | Fluent glyph, larger and white | `ComboBox /template/ PathIcon#DropDownGlyph`: `Width = 10, Height = 6, Foreground = Text2`. |
| K4.9 | NICE | `[–] 100 % [+]` stepper in the flow toolbar | Drums builds its own | `AreaKit.Stepper(TextBox value)`: two 30×30 buttons (padding 0, text "–" / "+", 14 px), value box 56 wide centred between them, gap 4. |

### K5. Buttons (= `.btn`)

| # | Sev | Artboard | Now | Change |
|---|---|---|---|---|
| K5.1 | MUST | `height: 30px` | `MinHeight = 30` (~`AreaKit.cs:164`) | `Height = 30`, `MinHeight = 0`, `MinWidth = 0`. |
| K5.2 | MUST | Text centred on both axes | `HorizontalContentAlignment` is not set by the kit; `AreaControls.Action` sets `HorizontalAlignment = Left` (`AreaControls.cs` ~27) | Set `HorizontalContentAlignment = Center` and `VerticalContentAlignment = Center` in the base style, and the same two setters on `Button /template/ ContentPresenter#PART_ContentPresenter`. |
| K5.3 | MUST (verify) | Cap height optically centred | In every screenshot the label sits about 1 pt above the centre (e.g. "Browse…": box centre 135 pt, cap-height centre 133.75 pt) | After K5.1-K5.2, zoom a 2x screenshot. Accept if the cap-height centre is within 0.5 pt of the box centre. If it is still high, use padding `12,1,12,0` in the base style. Same check for the chip text. |
| K5.4 | MUST | `.btn.pri` keeps weight 600 | `FontWeight.Bold` (~`AreaKit.cs:174`) | Remove the weight setter. |
| K5.5 | MUST | `.btn[aria-disabled]`: text `--tx3`, bg transparent, border `--line`, for every variant | Disabled = `Surface2` fill; disabled primary = `Surface3` fill (~`AreaKit.cs:172, 178`) | Both: `Background = Transparent`, `BorderBrush = Line`, `Foreground = Text3`. |
| K5.6 | MUST | `.btn.dng`: solid `--danger`, border `--danger`, text `#230705`. It is the confirm button of a destructive dialog. | `.danger` = red outline, transparent (~`AreaKit.cs:181`). This variant does not exist in the artboard. | `.danger` becomes the solid artboard variant (hover `#FF938B`), used only on the confirm button of a confirmation dialog. Add `.danger-text`: a plain `.btn` with `Foreground = Danger`, for in-window buttons that open that dialog (label ends in "…"). |
| K5.7 | MUST | `.btn.sm`: height 24, padding 0 9, 11.5 px, radius 6 | Missing | Add class `small`. Use for buttons inside a row of text (Firmware "Check now" next to a value, SnapTone library row). |
| K5.8 | MUST | `.btn.ico`: icon 14×14, gap 5 | No icon support | `AreaKit.IconButton(string iconData, string text)`: horizontal `StackPanel`, spacing 5, `AreaKit.Icon(iconData, 14)` + text, both vertically centred. |
| K5.9 | NICE | — | `.ghost` has no border | Keep it for link-like actions only (Firmware guide link), `Text2`, hover `Text`. |

### K6. Lists, tables, empty states, notices

| # | Sev | Artboard | Now | Change |
|---|---|---|---|---|
| K6.1 | MUST | `.row`: transparent 3 px left border; current row = bg `--s3` + left border `--acc` | Selected row = `AccentBg` fill in FX Lab (window-local style); theme default elsewhere | `ListBoxItem`: `Height = 30`, padding `10,0`, radius 0, `BorderThickness = 3,0,0,0` transparent. `:selected` → `Surface3` + `BorderBrush = Accent`, text `Text`. `:pointerover` → `Surface2`. Remove the override in `FxLabAreaWindow.cs`. |
| K6.2 | MUST | Table header lives inside the panel (`Bloque / BASE / A …` row) | FX Lab's header row floats above the list border with margin `15,0,26,6` | `AreaKit.TableHeader(columns)`: first row inside `TablePanel`, height 30, 11.5 px `Text2`, bottom border 1 px `Line`, same column grid and the same horizontal padding as the rows (13 left = 3 border + 10). |
| K6.3 | MUST | Empty rows: `--tx3` italic ("vacío") | Not applied *(code)* | Empty IR slots and empty FX Lab destinations show italic `Text3` "empty". |
| K6.4 | MUST | One empty-state pattern | Five variants: IR 12 px with a broken wrap ("…20 / slots."), FX Lab 12.5 px, Drums 12.5 px, Footswitch and Settings a full-width card with one line and 550 pt of void | `AreaKit.Empty(iconData, title, text, Button? action = null)`: centred column, `MaxWidth = 320`; icon 20×20 `Text3`; 10 px; title 12.5/600 `Text`; 4 px; text 11.5 `Text2`, centred, wrap, `LineHeight = 16`; 12 px; optional button. All five use it. |
| K6.5 | MUST | — | Read buttons are enabled-looking while offline | The empty-state action is the amber button of the window until data is read. Offline it is disabled (K5.5) and the text says where to connect. |
| K6.6 | NICE | `.srcnote`: padding 5 8 6, radius 7, border `--line`, bg `--bg`, 11 px / 14, `--tx2` | Plain hint text for warnings | `AreaKit.Notice(text)` with those values (use `Surface1` when it sits on `Bg`). Used by Firmware and FX Lab. |
| K6.7 | NICE | — | `Hint` is 12 px `Text3`, line-height 17 | 11.5 px `Text2`, line-height 16. `Text3` on `Surface1` is too faint for instructions. |

### K7. Footer action bar (new)

MUST. The artboard keeps a bottom strip ("EN CADA ESCENA") above the status bar. The area windows put the commit
button at the bottom of the last card instead: in SnapTone it is below the fold and invisible on open.

- `AreaWindow.SetFooter(Control? left, params Button[] right)`.
- Root grid rows become `Auto,*,Auto,Auto` (`AreaKit.cs:78`); the footer is row 2, the status bar row 3.
- Footer: height 50, `Background = Surface1`, top border 1 px `Line`, padding `16,0`. Left slot: secondary action or
  progress. Right slot: buttons with spacing 8, the amber one last.
- Hidden when nothing is set.
- A `ProgressBar` in the left slot: height 4, width 180, vertically centred.

### K8. Icons (new `AreaKit.Icon`)

MUST. The area windows have no icons at all, so they do not read as part of the same app as the rail.

```csharp
// box = 24 for area icons (shown at 20), 16 for button icons (shown at 14).
internal static Control Icon(string data, double size, double box, double stroke, IBrush? brush = null) =>
    new Viewbox { Width = size, Height = size, Child = new Canvas { Width = box, Height = box, Children = {
        new Path { Data = Geometry.Parse(data), Stroke = brush ?? UiTheme.Text2, StrokeThickness = stroke,
                   StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round } } } };
```

Sizes are fixed. Do not scale them to taste.

- Area icon: 20×20 shown, box 24, stroke 1.6 (`.rail svg`). Header and empty states.
- Button icon: 14×14 shown, box 16, stroke 1.5 (`.ic`). Never smaller than 14.
- No fill, round caps and joins, colour = the text colour of the host.

Area icons, converted from the rail SVGs (HTML lines 672-681) to path data:

| Area | Data (box 24) |
|---|---|
| NAM | `M7,4H17A3,3 0 0 1 20,7V17A3,3 0 0 1 17,20H7A3,3 0 0 1 4,17V7A3,3 0 0 1 7,4Z M7.5,13l2,-4 2.5,7 2,-9 2.5,6` |
| IR | `M3,18h18M6,18V5M10,18v-8M14,18v-5M18,18v-2` |
| SnapTone | `M4,12a8,8 0 1,0 16,0a8,8 0 1,0 -16,0 M9,12a3,3 0 1,0 6,0a3,3 0 1,0 -6,0 M12,4v2M12,18v2M4,12h2M18,12h2` |
| FX Lab | `M9,3h6M10,3v6l-5,9a2,2 0 0 0 1.8,3h10.4a2,2 0 0 0 1.8,-3l-5,-9V3M7.5,15h9` |
| Footswitch | `M8,4H16A4,4 0 0 1 20,8V16A4,4 0 0 1 16,20H8A4,4 0 0 1 4,16V8A4,4 0 0 1 8,4Z M8,12a4,4 0 1,0 8,0a4,4 0 1,0 -8,0` |
| Drums | `M4,8a8,3 0 1,0 16,0a8,3 0 1,0 -16,0 M4,8v8c0,1.7 3.6,3 8,3s8,-1.3 8,-3V8` |
| Settings | `M4,7h10M18,7h2M4,17h2M10,17h10 M14,7a2,2 0 1,0 4,0a2,2 0 1,0 -4,0 M6,17a2,2 0 1,0 4,0a2,2 0 1,0 -4,0` |
| Profile | `M5,7H19A2,2 0 0 1 21,9V15A2,2 0 0 1 19,17H5A2,2 0 0 1 3,15V9A2,2 0 0 1 5,7Z M7,11h4M7,14h2 M14.5,12a1.5,1.5 0 1,0 3,0a1.5,1.5 0 1,0 -3,0` |
| Firmware (new, the artboard rail has none) | `M8,6H16A2,2 0 0 1 18,8V16A2,2 0 0 1 16,18H8A2,2 0 0 1 6,16V8A2,2 0 0 1 8,6Z M9,3v3M15,3v3M9,18v3M15,18v3M3,9h3M3,15h3M18,9h3M18,15h3` |

Button icons (box 16):

| Use | Data | Source |
|---|---|---|
| Read / Refresh / Check now | `M2.5,8a5.5,5.5 0 1,0 1.8,-4.1M2.5,2.5v3h3` | "Respaldo" icon (HTML 686) without the clock hands |
| Back up | `M2.5,8a5.5,5.5 0 1,0 1.8,-4.1M2.5,2.5v3h3M8,5v3.2l2,1.3` | "Respaldo" icon, unchanged |
| Play (new) | `M5,3.5v9l7,-4.5z` | drawn in the same grammar |
| Stop (new) | `M5.5,4H10.5A1.5,1.5 0 0 1 12,5.5V10.5A1.5,1.5 0 0 1 10.5,12H5.5A1.5,1.5 0 0 1 4,10.5V5.5A1.5,1.5 0 0 1 5.5,4Z` | drawn in the same grammar |

Check each path once against the rail in the main window; the arc conversions were done by hand.

"Browse…", "Choose…", "Load", "Save" and "Install" stay text-only, like `Guardar` and `Conectar` in the artboard.

---

## 2. Per window

Each window lists: the composition, then the differences from its screenshot. Kit items are not repeated; after part
1 every window already gets the 56 px header, icon, chip, status bar, buttons, fields and labels.

### 2.1 NAM (`Nam/NamWindow.cs`, `v-nam.png`)

Composition:

- Header: NAM icon · title "NAM" · subtitle "32 model slots on the pedal" · chip. No header button.
- Body (`ScrollBody`, `Stack`):
  - MODEL: card with the file row (read-only field + "Browse…") and one hint line.
  - DESTINATION: card with "Slot" select (full width), "Name" field with the rule as note (K4.5), one hint line.
- Footer: left "Rename installed NAM" (plain), right "Load" (amber).
- Size 580×500, `MinHeight = 500`.

| # | Sev | Difference | Change |
|---|---|---|---|
| N1 | MUST | Title "Load NAM · 32 slots"; subtitle cut at "…stored in the …" | Title and subtitle as above (`NamWindow.cs:70`). |
| N2 | MUST | Offline, the select shows "NAM 01 · installed name unknown · status not read", which reads like data | Offline: select disabled with placeholder "Connect the GP-200 to read the 32 slots". Never list slots that were not read. |
| N3 | MUST | "Rename installed NAM" and "Load" sit inside the Destination card; Rename does not use the file at all | Move both to the footer (K7). Remove the `Actions` row from the card. |
| N4 | MUST | Caption "Name · 1–16 letters, numbers, spaces, _ or -" | Caption "Name" + note (K4.5). Caption "Destination NAM slot" → "Slot". |
| N5 | MUST | 105 pt of empty body under the last card | Height 600 → 500, `MinHeight` 520 → 500 (`NamWindow.cs:70, 76`). |
| N6 | NICE | Two hint paragraphs of two lines each | Shorten to one line each: "Native A2 Lite · 48 kHz · no CLO conversion." and "One NAM block per preset. A model in use cannot be replaced." |
| N7 | MUST | Status text is white | K2.2. Default text stays "Connect the GP-200 to read and load NAM models." |

### 2.2 IR (`Ir/IrAreaWindow.cs`, `v-ir.png`)

Composition (the artboard's library + detail split):

- Header: IR icon · "IR" · "20 user slots · 1024 samples" · chip · "Read bank" (plain, read icon).
- Body `FullBleed`, grid `288,*`:
  - Left pane = `.lib`: `Surface1`, right border 1 px `Line`, no radius. Top row 36 high, padding `12,0`: cap "IR SLOTS"
    left, count "0 of 20" right (11.5 `Text2`). Then the list, no border, rows per K6.1: slot number `Text3` (width
    26), name `Text`; empty slot italic `Text3`.
  - Right pane, padding 16, `Stack`:
    - SLOT 03 (cap shows the selected slot number): card with "Name" field and "Rename" button on the same row
      (grid `*,8,Auto`), rule as note.
    - IMPORT WAV: card with the hint and "Import WAV…" (amber) right-aligned.
    - Below the cards, left-aligned: "Clear slot contents…" (`danger-text`).
- Before the bank is read: the left pane shows `AreaKit.Empty` (IR icon, "Bank not read", "Read the bank to see the
  20 slots.", action "Read bank"). The right pane shows nothing but a centred 11.5 `Text2` line "Select a slot."
- Status: left = state, right hint "Every write is verified by reading the bank back."
- Size 760×540 unchanged.

| # | Sev | Difference | Change |
|---|---|---|---|
| I1 | MUST | Title "User IR bank" | "IR" (`IrAreaWindow.cs:51`). |
| I2 | MUST | Left side is a 280 pt black box with radius 10 inside the padded body, with its own label above | Full-bleed `Surface1` pane of 288 (= `--lib-w`) as described. Remove columns `280,16,*`. |
| I3 | MUST | Empty text wraps as "…the unit's 20 / slots." with tight leading, 12 px `Text3` | `AreaKit.Empty` (K6.4). Remove the raw `IrEmpty` block. |
| I4 | MUST | Offline and with no slot selected, "Rename slot", "Clear slot contents…" and "Import WAV to slot…" all look enabled | Disable all three until a slot is selected and the pedal is connected (K5.5). Hide both cards until a slot is selected. |
| I5 | MUST | Red-outlined "Clear slot contents…" sits next to "Rename slot" as if they were a pair | `danger-text`, alone, left-aligned under the cards. Its confirmation dialog uses solid `.danger` (K5.6). |
| I6 | MUST | Name field alone on a row, button on the next row | Field and "Rename" on one row. Label "Rename slot" → "Rename". |
| I7 | MUST | Caption "Name (ASCII, up to 16)" | K4.5. |
| I8 | MUST | Status text white and larger than the right hint | K2.1-K2.3; remove the raw `status` block styling. |
| I9 | NICE | "Import WAV to slot…" | "Import WAV…" (the card already says which slot). |

### 2.3 SnapTone (`SnapTone/SnapToneAreaWindow.cs`, `v-snaptone.png`)

Composition (two columns, no scroll at the default size):

- Header: SnapTone icon · "SnapTone" · "Convert a NAM to CLO and load it into a slot" · chip · "Read slots" (plain,
  read icon).
- Body (`ScrollBody`), grid `*,16,*`:
  - Left column, `Stack`:
    - SOURCE: card with the "NAM or CLO file" row (field + "Browse…").
    - CONVERSION: card with two toggles (K4.6). Under each toggle, its file row, visible only when the toggle is on.
      First line of the card: hint "Tone Match is always on for NAM conversion."
  - Right column, `Stack`:
    - DESTINATION: card with "Slot" select and "Name" field with note.
    - LIBRARY: card with one row: path (11.5 `Text2`, ellipsis in the middle, tooltip with the full path), "Choose…"
      and "Open" as `small` buttons. One hint line under it.
- Footer: left = progress bar + "Cancel" (`small`, visible only while converting); right = "Convert only" (plain),
  "Load" (amber).
- Size 860×520, `MinWidth = 760`, `MinHeight = 480`. Remove `MaxHeight = 900` (`SnapToneAreaWindow.cs:63`).

| # | Sev | Difference | Change |
|---|---|---|---|
| S1 | MUST | The commit buttons are below the fold; the window opens with no visible primary action | Footer (K7). |
| S2 | MUST | Right border of all four cards is hidden under the scrollbar | K3.3. |
| S3 | MUST | Title "Load SnapTone" | "SnapTone" (`SnapToneAreaWindow.cs:57`). |
| S4 | MUST | Two empty file fields with "Browse…" are shown although both options are off | Show each file row only when its toggle is on. |
| S5 | MUST | 20 px Fluent checkboxes for "Corrective IR" and "Tone Match reference WAV" | `AreaKit.Toggle`. Drop "(optional)" from both labels; a switch that is off already says so. |
| S6 | MUST | The hint "Tone Match is always enabled…" is in the FILE card, the Tone Match option is in the next card | Move the hint to the top of CONVERSION. |
| S7 | MUST | LIBRARY takes 290 pt: field, "Choose…", hint, and "Open library" alone on its own row | One row as described. It is a preference, so it goes last and small. |
| S8 | MUST | Four stacked sections 780 pt tall for 5 inputs | Two columns as described. |
| S9 | MUST | Captions "NAM / CLO", "Target slot", "Name (1–16 ASCII characters)" | "NAM or CLO file", "Slot", "Name" + note (K4.5). |
| S10 | MUST | "Cancel conversion" is always visible, disabled | Visible only while a conversion runs. |
| S11 | MUST | Red 12 px raw text when the converter is missing *(code)* | `AreaKit.Notice` at the top of the left column, plus `SetStatus(error: true)`. |
| S12 | NICE | Status "Offline: Convert only is available." | "GP-200 disconnected: only “Convert only” is available." |

### 2.4 FX Lab (`FxLab/FxLabAreaWindow.cs`, `v-fxlab.png`)

Composition:

- Header: FX Lab icon · "FX Lab" · "Install a .fxlab package into a destination on the pedal" · chip · "Refresh"
  (plain, read icon).
- Body, grid rows `Auto,Auto,Auto,Auto,*`, row gap 16 between groups:
  - PACKAGE: card, one row: file name 12.5/600 `Text` (ellipsis), details 11.5 `Text2` under it, "Browse…" right.
  - `AreaKit.Notice`: "Only install packages from sources you trust."
  - DESTINATIONS: cap on the left; on the same row, right-aligned: toggle "Available only" and count chip.
  - Search field, full width, height 30.
  - `TablePanel` filling the rest: header row (Destination, Installed, Capacity, Status) + rows; `AreaKit.Empty` when
    there are no rows.
- Footer: left = progress bar; right = "Install" (amber).
- Size 780×640 unchanged.

| # | Sev | Difference | Change |
|---|---|---|---|
| F1 | MUST | The list (`Bg`, radius 10, border) is nested in a card (`Surface1`, radius 10, border): double frame | Remove the outer card. The table is the card (K3.4). |
| F2 | MUST | Column headers float between the toolbar and the list, outside the list border, aligned by margin `15,0,26,6` | Header inside the panel (K6.2). Delete the margin. |
| F3 | MUST | "Install effect" sits at the bottom of the card | Footer (K7). Label "Install". |
| F4 | MUST | Status "Connect the GP-200 to use FX Lab." is red; amber is used for normal messages | K2.2. |
| F5 | MUST | "Choose a .fxlab file" is 14 px, a size the artboard does not use | 12.5/600. Details 12 `Text3` → 11.5 `Text2`. |
| F6 | MUST | "Available only" is a 20 px checkbox with a 12.5 px label; the control is 26 high beside a 32 high search field | `AreaKit.Toggle`, on the DESTINATIONS label row. |
| F7 | MUST | Selected row uses `AccentBg` *(code)* | K6.1. |
| F8 | MUST | Status column uses `Accent` for "occupied" *(code)*; amber means "changed by the scene" in the artboard | `Live` for available, `Text2` for occupied, `Text3` for unavailable. Remove `Opacity = 0.68`; use `Text3` on the row instead. |
| F9 | MUST | Empty text 12.5 `Text3` in the middle of a 280 pt black box | `AreaKit.Empty` (FX Lab icon, "No destinations read", "Connect the GP-200 and refresh.", action "Refresh"). |
| F10 | NICE | Count chip "0 / 0" while nothing is read | Hide the chip until destinations are read. |

### 2.5 Footswitch (`Footswitch/FootswitchAreaWindow.cs`, `v-footswitch.png`)

Composition:

- Header: Footswitch icon · "Footswitch" · "What each footswitch does on TAP and on HOLD" · chip · "Read GP-200"
  (plain, read icon).
- Before reading: body = `AreaKit.Empty` centred (Footswitch icon, "Settings not read", "Read the GP-200 to see and
  change its footswitches.", amber "Read GP-200"; offline the button is disabled and the text is "Connect the GP-200
  in the main window first.").
- After reading *(code)* (`ScrollBody`, `Stack`):
  - Toolbar row, no card, height 30: "FS Mode" select (120), "Template" select (160), spacer, "Reset template…"
    (`danger-text`) right.
  - Scene hint as `AreaKit.Notice`.
  - FOOTSWITCHES: 4-column grid, gap 10. Each tile is a card (`Surface1`, 1 px `Line`, radius 10, padding 12)
    directly on the body. Tile: cap "FS 1"; rows "TAP" and "HOLD" with the label as cap (width 40) and the select
    stretched.
  - COMBINATIONS: same grid and tiles.
- Size 880×700 unchanged.

| # | Sev | Difference | Change |
|---|---|---|---|
| W1 | MUST | A full-width card holding one sentence, then 550 pt of void | `AreaKit.Empty`, centred. |
| W2 | MUST | Amber "Read GP-200" in the header | Plain with icon (K1.10). Amber moves to the empty state. |
| W3 | MUST | The same sentence appears in the card and, in other words, in the status bar | Status default: "GP-200 disconnected." When connected and not read: "Settings not read." |
| W4 | MUST *(code)* | Tiles are `Bg` boxes (radius 8, padding 10) inside an `S1` section card; grid uses the `0,0,-8,-8` margin trick | Tiles are the cards (K3.4). `Grid` with 4 star columns and `ColumnSpacing = RowSpacing = 10`. Remove `Framed`. |
| W5 | MUST *(code)* | Tile title is 12.5 Bold raw; TAP/HOLD labels are 12.5 `Text2` at width 44 with combos fixed at 124 | Title and labels as caps (K3.1); selects stretch. |
| W6 | MUST *(code)* | "Reset template…" uses the outlined danger | `danger-text` (K5.6). |
| W7 | MUST *(code)* | Template row is a `WrapPanel` with a `24,2,0,2` margin | Toolbar row as described. |

### 2.6 Drums (`Drum/DrumAreaWindow.cs`, `v-drums.png`)

Composition (the artboard's main column: tool strip, canvas, bottom strip):

- Header: Drums icon · "Drums" · "100 rhythms · “Save bank” writes them to the pedal" · chip · "Play" (plain, play
  icon) · "Stop" (plain, stop icon) · "Save bank" (plain; it becomes amber only when there are unsaved edits).
- Body `FullBleed`, rows `46,*,46`:
  - Tool strip (= `.scenes`, height 46 = `--sc-h`, padding `16,0`, bottom border 1 px `Line`, items centred, gap 10):
    cap "RHYTHM" · rhythm select (240) · 1×22 separator (`.sep`) · cap "LENGTH" · meter select (84) · bars select
    (72) · "Set length" (`small`) · length preview 11.5 `Text2` · separator · cap "TEMPO" · stepper (K4.9) · "BPM"
    11.5 `Text2`.
  - Grid area on `Bg`, padding 16. `AreaKit.Empty` when no rhythm is loaded.
  - Hit strip (height 46, top border 1 px `Line`, padding `16,0`, gap 10): cap "SELECTED HIT" · instrument select
    (140) · "Tick" field (70) · "Value" field (56) · "Apply" (`small`) · "Delete hit" (`small`, plain). With no hit
    selected the strip shows only the cap and the hint "Click to add or remove a hit. Right-click to edit one."
- Size 1000×680 unchanged.

| # | Sev | Difference | Change |
|---|---|---|---|
| D1 | MUST | Six disabled fields render as light-grey slabs | K4.1. This is the most visible defect of the nine windows. |
| D2 | MUST | Three cards (RHYTHM, LENGTH AND TEMPO, SELECTED HIT) take 280 pt above the grid, with captions over every field | Tool strip and hit strip as described; the grid gets the space. |
| D3 | MUST | Title "Drum grid" | "Drums". The macOS window title keeps the rhythm name and the edited mark. |
| D4 | MUST | Play, Stop, Save bank are inside the RHYTHM card | Header buttons, with icons. |
| D5 | MUST | Offline, the rhythm select shows "01 · Classic Rock 1" and is enabled, while the grid says "No rhythm loaded" | Offline: select disabled with placeholder "Connect the GP-200". |
| D6 | MUST | Status "The GP-200 is not connected…" in red | K2.2. Text: "GP-200 disconnected. Connect it in the main window to edit rhythms." |
| D7 | MUST | "–" and "+" are two loose 34 pt buttons around a 64 pt field | K4.9. |
| D8 | MUST | "Delete hit" uses the outlined danger *(code)* | Plain `small` button. Removing a note is undoable editing, not a destructive action. |
| D9 | MUST | Empty text in two centred lines with tight leading | `AreaKit.Empty` (Drums icon, "No rhythm loaded", "Connect the GP-200 and choose a rhythm."). |
| D10 | MUST *(code)* | Cells: 24×21, radius 3, font 10; column header 9/10 px | Cells 22×22, radius 4, gap 2. Empty: `Surface1` + 1 px `Line`. Hit: `Surface3` + 1 px `Text2`, dot `Text`. Selected: `Accent` fill, `AccentInk` dot. Bar starts: 1 px `Line2` on the left. Column header 10.5 `Text3`, bar numbers `Text2`. Row labels 11.5 `Text2`, width 110. No amber for plain hits. |
| D11 | NICE | "GRID" label with an info text on the right | Drop the label; put the info text in the status bar's right slot. |

### 2.7 Firmware (`Mac/Updates/FirmwareWindow.cs`, `v-firmware.png`)

Composition (a status summary, then four numbered steps):

- Header: Firmware icon · "Firmware" · "Guide to install the Custom firmware" · chip · "Check now" (plain, read icon).
- Body (`ScrollBody`, `Stack`):
  - `AreaKit.Notice`: "This app never writes firmware. Valeton's official software installs it, so a bug here cannot
    brick the pedal."
  - VERSIONS: card with three key/value rows (key 11.5 `Text2`, width 150, no colon; value 12.5 `Text`): Pedal,
    Installed, Latest Custom. Bottom of the card, after a 1 px `Line` divider: toggle "Check for new versions
    automatically".
  - STEPS: one `TablePanel`, four rows separated by 1 px `Line`, each with padding `12,10`:
    number badge (20×20 circle, 1 px `Line2`, 11.5/700 `Text2`) · title 12.5/600 `Text` + text 11.5 `Text2` (wrap) ·
    action button right, vertically centred.
    1. Back up — "Back up 256 presets" (back-up icon) and, under the text, checkbox "I already have a full backup".
    2. Get Valeton's firmware — "Open download page".
    3. Generate the Custom .bin — "Open generator".
    4. Install — "Open Valeton software".
  - Step states: done = badge `Live` border with a check, title `Text2`; current = badge `Accent` fill with
    `AccentInk` number, and its button is the only amber one; later = button plain (disabled where a previous step
    is required).
- Footer: left "Goaltoday's guide" (`ghost`); right "Mark as installed" (plain).
- Size 660×720.

| # | Sev | Difference | Change |
|---|---|---|---|
| U1 | MUST | Subtitle cut: "…installs the firmwa…" | Title and subtitle as above. |
| U2 | MUST | Status shows a raw exception: "Response status code does not indicate success: 403 (rate limit exceeded)." | "Could not check for updates (rate limit). Try again later." with `error: true`. Never print exception text; log it. |
| U3 | MUST | "1. STATUS" is numbered as a step but is not one | Unnumbered VERSIONS card; steps are 1-4. |
| U4 | MUST | Five separate cards, each with a paragraph and a button alone on its own row at the right; long labels ("Open Valeton's download page", "Download and open the generator") | One step list with the button on the row and the short labels above. |
| U5 | MUST | All step buttons look the same; the amber one is at the very bottom, below the fold | Amber follows the current step. |
| U6 | MUST | Keys end in ":" and are 12.5 `Text3` at width 170 | No colon, 11.5 `Text2`, width 150. |
| U7 | MUST | "Check for new versions automatically (firmware and app)" is a checkbox | `AreaKit.Toggle`; drop the parenthesis. |
| U8 | MUST | Right gutter 20, left 16; scrollbar over the card edge | K3.3. |
| U9 | MUST | Intro is a loose paragraph on the page | `AreaKit.Notice`. |
| U10 | MUST | "View Goaltoday's guide" is a full button alone at the bottom-left *(code)* | Footer, `ghost`. |
| U11 | NICE | "Not marked (this app is built for Custom 0.8.4 R1)" | Value "Not marked"; second line 11 `Text3` "This app targets Custom 0.8.4 R1". |

### 2.8 Profile (`Profile/ProfileAreaWindow.cs`, `v-profile.png`)

Composition:

- Header: Profile icon · "Profile" · "Which firmware your GP-200 runs. Nothing is sent to the pedal." · chip.
- Body: one card, no section label (the window has one group). "Installed firmware" as a two-option control in the
  `.tabs` style: grid of 2 equal columns, border 1 px `Line2`, radius 8, height 32, 11.5/600 `Text2`; selected =
  `Surface3`, `Text`, 700, 2 px `Text` line at the bottom. Options "Stock" and "Custom (MX42)". One hint line under
  it: "Restart the editor after changing the profile."
- Footer: right "Save profile" (amber, disabled until the selection differs from the saved one).
- Status default: "Nothing is sent to the pedal."
- Size 520×270, `CanResize = false`.

| # | Sev | Difference | Change |
|---|---|---|---|
| P1 | MUST | Title "Device profile" | "Profile" (`ProfileAreaWindow.cs:27`). |
| P2 | MUST | "Pedal state: Not connected" repeats the chip 150 pt above it | Delete `ProfileState`. |
| P3 | MUST | Status bar is empty and 29 pt tall | K2.1, K2.4. |
| P4 | MUST | The select is 320 wide in a 498 wide card, for two options | Two-option control, full width. |
| P5 | MUST | "Save profile" is inside the card and always amber | Footer; disabled until there is a change. |
| P6 | MUST | Label "PROFILE" over the only card of a window titled "…profile" | Remove the section label. |
| P7 | MUST | 90 pt of void under the card | 520×270. |

### 2.9 Settings (`Settings/SettingsAreaWindow.cs`, `Settings/AreaControls.cs`, `v-settings.png`)

Composition (navigation pane + detail, like library + editor):

- Header: Settings icon · "Settings" · "Global settings of the GP-200. Every change is confirmed and verified." ·
  chip · "Read GP-200" (plain, read icon).
- Body `FullBleed`, grid `200,*`:
  - Navigation pane: `Surface1`, right border 1 px `Line`, padding `0,8`. Rows per K6.1 (height 30, 12.5/600,
    `Text2`; current = `Surface3` + 3 px `Accent` left border + `Text`). All device groups are always listed:
    General, EXP / Footswitch, Global EQ, MIDI, Rhythms. Then a 1 px `Line` rule (margin `12,6`), then "Language".
  - Detail, padding 16 (`ScrollBody` rules):
    - Device group, not read: `AreaKit.Empty` (Settings icon, "Settings not read", "Read the GP-200 to see and
      change this group.", amber "Read GP-200").
    - Device group, read *(code)*: sections with cap + card; inside the card, rows of height 32 separated by 1 px
      `Line`: label left (12.5 `Text2`), control right-aligned (select 200, number field 88 with its range as
      11 `Text3` on its left).
    - Language: one card, one row "Editor language" with a select (180).
- Size 900×640 unchanged.

| # | Sev | Difference | Change |
|---|---|---|---|
| G1 | MUST | Window "Settings" → tab "Settings" → section "SETTINGS" → one sentence | Always list the real groups; the placeholder tab disappears. |
| G2 | MUST | Tabs are underlined rows (1 px `Line2` under each) with a white 2 px pipe, floating in the padded body | Navigation pane as described. In the `TabItem` style (`SettingsAreaWindow.cs` ~63-82): remove the bottom border, `MinWidth` 190 → stretch to the 200 pane, `MinHeight` 32 → `Height` 30, pipe → 3 px `Accent` left border spanning the row. |
| G3 | MUST | Amber "Read GP-200" in the header | Plain with icon (K1.10); amber in the empty state. |
| G4 | MUST | One-line card at the top, void below | `AreaKit.Empty`, centred in the detail area. |
| G5 | MUST | "Language" (an editor preference) is listed with the same weight as the pedal groups | After the rule, last. |
| G6 | MUST *(code)* | Rows: label 180 + control 220 left-aligned, no separators, `DockPanel` margin `0,2` | Rows as described: control right-aligned, 1 px separators, height 32. Change `AreaControls.Row`, `Combo`, `Number`. |
| G7 | MUST *(code)* | `AreaControls.Action` sets `HorizontalAlignment = Left` | Remove it (K5.2). |
| G8 | NICE | Subtitle uses a semicolon | Two sentences, as above. |

---

## 3. Ordered checklist

Kit first. Do not start a window before step 14.

1. K1.1, K1.5, K1.6: header 56; title 19/22/700/.1; subtitle `Text2`.
2. K1.2: chip before header buttons.
3. K1.8, K1.9: `SetConnection(bool)` with the two fixed texts and the live style; delete per-window chip strings.
4. K2.1-K2.4: status bar 24, no wrap, `Text2`, `SetStatus(text, error)`; delete per-window status colours.
5. K5.1-K5.5: button height 30, centred content, primary weight 600, disabled style. Run the K5.3 pixel check.
6. K5.6-K5.8: solid `.danger`, `.danger-text`, `.small`, `IconButton`.
7. K4.1-K4.4: disabled fields, field height 30, placeholder colour, focus adorner.
8. K4.5-K4.7: `Field` with note; `Toggle`; 16 px checkbox.
9. K3.1-K3.4: section label; `Stack` (16); `ScrollBody`; `TablePanel`.
10. K6.1-K6.5: list rows, `TableHeader`, empty rows, `AreaKit.Empty`.
11. K7: footer bar.
12. K8: `AreaKit.Icon` and the icon data; K1.4 header icon; K1.10 header buttons plain with icon.
13. K1.3: traffic lights, same solution as the main window. Screenshot to confirm.
14. Re-capture the 9 windows. Everything below assumes steps 1-13 are visible.
15. Drums: D1 (check it is fixed by step 7), D2-D10.
16. SnapTone: S1-S11.
17. Firmware: U1-U10.
18. FX Lab: F1-F9.
19. IR: I1-I8.
20. Settings: G1-G7.
21. Footswitch: W1-W7.
22. NAM: N1-N5, N7.
23. Profile: P1-P7.
24. NICE items: K3.5, K4.8, K4.9 (if not done in step 15), K5.9, K6.6, K6.7, N6, I9, S12, F10, D11, U11, G8.
25. Capture all 9 windows offline and connected. Check per window: one amber button at most; no red or amber status
    text without an error; no cut subtitle; no card edge under a scrollbar; no nested frames; no grey disabled field;
    every icon 20 (area) or 14 (button).
