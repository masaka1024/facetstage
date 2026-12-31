using System.Globalization;
using System.Text;
using FacetStage.Tests.Sm3;

/// Draws the rules of tests\FacetStage.Tests\Sm3 on Microsoft's Direct3D 9 and writes the results the tests expect.
static class Rules
{
    const int Rgba32F = 116;
    // Everything a pass of the rules does not set itself: cull none, no blending, all channels.
    static readonly uint[] States = [7, 0, 8, 3, 14, 0, 15, 0, 22, 1, 23, 4, 27, 0, 52, 0, 168, 15, 174, 0, 194, 0, 195, 0, 175, 0];

    public static void Write(string folder)
    {
        string rules = Path.Combine(folder, "Rules.fx"), assembly = Path.Combine(folder, "RulesAsm.fx");
        Save(folder, "Rules", "What Rules.fx gives on Direct3D 9, compiled by D3DX9", Techniques(File.ReadAllText(rules)).Select(t => (t.Item1, rules, t.Item1, t.Item2)));
        // The other compiler writes other instructions for some, such as rcp for the product of two rsq.
        var other = Path.Combine(Program.Out, "rules47.fxo"); var code = FacetStage.Fx.EffectCompiler.Find("d3dcompiler_47.dll").Compile(File.ReadAllBytes(rules)); File.WriteAllBytes(other, code.Code ?? throw new Exception(code.Messages));
        Save(folder, "Rules47", "What Rules.fx gives on Direct3D 9, compiled by d3dcompiler_47.dll", Techniques(File.ReadAllText(rules)).Select(t => (t.Item1, other, t.Item1, t.Item2)));
        Save(folder, "RulesAsm", "What RulesAsm.fx gives on Direct3D 9", Techniques(File.ReadAllText(assembly)).Select(t => (t.Item1, assembly, t.Item1, t.Item2)));
        Save(folder, "RulesCpu", "What the operations and changes of RuleInputs.cs give in D3DX9", RuleInputs.Operations.Select(o => o.Name).Concat(RuleInputs.Changes.Select(x => x.Name)).Select(name =>
        {
            var file = Path.Combine(Program.Out, "cpu" + name + ".fxo"); File.WriteAllBytes(file, RuleInputs.CpuRule(name, source => FacetStage.Fx.EffectCompiler.Default.Compile(Encoding.UTF8.GetBytes(source)).Code)); return (name, file, "T", new[] { "P" });
        }));
    }

    static void Save(string folder, string name, string title, IEnumerable<(string Name, string File, string Technique, string[] Passes)> rules)
    {
        var failed = false; var text = new StringBuilder($"# {title}, written by \"tools\\parity rules\". One rule per line: its colours for all inputs.\n# {Program.Direct3D9.Split('\n')[^1].Trim()}\n");
        foreach (var rule in rules)
        {
            try { text.Append(rule.Name).Append(": ").AppendJoin(" | ", Draw(rule.File, rule.Technique, rule.Passes).Chunk(4).Select(p => string.Join(' ', p.Select(Show)))).Append('\n'); }
            catch (Exception e) { failed = true; Program.Log($"!! {rule.Name}: {e.Message}"); }
        }
        if (failed) { Program.Log($"!! {name}.txt is not written"); Environment.ExitCode = 1; return; }
        File.WriteAllText(Path.Combine(folder, name + ".txt"), text.ToString()); Program.Log($"{name}.txt written");
    }

    static string Show(float f) => float.IsNaN(f) ? "nan" : float.IsPositiveInfinity(f) ? "inf" : float.IsNegativeInfinity(f) ? "-inf" : f.ToString("R", CultureInfo.InvariantCulture);

    /// Names of the techniques and their passes, as the macros of the files make them.
    static IEnumerable<(string, string[])> Techniques(string source) =>
        System.Text.RegularExpressions.Regex.Matches(source, @"^(?:GPU|CPU|TECHNIQUE|VERTEX)\((\w+)|^technique (\w+)(?!\w*#)", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Select(n => (n, n == "Depth" ? new[] { "Write", "Test" } : ["P"]));

    static float[] Draw(string file, string technique, string[] passes)
    {
        var count = RuleInputs.Values.Length; var effect = Effect(file); var target = Dx9.Target(count, 1, Rgba32F); var depth = Dx9.Depth(count, 1); var texture = Dx9.Texture(new Tex(count, 1, Rgba32F, 1, RuleInputs.Texture));
        try
        {
            var parameters = Dx9.Params(effect); if (parameters.Any(p => p.Name == "In")) Dx9.SetTexture(effect, "In", texture);
            Dx9.Targets([target], depth, [0, 0, count, 1]); Dx9.Clear(7, 0, 1, 0);
            for (var i = 0; i < count; i++)
            {
                foreach (var (name, values) in RuleInputs.Parameters(i))
                {
                    if (parameters.FirstOrDefault(p => p.Name == name) is not { } p) continue;
                    if (p.Numeric) Dx9.Set(effect, p, values); else Dx9.SetRaw(effect, name, [.. values.Select((v, k) => k is 3 or 6 or 10 ? (int)v : BitConverter.SingleToInt32Bits(v))]); // Record: two int members and a bool
                }
                Dx9.Targets([target], depth, [i, 0, 1, 1]);
                foreach (var pass in passes) Dx9.Draw(effect, technique, pass, [.. States], RuleInputs.Quad, null, 0, 2, 5, null, null, null);
            }
            return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(Dx9.Read(target, count * 16)).ToArray();
        }
        finally { Dx9.Release(target); Dx9.Release(depth); Dx9.Release(texture); }
    }
    static readonly Dictionary<string, nint> Effects = [];
    static nint Effect(string file) => Effects.TryGetValue(file, out var e) ? e : Effects[file] = Dx9.Effect(file, 0x1000);
}
