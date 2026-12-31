using System.Numerics;
using System.Text;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;

sealed class DrawCall { public Dictionary<string, float[]> Values = []; public int Start, Primitives; }

/// One pass with everything it needs. Both sides are fed from this object only.
sealed class Case
{
    public string Name, Fx, Tech, Pass;
    public float[] Vertices; public ushort[] Indices; public int Topology = 4;
    public List<DrawCall> Draws = [];
    public Dictionary<string, Tex> Textures = [];
    public Dictionary<string, double> States = [];
    public (int W, int H, int F)[] Targets; public bool Depth; public uint Clear; public byte[][] Initial;
    public int[] Viewport;
    public Case StencilFirst;                       // drawn before into the same depth buffer
    public int RecordedEvent = -1;                  // registers and shaders to compare with
    public (Tex Tex, string File)[] Recorded = [];  // MMD's result of the same draws
    public string RecordedNote = "";
    public bool MaskRecorded;                       // compare with MMD only where this draw covers
    public string Dx12Fx;                           // fault injection: another source for the DX12 side
    public float Dx12ShiftX;                        // fault injection: moves DX12's vertices
    public string Dx12Constant;                     // fault injection: this constant 1 % larger
}

static partial class Runner
{
    public static readonly Dictionary<string, uint> StateIds = new()
    {
        ["ZENABLE"] = 7, ["FILLMODE"] = 8, ["ZWRITEENABLE"] = 14, ["ALPHATESTENABLE"] = 15, ["SRCBLEND"] = 19, ["DESTBLEND"] = 20, ["CULLMODE"] = 22, ["ZFUNC"] = 23, ["ALPHAREF"] = 24, ["ALPHAFUNC"] = 25,
        ["ALPHABLENDENABLE"] = 27, ["STENCILENABLE"] = 52, ["STENCILFAIL"] = 53, ["STENCILZFAIL"] = 54, ["STENCILPASS"] = 55, ["STENCILFUNC"] = 56, ["STENCILREF"] = 57, ["STENCILMASK"] = 58, ["STENCILWRITEMASK"] = 59,
        ["COLORWRITEENABLE"] = 168, ["BLENDOP"] = 171, ["SCISSORTESTENABLE"] = 174, ["SLOPESCALEDEPTHBIAS"] = 175, ["TWOSIDEDSTENCILMODE"] = 185, ["CCW_STENCILFAIL"] = 186, ["CCW_STENCILZFAIL"] = 187, ["CCW_STENCILPASS"] = 188, ["CCW_STENCILFUNC"] = 189,
        ["COLORWRITEENABLE1"] = 190, ["COLORWRITEENABLE2"] = 191, ["COLORWRITEENABLE3"] = 192, ["SRGBWRITEENABLE"] = 194, ["DEPTHBIAS"] = 195, ["SEPARATEALPHABLENDENABLE"] = 206, ["SRCBLENDALPHA"] = 207, ["DESTBLENDALPHA"] = 208, ["BLENDOPALPHA"] = 209,
    };
    static uint StateBits(string name, double v) => name is "DEPTHBIAS" or "SLOPESCALEDEPTHBIAS" ? BitConverter.SingleToUInt32Bits((float)v) : (uint)(long)v;
    static double StateValue(string name, uint v) => name is "DEPTHBIAS" or "SLOPESCALEDEPTHBIAS" ? BitConverter.UInt32BitsToSingle(v) : (double)v;
    static uint[] StateArray(Dictionary<string, double> s) => [.. StateIds.SelectMany(p => new[] { p.Value, StateBits(p.Key, s[p.Key]) })];
    static Dictionary<string, double> FromArray(uint[] a) => StateIds.Select((p, i) => (p.Key, StateValue(p.Key, a[i * 2 + 1]))).ToDictionary(p => p.Key, p => p.Item2);
    static RenderStates ToStates(Dictionary<string, double> s) => new RenderStateBlock([.. s.Select(p => new RenderStateSetting(p.Key, p.Value))]).Apply(RenderStates.Default);
    /// Other legal values for everything, so that a state the pass sets cannot be right by accident.
    static Dictionary<string, double> Scrambled(Dictionary<string, double> s) => s.ToDictionary(p => p.Key, p => p.Key switch
    {
        "ZENABLE" or "ZWRITEENABLE" or "ALPHATESTENABLE" or "ALPHABLENDENABLE" or "STENCILENABLE" or "SCISSORTESTENABLE" or "TWOSIDEDSTENCILMODE" or "SRGBWRITEENABLE" or "SEPARATEALPHABLENDENABLE" => p.Value == 0 ? 1 : 0,
        "CULLMODE" => p.Value == 3 ? 1 : 3, "FILLMODE" => 3, "DEPTHBIAS" or "SLOPESCALEDEPTHBIAS" => p.Value + 0.5,
        "STENCILREF" or "STENCILMASK" or "STENCILWRITEMASK" or "ALPHAREF" => p.Value == 77 ? 78 : 77, "COLORWRITEENABLE" or "COLORWRITEENABLE1" or "COLORWRITEENABLE2" or "COLORWRITEENABLE3" => p.Value == 5 ? 15 : 5,
        _ => p.Value == 4 ? 3 : 4,
    });

