# Brief 04c: full-height, collapsible preset library

Edit ONLY `04-signal-flow-pro.html` (plus a short "Tercera pasada" section appended to `REPORT-04.md`, in Spanish). Everything in BRIEF-04.md and BRIEF-04b.md still holds.

User request (Spanish, verbatim): "la lista de presets que quede ocupando todo el alto y que podamos ocultarlo y mostrarlo con un boton"

1. The preset library (with its "En la GP-200 / En este Mac" tabs, Respaldo, search, banks, menus) becomes a full-height column: from just under the top header to the status bar, next to the left icon rail, instead of sitting only below the signal flow. The signal flow, the block inspector and the scene/routing panels take the remaining width to its right.
2. Add a button to hide/show it (for example in the header next to the preset name, and/or a collapse handle on the library edge), with an accessible name, `aria-expanded` and `aria-controls`, keyboard operable, and a visible state. When hidden, the flow and inspector widen to use the space; when shown again, the previous scroll position is kept. Respect prefers-reduced-motion for the transition.
3. At 1080x760 the library starts hidden and opens over the content (overlay) with the same button; it closes with Escape and with the button.
4. Keep every state of the prototype state switcher working with the library both shown and hidden.

Verify: render at 1440x900 (library shown), and with the library hidden (add a temporary URL hash like `#library=hidden` read by the script so the headless render can show that state), and at 1080x760, to /tmp/gp200-shots/04c.png, 04c-hidden.png and 04c-small.png. Read the PNGs, fix overlaps, clipping or empty zones, re-render until clean, and syntax-check the script.
