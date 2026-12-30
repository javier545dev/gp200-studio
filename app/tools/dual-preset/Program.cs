using System.Reflection;
using Gp200.Replica;

// Builds a Dual Chain demo preset from an existing one with the editor's own Core code
// (never by editing bytes). ChainRouting and DeviceSession are internal to Gp200.Core and only
// visible to "GP200 Studio" and Gp200.Core.Tests, so this tool reaches them through reflection
// instead of changing Core's InternalsVisibleTo list.
// Usage: dotnet run --project tools/dual-preset -- <source.prst> <output.prst> [name]
if (args.Length is < 2 or > 3) { Console.Error.WriteLine("usage: dual-preset <source.prst> <output.prst> [name]"); return 2; }
var name = args.Length == 3 ? args[2] : "Dual Demo";

var core = typeof(PresetDocument).Assembly;
Type T(string type) => core.GetType("Gp200.Replica." + type, throwOnError: true)!;
const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
object? Call(Type type, object? target, string method, params object[] values) =>
    type.GetMethod(method, Any, values.Select(v => v.GetType()).ToArray())!.Invoke(target, values);

// Dual Chain routing lives behind the MX42 profile; run in an owned MX42 session so the
// user's saved device profile does not decide the result.
var sessionType = T("DeviceSession");
var session = Activator.CreateInstance(sessionType, nonPublic: true)!;
var catalog = (Catalog)sessionType.GetProperty("Catalog", Any)!.GetValue(session)!;
if (!catalog.IsMx42) Call(typeof(Catalog), catalog, "ApplyMx42");
using var scope = (IDisposable)Call(sessionType, session, "Enter")!;

var routing = T("ChainRouting");
var preset = new PresetDocument(File.ReadAllBytes(args[0]));
preset.SetGeneral(name, preset.Volume, preset.Tempo);

// Split: shared input PRE WAH DST NR -> A: AMP CAB | B: MOD DLY (a second, modulated voice)
// -> shared output EQ RVB VOL. Module ids follow PresetDocument.Modules.
byte[] input = [0, 1, 2, 4], branchA = [3, 5], branchB = [7, 8], output = [6, 9, 10];
preset.SetChain([.. input, .. branchA, .. branchB, .. output]);
int start = input.Length, split = start + branchA.Length, end = split + branchB.Length;
new Mx42ChainConfig(start, split, end, 0, false, 50).Write(preset);
Call(routing, null, "SetEnabled", preset, true, split, 0);
Call(routing, null, "SetBlend", preset, 50f);

var groups = (byte[][])Call(routing, null, "Groups", preset)!;
string Names(byte[] g) => string.Join(" ", g.Select(m => PresetDocument.Modules[m] + (preset.GetEffect(m).Enabled ? "" : "(off)")));
bool enabled = (bool)Call(routing, null, "Enabled", (int)preset.FxLoopMode)!;
Console.WriteLine($"name={preset.Name} enabled={enabled} blend={Call(routing, null, "Blend", preset)}");
Console.WriteLine($"in: {Names(groups[0])} | A: {Names(groups[1])} | B: {Names(groups[2])} | out: {Names(groups[3])}");
if (!enabled || groups[1].Length == 0 || groups[2].Length == 0) { Console.Error.WriteLine("Dual Chain did not validate."); return 1; }

var bytes = preset.ToBytes();
var check = new PresetDocument(bytes);
if (check.Name != name || check.FxLoopMode != preset.FxLoopMode) { Console.Error.WriteLine("Round trip differs."); return 1; }
File.WriteAllBytes(args[1], bytes);
Console.WriteLine($"wrote {args[1]} ({bytes.Length} B)");
return 0;
