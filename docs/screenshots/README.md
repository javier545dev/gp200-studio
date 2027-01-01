# GP200 Studio screenshots

Rendered offscreen (1440x900, Spanish UI, `01-Chocolate.prst` loaded, no pedal, no MIDI). Regenerate after UI changes:

```sh
cd app && dotnet run --project tools/Screenshots -- ../docs/screenshots
```

## Editor

Editor: preset header, scene bar (BASE, A-H), signal chain (each block with its model's picture) and the selected block's parameters.

![area-editor](area-editor.png)

## Editor in a short window

Same editor at 1440x700: the rail moves the areas that do not fit into the "…" (Más) button, which opens the themed menu.
Right-click on a rail item pins or moves it; "Personalizar barra…" opens the order panel.

![area-editor-compacto](area-editor-compacto.png)

## NAM

NAM: native Neural Amp Modeler slots.

![area-nam](area-nam.png)

## IR

IR: cabinet impulse response slots.

![area-ir](area-ir.png)

## SnapTone slots

SnapTone slots.

![area-snaptone](area-snaptone.png)

## FX Lab

FX Lab: Custom firmware effect packages.

![area-fx-lab](area-fx-lab.png)

## Footswitch assignments

Footswitch assignments.

![area-footswitch](area-footswitch.png)

## Drums (Batería)

Drums (Batería): patterns and audition.

![area-bateria](area-bateria.png)

## Effects (Efectos)

Effects (Efectos): effect catalog of the detected firmware.

![area-efectos](area-efectos.png)

## AI (IA)

AI (IA): AI draft of a song preset, inside the main window.

![area-ia](area-ia.png)

## Profile (Perfil)

Profile (Perfil): device profile.

![area-perfil](area-perfil.png)

## General

Settings → Pedalera → General.

![settings-general](settings-general.png)

## EXP / external footswitch

Settings → Pedalera → EXP / external footswitch.

![settings-exp-footswitch-externo](settings-exp-footswitch-externo.png)

## Global EQ

Settings → Pedalera → Global EQ.

![settings-eq-global](settings-eq-global.png)

## MIDI

Settings → Pedalera → MIDI.

![settings-midi](settings-midi.png)

## MIDI list

Settings → Pedalera → MIDI list.

![settings-lista-midi](settings-lista-midi.png)

## Rhythms

Settings → Pedalera → Rhythms.

![settings-ritmos](settings-ritmos.png)

## Firmware

Settings → Pedalera → Firmware: install guide (the app never writes firmware).

![settings-firmware](settings-firmware.png)

## Language

Settings → App → Language.

![settings-idioma](settings-idioma.png)

## Agents

Settings → App → Agents: agent mode grant for the MCP gateway.

![settings-agentes](settings-agentes.png)

## Images

Settings → App → Images: the own images folder (Choose / Remove). Pictures there take priority over the ones the app ships; the folder is only
referenced by path. The signal-chain blocks, the inspector header and the effect lists in the captures above show the shipped per-model pictures
under a dark gradient.

![settings-imagenes](settings-imagenes.png)