    static readonly Dictionary<string, nint> Effects9 = [];
    static readonly Dictionary<string, FxEffect> Effects12 = [];
    static readonly Dictionary<nint, Dx9.Param[]> Params9 = [];
    public static readonly EffectCompiler Compiler = Environment.GetEnvironmentVariable("PARITY_DLL") == "47" ? EffectCompiler.Find("d3dcompiler_47.dll") : EffectCompiler.Default;
    public static nint Effect9(string path)
    {
        if (!Effects9.TryGetValue(path, out var e)) { var w = System.Diagnostics.Stopwatch.StartNew(); Effects9[path] = e = Dx9.Effect(path, 0x1000); Params9[e] = Dx9.Params(e); Program.Log($"    [D3DX9 compiled {Path.GetFileName(path)} in {w.Elapsed.TotalSeconds:F1} s]"); }
        return e;
    }
    public static FxEffect Effect12(string path) => Effects12.TryGetValue(path, out var e) ? e : Effects12[path] = FxEffect.Load(path);
    static readonly ShaderCache Cache = new(Path.Combine(Program.Out, "cache"));
    static readonly Dictionary<string, ShaderPair> Pairs = [];

    public static string Hash(byte[] code) { var h = 0xCBF29CE484222325UL; foreach (var b in code) h = (h ^ b) * 0x100000001B3; return h.ToString("x16"); }

    public sealed class Output { public byte[][] Targets9, Targets12; public Result[] Results; public List<string> Problems = []; }

