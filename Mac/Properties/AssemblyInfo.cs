using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Gp200.Mac.Tests")]
// odd/tasks/agent-gateway.md S1: the gateway reuses the editor's UI-free device code (lock, detection, bank, backup).
[assembly: InternalsVisibleTo("Gp200.Gateway")]
[assembly: InternalsVisibleTo("Gp200.Gateway.Tests")]
