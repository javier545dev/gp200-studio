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

## Tasks

| ID | Specs | Route | Status | Commit |
|---|---|---|---|---|
| T1 | S1-S4 | gentle-ai-worker | in progress | |

## Log

- **L1** (user, 2026-12-31): "como hacemos para agregar las imagenes que tiene la app oficial para cada modulo de efecto ampl cab y todo lo demas y de esa forma lo podemos poner como background en cada modulo segun su tipo"
- **L2** (user choice): "Sí: fondos en cadena, inspector y selector" (with the own-images folder option). Evidence: the
  repo images are project-created AI artwork, not Valeton's (upstream README "The source includes AI images in order to
  not distribute all original images"; docs/LIMITATIONS.md: original manufacturer illustrations omitted). Official
  Valeton images are never committed (copyright); the own-folder option covers them locally.