    public static Output Run(Gpu gpu, Case c, Recording recording = null, bool save = true, bool quiet = false)
    {
        var output = new Output(); void Problem(string s) { if (!output.Problems.Contains(s)) output.Problems.Add(s); }
        var log = quiet ? _ => { } : (Action<string>)Program.Log;
        log($"## {c.Name}  ({Path.GetFileName(c.Fx)} / {c.Tech} / {c.Pass})");
        if (Environment.GetEnvironmentVariable("PARITY_RAY12") is { } other) c.Dx12Fx = c.Fx.Replace(Cases.Ray, other);
        var fx9 = Effect9(c.Fx); var fx12 = Effect12(c.Dx12Fx ?? c.Fx); var params9 = Params9[fx9];
        var pass = fx12.Techniques.Single(t => t.Name == c.Tech).Passes.Single(p => p.Name == c.Pass);
        var key = $"{c.Dx12Fx ?? c.Fx}|{c.Tech}|{c.Pass}";
        if (!Pairs.TryGetValue(key, out var pair)) Pairs[key] = pair = PassBridge.Compile(fx12, pass, Cache, Compiler);

        // The parameter lists of D3DX9 and of our parser.
        foreach (var p in params9.Where(p => p.Numeric))
        {
            var q = fx12.FindParam(p.Name);
            if (q is null) { if (!IsStatic(p)) Problem($"parameter {p.Name} is missing in FxEffect"); continue; }
            if (!q.Semantic.Equals(p.Semantic, StringComparison.OrdinalIgnoreCase) || q.Rows != p.Rows || q.Columns != p.Columns || q.Elements != p.Elements) Problem($"parameter {p.Name}: D3DX9 {p.Semantic} {p.Rows}x{p.Columns}[{p.Elements}], ours {q.Semantic} {q.Rows}x{q.Columns}[{q.Elements}]");
        }
        static bool IsStatic(Dx9.Param p) => false;

        // Shaders and samplers.
        var (vs9, vsSamplers) = Dx9.Shader(fx9, c.Tech, c.Pass, false); var (ps9, psSamplers) = Dx9.Shader(fx9, c.Tech, c.Pass, true);
        log($"   D3D9 shaders vs {Hash(vs9)} ({vs9.Length} bytes) ps {Hash(ps9)} ({ps9.Length} bytes)" + (c.RecordedEvent >= 0 ? $"; recorded in MMD: vs {recording.Events[c.RecordedEvent].GetProperty("vertexShader").GetString()} ps {recording.Events[c.RecordedEvent].GetProperty("pixelShader").GetString()}" : ""));
        File.WriteAllText(Path.Combine(Program.Out, Safe(c.Name) + ".ps9.txt"), Dx9.Disassemble(ps9)); File.WriteAllText(Path.Combine(Program.Out, Safe(c.Name) + ".vs9.txt"), Dx9.Disassemble(vs9));
        var ours = new CompiledEffect(PassBridge.CompileEffect(fx12, pass.VertexShader, pass.PixelShader, Cache, Compiler)); var same = Strip(vs9).AsSpan().SequenceEqual(Strip(ours.VertexShader)) && Strip(ps9).AsSpan().SequenceEqual(Strip(ours.PixelShader));
        log($"   our bytecode for Direct3D 9 has {(same ? "the same" : "OTHER")} instructions"); if (!same && c.Dx12Fx is null && Compiler.Version.StartsWith("D3DCOMPILER_43")) Problem("the bytecode for Direct3D 9 is not that of D3DX9");
        if (vsSamplers.Count > 0) Problem("vertex textures are not handled by the harness");
        foreach (var name in psSamplers.Values) if (!pair.Textures.Any(s => s.Sampler == name)) Problem($"sampler {name} is used on D3D9 only");
        foreach (var s in pair.Textures) if (!psSamplers.ContainsValue(s.Sampler)) Problem($"sampler {s.Sampler} is used on DX12 only");

        // Textures: the same bytes on both sides, read back from both.
        var used = c.Textures.Where(t => fx12.FindParam(t.Key) is not null && (pair.Textures.Any(s => s.Texture == t.Key) || c.StencilFirst?.Textures.ContainsKey(t.Key) == true)).ToDictionary();
        foreach (var s in pair.Textures) if (!used.ContainsKey(s.Texture)) log($"   texture {s.Texture} is not bound on either side");
        var t9 = used.ToDictionary(t => t.Key, t => Dx9.Texture(t.Value)); var t12 = used.ToDictionary(t => t.Key, t => Dx12.Texture(gpu, t.Value));
        var equalTextures = 0;
        foreach (var (name, t) in used)
        {
            var back9 = Dx9.ReadTexture(t9[name], t.Data.Length); var back12 = Enumerable.Range(0, t.Levels).SelectMany(l => gpu.ReadBack(t12[name], l)).ToArray();
            if (t.Format == 22) for (var i = 3; i < back9.Length; i += 4) { back9[i] = 255; back12[i] = 255; }
            if (back9.AsSpan().SequenceEqual(back12)) equalTextures++; else Problem($"texture {name} differs after upload");
        }

        foreach (var p in params9.Where(p => p.Type is >= 5 and <= 9)) if (p.Class == 4) try { Dx9.SetTexture(fx9, p.Name, t9.GetValueOrDefault(p.Name)); } catch (Exception e) { Problem(e.Message); }

        // Targets.
        var r9 = c.Targets.Select(t => Dx9.Target(t.W, t.H, t.F)).ToArray(); var r12 = c.Targets.Select(t => gpu.CreateTarget(t.W, t.H, Dx12.Format(t.F))).ToArray();
        if (save && c.Name.Contains("synth")) foreach (var (n, t) in used) File.WriteAllBytes(Path.Combine(Program.Out, $"in_{Safe(c.Name)}_{n}_{t.Width}x{t.Height}_{t.Format}.bin"), t.Data);
        if (save && c.Indices is not null && c.Name.Contains("synth")) File.WriteAllBytes(Path.Combine(Program.Out, $"in_{Safe(c.Name)}_vertices.bin"), System.Runtime.InteropServices.MemoryMarshal.AsBytes(c.Vertices.AsSpan()).ToArray());
        var (w, h, _) = c.Targets[0]; var d9 = c.Depth ? Dx9.Depth(w, h) : 0; var d12 = c.Depth ? gpu.CreateDepth(w, h) : null;
        var viewport = c.Viewport ?? [0, 0, w, h];

        // Render states: what D3D9 holds after BeginPass against RenderStateBlock.Apply, from the case's states and from scrambled ones.
        foreach (var start in new[] { Scrambled(c.States), c.States })
        {
            var a = StateArray(start); Dx9.Targets(r9, d9, viewport); SetValues(c.Draws[0]);
            Dx9.Draw(fx9, c.Tech, c.Pass, a, new float[24], null, 0, 1, 4, null, null, null);
            var (x, y) = (ToStates(FromArray(a)), pass.RenderStates.Apply(ToStates(start)));
            if (x != y) Problem($"render states differ: D3D9 {x}\n      ours {y}");
            if (start == c.States && c.RecordedEvent >= 0)
            {
                var rec = recording.Events[c.RecordedEvent].GetProperty("states"); var now = FromArray(a);
                foreach (var (name, value) in now) if (StateBits(name, rec.GetProperty(name).GetDouble()) != StateBits(name, value)) Problem($"state {name}: recorded {rec.GetProperty(name)}, D3D9 {value}");
            }
        }
        var states = pass.RenderStates.Apply(ToStates(c.States));

        Dictionary<string, float[]> values = null;
        void SetValues(DrawCall d) { values = d.Values; foreach (var p in params9.Where(p => p.Numeric)) if (d.Values.TryGetValue(p.Name, out var v)) Dx9.Set(fx9, p, v); }

        var applied = c.Dx12Constant is null; int constants = 0; var registerNote = "";
        (bool Position, bool Others, float By) nudge = default; // experiment: D3D9 with positions and/or normals and texture coordinates changed by about one step of a float
        void Draw9(Case k, bool check)
        {
            foreach (var d in k.Draws)
            {
                SetValues(d); var (vs, ps, sm) = (new float[1024], new float[896], new uint[160]);
                Dx9.Draw(fx9, k.Tech, k.Pass, StateArray(k.States), nudge.By == 0 ? k.Vertices : [.. k.Vertices.Select((f, i) => (i % 8 < 3 ? nudge.Position : nudge.Others) ? f * (1 + nudge.By) : f)], k.Indices, d.Start, d.Primitives, k.Topology, vs, ps, sm);
                if (!check || d != k.Draws[0]) continue;
                if (save && c.Name.Contains("synth") && k == c) File.WriteAllBytes(Path.Combine(Program.Out, $"in_{Safe(c.Name)}_vsregisters.bin"), System.Runtime.InteropServices.MemoryMarshal.AsBytes(vs.AsSpan()).ToArray());
                if (k.RecordedEvent >= 0) registerNote = Registers(recording, k.RecordedEvent, vs, ps, Problem);
                foreach (var (stage, name) in psSamplers)
                {
                    if (pair.Textures.FirstOrDefault(s => s.Sampler == name) is not { } slot) continue;
                    var s = slot.States; uint[] ours = [(uint)s.AddressU, (uint)s.AddressV, (uint)s.AddressW, s.BorderColor, (uint)s.MagFilter, (uint)s.MinFilter, (uint)s.MipFilter, BitConverter.SingleToUInt32Bits(s.MipMapLodBias), (uint)s.MaxMipLevel, (uint)(s.MaxAnisotropy ?? 1)];
                    if (!ours.AsSpan().SequenceEqual(sm.AsSpan(stage * 10, 10))) Problem($"sampler {name}: D3D9 [{string.Join(",", sm.Skip(stage * 10).Take(10))}] ours [{string.Join(",", ours)}]");
                }
            }
        }
        void Pass12(CommandContext context, Case k, ShaderPair shaders, RenderStates all)
        {
            context.SetPipeline(shaders, all, Dx12.Layout);
            var vertices = (float[])k.Vertices.Clone(); if (c.Dx12ShiftX != 0) for (var i = 0; i < vertices.Length; i += 8) vertices[i] += c.Dx12ShiftX;
            context.SetVertices<float>(vertices); if (k.Indices is not null) context.SetIndices(k.Indices);
            foreach (var slot in shaders.Textures) { context.SetTexture(slot.Stage, slot.TextureRegister, t12.GetValueOrDefault(slot.Texture), slot.States.SrgbTexture); context.SetSampler(slot.Stage, slot.SamplerRegister, slot.States); }
            if (shaders.HasAlphaTest) context.SetConstants(ShaderStage.Pixel, PassBridge.AlphaTestRegister, PassBridge.AlphaTestConstants(all));
            foreach (var d in k.Draws)
            {
                SetValues(d);
                foreach (var (stage, layout) in new[] { (ShaderStage.Vertex, shaders.VsConstants), (ShaderStage.Pixel, shaders.PsConstants) })
                {
                    var ours = layout.CreateValues();
                    foreach (var e in layout.Entries) if (d.Values.TryGetValue(e.Name, out var v)) e.Write(ours, v);
                    foreach (var e in layout.Entries) // the very numbers both sides will use
                    {
                        var p = params9.FirstOrDefault(p => p.Name == e.Name); if (p is null) { Problem($"constant {e.Name} is unknown to D3DX9"); continue; }
                        constants++; var x = Dx9.Get(fx9, p).Select(b => p.Type == 3 ? BitConverter.Int32BitsToSingle(b) : p.Type == 1 ? (b != 0 ? 1 : 0) : b).ToArray(); var y = e.Read(ours);
                        for (var z = 0; z < y.Length; z++) if (y[z] is null) y[z] = x[z]; // rows the shader has no register for
                        if (x.Length != y.Length || x.Zip(y).Any(q => BitConverter.SingleToInt32Bits(q.First) != BitConverter.SingleToInt32Bits(q.Second.Value))) Problem($"constant {e.Name}: D3D9 [{string.Join(',', x.Take(16))}] ours [{string.Join(',', y.Take(16))}]");
                    }
                    if (c.Dx12Constant is { } broken && layout.Find(broken) is { } spoiled) { applied = true; spoiled.Write(ours, [.. d.Values[broken].Select(v => v * 1.01f)]); }
                    var buffer = ours.Finish();
                    if (buffer.Length > 0) context.SetConstants(stage, layout.Register, buffer);
                }
                if (k.Indices is null) context.Draw((PrimitiveTopology)k.Topology, k.Topology == 6 ? d.Primitives + 2 : d.Primitives * 3); else context.DrawIndexed(PrimitiveTopology.TriangleList, d.Primitives * 3, d.Start);
            }
        }

        (byte[][], byte[][]) Render(uint clear, bool check)
        {
            Dx9.Targets(r9, d9, viewport); Dx9.Clear(d9 != 0 ? 7 : 1, clear, 1, 0);
            if (c.Initial is not null) for (var i = 0; i < r9.Length; i++) Dx9.Fill(r9[i], c.Initial[i]);
            if (c.StencilFirst is { } first) Draw9(first, false);
            Draw9(c, check);
            var initial = c.Initial?.Select((data, i) => gpu.Upload(w, h, Dx12.Format(c.Targets[i].F), [new FacetStage.Formats.DdsMip(w, h, w * Tex.Bytes(c.Targets[i].F), data)], false)).ToArray();
            gpu.Submit(context =>
            {
                if (initial is not null) for (var i = 0; i < r12.Length; i++) context.Copy(initial[i], r12[i]);
                context.SetTargets(d12, r12); context.SetViewport(viewport[0], viewport[1], viewport[2], viewport[3]);
                context.Clear(initial is null ? ClearParts.All : ClearParts.Depth | ClearParts.Stencil, Dx12.Color(clear), 1, 0, RenderStates.Default);
                if (c.StencilFirst is { } f)
                {
                    var p = fx12.Techniques.Single(t => t.Name == f.Tech).Passes.Single(p => p.Name == f.Pass);
                    Pass12(context, f, PassBridge.Compile(fx12, p, Cache, Compiler), p.RenderStates.Apply(ToStates(f.States)));
                }
                Pass12(context, c, pair, states);
            });
            if (initial is not null) foreach (var t in initial) t.Dispose();
            var sizes = c.Targets.Select(t => t.W * t.H * Tex.Bytes(t.F)).ToArray();
            return ([.. r9.Select((t, i) => Dx9.Read(t, sizes[i]))], [.. r12.Select(t => gpu.ReadBack(t))]);
        }

        (output.Targets9, output.Targets12) = Render(c.Clear, true);
        // Covered: pixels that do not depend on what the target was cleared to.
        var (other9, other12) = c.Initial is null ? Render(~c.Clear, false) : (null, null);
        output.Results = new Result[c.Targets.Length]; byte[][] nudged = null;
        if (c.Initial is null && Enumerable.Range(0, c.Targets.Length).Any(i => !Result.Of(output.Targets9[i], output.Targets12[i], w, c.Targets[i].F).Same)) {
            nudged = [.. output.Targets9.Select(t => new byte[1])];
            foreach (var n in new[] { (false, true, 1.2e-7f), (false, true, -1.2e-7f), (true, false, 1.2e-7f), (true, false, -1.2e-7f), (true, true, 2.4e-7f) })
            { nudge = n; var (z, _) = Render(c.Clear, false); for (var i = 0; i < z.Length; i++) { var q = Result.Of(output.Targets9[i], z[i], w, c.Targets[i].F); var mask = nudged[i].Length == 1 ? nudged[i] = new byte[q.Pixels] : nudged[i]; for (var p = 0; p < q.Pixels; p++) if (q.OverMask[p]) mask[p] = 1; } }
            nudge = default;
        }
        var blends = Dx9Blend();
        bool Dx9Blend() => states.AlphaBlendEnable;
        log($"   inputs: {equalTextures} of {used.Count} textures bit-equal on both sides, {constants} constants compared bit by bit, {psSamplers.Count} samplers and all render states compared");
        if (registerNote != "") log("   " + registerNote);
        for (var i = 0; i < c.Targets.Length; i++)
        {
            var r = output.Results[i] = Result.Of(output.Targets9[i], output.Targets12[i], w, c.Targets[i].F);
            if (other9 is not null)
            {
                int size = Tex.Bytes(c.Targets[i].F), covered = 0, edge = 0;
                for (var p = 0; p < r.Pixels; p++)
                {
                    var a = output.Targets9[i].AsSpan(p * size, size).SequenceEqual(other9[i].AsSpan(p * size, size)); var b = output.Targets12[i].AsSpan(p * size, size).SequenceEqual(other12[i].AsSpan(p * size, size));
                    if (blends) { if (!output.Targets9[i].AsSpan(p * size, size).SequenceEqual(output.Targets9[i].AsSpan((r.Pixels - 1) * size, size))) covered++; continue; }
                    if (a) covered++; if (a != b) edge++;
                }
                r.Covered = covered; if (edge > 0) log($"   target {i}: {edge} pixels are written on one side only");
            }
            log($"   target {i} ({c.Targets[i].F} {c.Targets[i].W}x{c.Targets[i].H}): {r.Line()}");
            if (save && i == 0 && c.Pass == "ShadingOpacityAlbedo" && c.RecordedEvent > 0) File.WriteAllBytes(Path.Combine(Program.Out, "albedo.dx9"), output.Targets9[0]);
            if (!r.Same)
            {
                if (nudged is not null) { int inside = 0, own = 0; for (var p = 0; p < r.Pixels; p++) { if (nudged[i][p] != 0) { own++; if (r.OverMask[p]) inside++; } } log($"      experiment, D3D9 against itself with inputs changed by 1 to 2 float steps (5 ways): {own} pixels go over the limits; {inside} of the {r.Over} pixels above are among them"); }
            }
            if (save) { File.WriteAllBytes(Path.Combine(Program.Out, $"{Safe(c.Name)}.{i}.dx9"), output.Targets9[i]); File.WriteAllBytes(Path.Combine(Program.Out, $"{Safe(c.Name)}.{i}.dx12"), output.Targets12[i]); }
            if (i < c.Recorded.Length && c.Recorded[i].Tex is { } m)
            {
                if (c.MaskRecorded && other9 is not null)
                {
                    var d = (byte[])m.Data.Clone(); int size = Tex.Bytes(c.Targets[i].F), n = 0;
                    for (var p = 0; p < r.Pixels; p++) if (!output.Targets9[i].AsSpan(p * size, size).SequenceEqual(other9[i].AsSpan(p * size, size))) { output.Targets9[i].AsSpan(p * size, size).CopyTo(d.AsSpan(p * size)); n++; }
                    m = m with { Data = d }; log($"      (compared with MMD only in the {r.Pixels - n} pixels this draw covers)");
                }
                log($"      D3D9 against MMD's {c.Recorded[i].File}: {Result.Of(output.Targets9[i], m.Data, w, c.Targets[i].F).Line()}");
                log($"      DX12 against MMD's {c.Recorded[i].File}: {Result.Of(output.Targets12[i], m.Data, w, c.Targets[i].F).Line()}");
                if (save) File.WriteAllBytes(Path.Combine(Program.Out, $"{Safe(c.Name)}.{i}.mmd"), m.Data);
            }
        }
        if (c.RecordedNote != "") log("      note: " + c.RecordedNote);
        var errors = gpu.DebugErrors; if (errors.Count > 0) Problem("DX12 debug layer: " + string.Join(" | ", errors.Take(3)));
        if (!applied) throw new Exception("the pass does not use " + c.Dx12Constant);
        foreach (var p in output.Problems) log("   !! " + p);
        foreach (var t in t9.Values.Concat(r9).Append(d9)) if (t != 0) Dx9.Release(t);
        foreach (var t in params9.Where(p => p.Class == 4 && p.Type is >= 5 and <= 9)) try { Dx9.SetTexture(fx9, t.Name, 0); } catch { }
        foreach (var t in t12.Values.Concat(r12)) t.Dispose(); d12?.Dispose();
        return output;
    }

