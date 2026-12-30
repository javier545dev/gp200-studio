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
| T1 | S1-S5 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-30, with a screenshot of Ajustes → Agentes): "el icono de ajustes esta de mas y repetido con el del aside, la parte de gp200 conectado esta doble, deeberia quedar solo el de la barra principal. el leer de gp200 es redudante, deberia ser recargar unicamente con su icono. el aside tiene secciones con su label hace falta darle mas espacio porque queda muy pegado a su contenido"
