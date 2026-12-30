# Studio: AI as a rail area, Settings menu grouped

GP200 Studio UI changes requested on 2026-12-30. Branch `feat/studio-ai-area` (stacked on `feat/gateway-create-scenes`).

## Specs

- **S1** (L1) "el boton de preset con Ai lo movemos a la barra vertical con un logo y nombre AI de modo que la ventana ya
  no es externa": the header button "Preset con IA" (`app/Studio/UI/EditorWindow.cs` ~l.480, opens `AiDraftWindow` as a
  separate window) is removed from the header; the main area rail (`BuildRail`, ~l.295-360) gets an item with an AI icon
  and the label "IA" (via `MacText.T`, English "AI"), and the AI draft UI opens inside the main window like the other
  areas, not as an external window. Behavior of the AI draft (providers, audio, refine, build, "open in editor") unchanged.
- **S2** (L2) "reordenamos ese menu para que esta completa esa seccion", clarified (L3) as "Agrupar con títulos": the
  Settings menu (`app/Studio/UI/Areas/Settings/`) shows titled sections instead of a bare separator: «Pedalera»
  (General, EXP / Footswitch externo, EQ global, MIDI, Lista MIDI, Ritmos) and «App» (Idioma, Agentes). Section titles
  are not selectable; translated through MacText (English "Pedal", "App").
- **S3** UI strings only through `MacText.T` with the Spanish -> English pair in the area catalog; tests updated.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1 S3 | gentle-ai-worker (EditorWindow rail + AI area) | in progress | |
| T2 | S2 S3 | gentle-ai-worker (Settings nav) | in progress | |

## Log

- **L1** (user): "tambien el boton de preset con Ai lo movemos a la barra vertical con un logo y nombre AI de modo que la ventana ya no es externa [Image#2] y reordenamos ese menu para que esta completa esa seccion"
- **L2** (image #2): Settings menu: General, EXP / Footswitch externo, EQ global, MIDI, Ritmos, Lista MIDI, separator, Idioma, Agentes (selected).
- **L3** (user choice): "Agrupar con títulos" = sections with titles: «Pedalera» (General, EXP, EQ, MIDI, Lista MIDI, Ritmos) and «App» (Idioma, Agentes).