    static uint[] Strip(byte[] b) => Strip(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(b));
    static uint[] Strip(ReadOnlySpan<uint> t) { var o = new List<uint>(); for (var i = 0; i < t.Length;) { if ((t[i] & 0xFFFF) == 0xFFFE && i > 0) { i += 1 + (int)(t[i] >> 16 & 0x7FFF); continue; } if (i > 0 && t[i] == 0xFFFF) break; var n = i == 0 ? 1 : 1 + (int)(t[i] >> 24 & 15); for (var k = 0; k < n; k++) o.Add(t[i + k]); i += n; } return [.. o]; }
    public static string Safe(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));

    /// The registers D3DX9 set here against those MMD had at the recorded draw. Registers D3DX9 did not touch hold a marker.
    static string Registers(Recording r, int e, float[] vs, float[] ps, Action<string> problem)
    {
        int count = 0, exact = 0; double worst = 0; var list = new List<string>();
        foreach (var (name, now) in new[] { ("vsConstants", vs), ("psConstants", ps) })
        {
            var rec = Recording.Floats(r.Events[e].GetProperty(name));
            for (var i = 0; i < 32; i++)
            {
                if (now[i * 4] == 98765.25f && now[i * 4 + 1] == 98765.25f) continue;
                for (var k = 0; k < 4; k++)
                {
                    count++; float a = now[i * 4 + k], b = rec[i * 4 + k]; if (a.Equals(b) || a == b) { exact++; continue; }
                    var rel = Math.Abs(a - b) / Math.Max(1e-3, Math.Max(Math.Abs(a), Math.Abs(b))); worst = Math.Max(worst, rel);
                    if (!(rel <= 1e-5)) list.Add($"{name[0]}c{i}.{"xyzw"[k]} here {a:R} MMD {b:R}");
                }
            }
        }
        if (list.Count > 0) problem($"registers differ from the recording: {string.Join("; ", list.Take(12))}{(list.Count > 12 ? $" and {list.Count - 12} more" : "")}");
        return $"constant registers after BeginPass against the recording: {exact} of {count} numbers bit-equal, largest relative difference {worst:G3}";
    }
}
