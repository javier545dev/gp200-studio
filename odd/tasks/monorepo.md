# One repository: GP200 Studio app, presets and tools in their own folders

## Specs

- **S1** (user, 2026-12-30): "editor-macos no esta siendo trackeado y tambien eso es lo que me referia deberiamos tener
  separado todo el app con su mcp, los presets y los test en la carpeta que corresponda para no mesclar cosas"; choice:
  "Un solo repositorio con carpetas claras".
- **S2** (user): "renombra el editor tambien ya que no es exclusivo de macos y llamarle editor es ambiguo"; choice:
  app name "GP200 Studio", folder `app/`.
- **S3** (user): root folder renamed to `~/Documents/gp200`.
- Layout: `app/` (GP200 Studio: UI, MCP gateway, core, upstream Goaltoday sources, all .NET tests, its odd/tasks),
  `presets/` (.prst and song specs), `tools/` (build/import/suggest and their JS tests), `docs/`, `research/`,
  `design/`, `fixtures/` (shared JS/C# contract). The editor history is kept (git subtree from its develop).

## Tasks

- T1 subtree `app/` + folder moves (presets/songs, tools/test) + paths in package.json/tests/docs.
- T2 rename inside app: Mac -> Studio project, binary "GP200 Studio", tests, docs, Keychain/support folder names
  (keep data folders compatible), AGENTS.md files.
- T3 rename root folder to ~/Documents/gp200, update ~/.pi/agent/mcp.json, archive the old nested editor repo.

## Log

- **L1** user quotes above (2026-12-30).
