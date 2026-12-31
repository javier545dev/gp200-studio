using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Gp200.Studio.Tests")]
// odd/tasks/agent-gateway.md S1: the gateway reuses the editor's UI-free device code (lock, detection, bank, backup).
[assembly: InternalsVisibleTo("Gp200.Gateway")]
// Offscreen screenshot generator for the docs (app/tools/Screenshots).
[assembly: InternalsVisibleTo("Gp200.Screenshots")]
[assembly: InternalsVisibleTo("Gp200.Gateway.Tests")]
