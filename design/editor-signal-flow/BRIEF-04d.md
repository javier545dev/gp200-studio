# Brief 04d: compact parameter area, more room for the chain

Edit ONLY `04-signal-flow-pro.html` (plus a short "Cuarta pasada" section appended to `REPORT-04.md`, in Spanish). Everything in BRIEF-04.md, 04b and 04c still holds (keep the full-height collapsible library from 04c).

User request (Spanish, verbatim): "creo que la parte inferior donde estan los parametros de configuracion podrian hacerse mas compacto para que quepa de forma mas comoda la cadena de presets siendo unico o doble"

Goal: the signal flow gets the vertical space it needs in BOTH routing states, single serial chain and the Dual Chain example (common row + lane A above + lane B below + the mix box), without cramming, at 1440x900; and it stays readable at 1080x760.

1. Make the lower area (block inspector: title, model chips, parameters, "este bloque en cada escena"; plus the scene diff table and routing panel) clearly more compact. Ideas to evaluate, pick what works:
   - smaller knobs (e.g. ~52-60 px) in a single row with label and value inline; switches as compact toggles in the same row;
   - model chips in one scrollable row or a single select with the current model;
   - "este bloque en cada escena" as one compact strip of small pills (BASE A B C D…) instead of tall cards;
   - scene diff table and routing summary as tabs in one side panel instead of two stacked panels, or collapsible;
   - tighter vertical spacing scale in the lower area only (keep tap targets at least 32 px high).
2. The flow area height adapts to the routing: single chain uses less height, the Dual Chain example uses more; the inspector takes the rest. Optionally let the user drag a splitter between flow and inspector (keyboard accessible), remembered in the session.
3. Nothing important hidden: every parameter of the selected block remains reachable without horizontal scrolling at 1440 wide; at 1080 a single horizontal scroll row for knobs is acceptable.

Verify: render both routing states at 1440x900 (single = default, dual = use the state switcher via a URL hash read by the script, e.g. `#routing=dual`) and the dual state at 1080x760, to /tmp/gp200-shots/04d-single.png, 04d-dual.png, 04d-dual-small.png. Read the PNGs and check: no overlaps or clipping, all three Dual Chain rows and the mix box fully visible, lower area readable. Re-render until clean; syntax-check the script.

## Added request (Spanish, verbatim)
"y en dicha seccion de cadena de preset ponerle un boton de zoom in / out o - / + tambien teniendo en ceunta que debe ser posible hacer drag and drop para cambiar la cadena de efectos de esa forma"

4. Zoom for the signal-flow area: "−" / "+" buttons plus a "ajustar" (fit to width) button and the current zoom % (e.g. 60-150 %), with accessible names; also Cmd/Ctrl + and − and Cmd/Ctrl 0 while the flow has focus, and Cmd/Ctrl + wheel / trackpad pinch. At low zoom the block tiles simplify (hide the parameter summary under each tile) so the full Dual Chain fits; at high zoom the flow scrolls horizontally. The zoom level is kept per session.
5. Drag and drop to change the chain, consistent with the real routing model:
   - drag a block to a new position in the chain (insertion indicator between blocks; the cable redraws to show the new order on drop);
   - with Dual Chain, drag a block between the common group (IN / OUT) and lane A or lane B (drop zones highlighted per lane);
   - drag the SEND and RETURN handles of the FX loop to new positions between blocks;
   - invalid drops show why (e.g. RETURN before SEND in the same group) and snap back;
   - keyboard alternative: select a block and move it with a shortcut (e.g. Alt+←/→, and Alt+↑/↓ to change lane), announced to screen readers via an aria-live region;
   - drag works at any zoom level.
   Show one frozen "dragging" moment through the prototype state switcher (e.g. "Arrastrando bloque") so the render captures the insertion indicator.

Extra verification: also render `#routing=dual&zoom=60` and the "Arrastrando bloque" state to /tmp/gp200-shots/04d-zoom.png and 04d-drag.png and check them the same way.
