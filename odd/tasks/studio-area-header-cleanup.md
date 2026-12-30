# Studio: area header cleanup and Settings menu spacing

Branch `feat/studio-ai-area`.

## Specs

- **S1** (L1) "el icono de ajustes esta de mas y repetido con el del aside": the icon left of the area title
  ("Ajustes" header) is removed; the rail already shows it. Applies to the shared area header component, so every
  area that uses it loses the duplicate icon consistently.
- **S2** (L1) "la parte de gp200 conectado esta doble, deeberia quedar solo el de la barra principal": area headers
  (Ajustes, and the Firmware sub-header inside Ajustes, and any other area header) no longer show a GP-200
  connection chip; the main header's connection control is the only one.
- **S3** (L1) "el leer de gp200 es redudante, deberia ser recargar unicamente con su icono": the "Leer GP-200" button
  becomes an icon-only reload button (refresh icon; tooltip and automation name "Recargar"), same action.
- **S4** (L1) "el aside tiene secciones con su label hace falta darle mas espacio porque queda muy pegado a su
  contenido": in the Settings menu, section titles («PEDALERA», «APP») get clear space below them before their
  items (and the sections keep their separation), consistent with the app's spacing scale.
- **S5** Strings via MacText.T; tests updated; screenshots regenerated.

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S5 | gentle-ai-worker | done | feat(studio) area header cleanup |

## Log

- **L1** (user, 2026-12-30, with a screenshot of Ajustes → Agentes): "el icono de ajustes esta de mas y repetido con el del aside, la parte de gp200 conectado esta doble, deeberia quedar solo el de la barra principal. el leer de gp200 es redudante, deberia ser recargar unicamente con su icono. el aside tiene secciones con su label hace falta darle mas espacio porque queda muy pegado a su contenido"
- **L2** (T1 worker, 2026-12-30, S1-S5, uncommitted): `AreaView` header is now `12,*,Auto` (title block, header buttons):
  no area icon (the constructor's icon argument is ignored; callers under `UI/Areas` and `Updates` no longer pass it,
  `Ai/AiDraftWindow` still does) and no connection chip (`AreaChip`, `SetConnection`/`SetChip` and every call removed,
  including the Firmware sub-header embedded in Ajustes). New `AreaKit.ReloadButton(name)` / `RelabelReload`:
  icon-only (14 px `ReadIcon`), tooltip and automation name `MacText.T("Recargar")` (EN "Reload"; pair in
  `MacText.Kit.cs`), used by Ajustes (`ReadSettings`, relabelled on language change) and Footswitch
  (`ReadFootswitch`); same click handlers. The empty-state «Leer GP-200» buttons and the other areas' own read
  buttons («Leer banco», «Leer slots», «Actualizar») are unchanged. Settings section titles: Height 36, Padding
  12,12,12,8 (was Height 28, padding 12,8,12,0): 8 px below the caption before the items, 12 above.
  - RED (before the code change, `dotnet test Studio.Tests --filter` over the 9 touched test classes): 26 failed /
    124 passed (150), e.g. `AreaKitTests.The_header_is_56_high_with_no_area_icon_…`,
    `The_area_header_has_no_connection_chip_…`, `SettingsAreaTests.The_header_has_no_icon_or_chip_and_a_reload_…`
    (es/en), `Section_titles_leave_space_below_before_their_items`, `FootswitchAreaTests.The_header_reload_is_icon_only_…`.
  - GREEN: `dotnet build Studio` exit 0, 0 errors; `dotnet test Studio.Tests` 572 passed / 2 failed (574): the two
    failures are `FirmwareWindowTests.The_assistant_uses_the_area_window_chrome` and
    `Firmware_is_a_versions_card_and_one_list_of_four_steps`, which still pin `AreaChip`/`AreaIcon`
    (`FirmwareWindowTests.cs` lines 159, 172-173) and were outside T1's allowed edit surfaces; they need the same
    three-line update as the other area tests. Screenshots not regenerated (parent).
