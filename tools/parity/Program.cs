using FacetStage.Render;
using FacetStage.Fx;

/// Usage: FacetStage.Parity <mode> [groups] with the modes
///   recorded, synthetic, nosky, real-nosky, probe, hostile: draw on both sides and compare; faults: with deliberate errors
///   time: GPU time of each pass; cover: compiles all of ray-mmd; hdr: .hdr files; rules: writes the expected results of tests\FacetStage.Tests\Sm3
///   flow [count] [seed]: like random, but branches and loops whose conditions come back, with ordinary numbers
///   asm [count] [seed]: like flow, but in assembler, with predicates and the instructions the compiler does not write
///   guards [count] [seed]: like random, but only zeros that meet something infinite, both on all kinds of ways
///   index [count] [seed]: like random, but arrays read by parameters, through tables and by numbers beyond them, on the CPU
///   random [count] [seed]: small shaders made at random, each with finite, cancelling, huge, infinite and NaN inputs
///   PARITY_REFERENCE=1: random, guards, flow and asm against the reference rasterizer instead of the driver of Direct3D 9
///   AMD's driver keeps its shader cache by program name and loads all of it: after many random shaders each start needs over 1 GB.
///   A copy of the .exe with another name, beside this one, starts with an empty one.
///   The exit code is 0 only when nothing is over the limits but what the class Allowance names.
///   data: writes what the parity tests read into testdata\parity\cases
/// Environment: PARITY_DLL (43 or 47) picks the effect compiler, PARITY_OUT the folder for the results.
static class Program
{
    public static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..")); // tools\\parity
    public static string Out = Path.Combine(Root, "out");
    public static string Direct3D9 = "";
    static StreamWriter _log;
    public static void Log(string s) { Console.WriteLine(s); _log?.WriteLine(s); _log?.Flush(); }
    static readonly List<string> Table = [];

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var mode = args.Length > 0 ? args[0] : "all"; var filter = args.Length > 1 && args[1] != "-" ? args[1] : "";
        if (mode == "compile") return Runner.Compiler.Compile(File.ReadAllBytes(filter)).Code is null ? 1 : 0; // for RandomShaders
        if (Environment.GetEnvironmentVariable("PARITY_OUT") is { } o) Out = o;
        Directory.CreateDirectory(Out); _log = new StreamWriter(Path.Combine(Out, $"log-{mode}{Runner.Safe(filter)}.txt"));
        Direct3D9 = Dx9.Init(); Log(Direct3D9);
        Log("effect compiler of our side: " + Runner.Compiler.Version);
        var wrong = 0; var read = 0;
        if (mode == "hdr") foreach (var file in Directory.GetFiles(Cases.Ray, "*.hdr", SearchOption.AllDirectories))
        {
            try
            {
                read++; var a = Dx9.LoadFile(file); var b = FacetStage.Formats.ImageLoader.LoadHdr(file); var n = 0; double rel = 0; int at = 0;
                if (a.Format != 116) { Log($"{Path.GetFileName(file)}: D3DX format {a.Format}"); wrong++; continue; }
                for (var i = 0; i < b.Rgba.Length && i < a.Rgba.Length; i++) { if (a.Rgba[i] == b.Rgba[i]) continue; n++; var r = Math.Abs(a.Rgba[i] - b.Rgba[i]) / Math.Max(1e-9, Math.Abs(a.Rgba[i])); if (r > rel && a.Rgba[i] > 1e-3) { rel = r; at = i; } }
                if (n > 0 || a.Rgba.Length != b.Rgba.Length || (a.W, a.H) != (b.Width, b.Height)) wrong++;
                var formula = 0; for (var i = 0; i < b.Rgba.Length; i += 4) { var m = Math.Max(b.Rgba[i], Math.Max(b.Rgba[i + 1], b.Rgba[i + 2])); var step = m > 0 ? MathF.ScaleB(1, MathF.ILogB(m) - 7) : 0; for (var k = 0; k < 3; k++) if (a.Rgba[i + k] == b.Rgba[i + k] + step / 2) formula++; }
                Log($"   D3DX = ours + half a mantissa step in {formula} of {b.Rgba.Length / 4 * 3} numbers");
                Log($"{Path.GetRelativePath(Cases.Ray, file)}: {a.W}x{a.H} levels {a.Levels}, ours {b.Width}x{b.Height}: {n} of {b.Rgba.Length} numbers differ, worst relative {rel:G4}; there D3DX {a.Rgba[at]:R} ours {b.Rgba[at]:R}; first texel D3DX {string.Join(' ', a.Rgba[..4])} ours {string.Join(' ', b.Rgba[..4])}");
            }
            catch (Exception e) { Log(Path.GetFileName(file) + ": " + e.Message); wrong++; }
        }
        if (mode == "hdr") { Log($"{wrong} of {read} files differ"); return wrong > 0 || read == 0 ? 1 : 0; }
        if (mode == "cover") return Cover.Run();
        if (mode == "rules") { Rules.Write(Path.Combine(Cases.Repository, "tests", "FacetStage.Tests", "Sm3")); return Environment.ExitCode; }
        if (mode is "random" or "guards" or "flow" or "asm" or "index") { using var device = Gpu.Create(true, args.Contains("warp")); return RandomShaders.Run(device, args.Length > 1 ? int.Parse(args[1]) : 400, args.Length > 2 ? int.Parse(args[2]) : 1, mode); }
        using var gpu = Gpu.Create(mode != "time"); Log($"DX12 adapter: {gpu.AdapterName}, debug layer {(gpu.DebugActive ? "on" : "off")}");
        foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules) if (m.ModuleName.StartsWith("d3d", StringComparison.OrdinalIgnoreCase)) Log("   loaded: " + m.FileName);
        if (mode == "data") { Suite.Data(gpu); return 0; }
        var cases = new Cases(mode == "real-nosky" ? "scene2_nosky" : "scene2"); var failed = 0; var unexpected = new List<string>();
        void Do(string group, Func<Case> make)
        {
            if (filter != "" && !group.Split(' ').Any(g => filter.Split(',').Contains(g))) return;
            // The pictures of the case before: what Direct3D allocates does not make .NET look for garbage.
            GC.Collect(); GC.WaitForPendingFinalizers();
            try { var c = make(); if (mode == "time") { Runner.Time(gpu, c); return; } var r = Runner.Run(gpu, c, cases.Recording); unexpected.AddRange(Allowance.Unexpected(mode, c.Name, r)); Table.Add($"{(r.Problems.Count > 0 ? "!!" : "  ")} {(r.Results.All(x => x.Same) ? "same" : "DIFF")} {c.Name}: {string.Join(" | ", r.Results.Select(x => $"over {x.Over}, max {x.Max.Max():G3}"))}"); if (!r.Results.All(x => x.Same)) failed++; }
            catch (Exception e) { Log($"!! {group}: {e}"); Table.Add("ERROR " + group + " " + e.Message); failed++; unexpected.Add($"{group}: {e.Message}"); }
        }
        var suite = new Suite(cases, Do);
        if (mode is "all" or "recorded") suite.Recorded();
        if (mode is "real-nosky") suite.RealNoSky();
        if (mode is "all" or "synthetic") suite.Synthetic();
        if (mode is "all" or "nosky") suite.NoSky();
        if (mode is "hostile") suite.Hostile();
        if (mode is "probe") foreach (var op in new[] { "Unbound", "Sin", "Noise", "FracMul", "Pow", "RcpLog", "ZeroInf", "MinMax", "Normalize", "NormalizeZero", "Lerp", "ZeroInfAdd", "NormalizeZeroAdd", "PowNegAdd", "PowLiteral", "Arith", "Compare", "MoreExp", "Reciprocal", "WholeNumbers", "Select", "LoopCount", "LoopBreak", "Grad", "PsArray", "VsArray", "MaxOp" }) { var name = op; Do("probe " + op, () => cases.Probe(name)); }
        if (mode is "time") { suite.Recorded(); suite.Synthetic(); }
        if (mode is "faults") suite.Faults();
        Log("\n==== SUMMARY"); foreach (var t in Table) Log(t); Log($"{failed} of {Table.Count} differ");
        if (mode == "time") return unexpected.Count == 0 ? 0 : 1;
        if (Table.Count == 0) unexpected.Add($"nothing was compared: no such mode or group ({mode} {filter})");
        foreach (var t in unexpected) Log("UNEXPECTED " + t);
        Log(unexpected.Count == 0 ? "as expected" : $"{unexpected.Count} unexpected"); return unexpected.Count == 0 ? 0 : 1;
    }
}
