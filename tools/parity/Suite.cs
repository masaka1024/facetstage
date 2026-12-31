using FacetStage.Tests.Parity;

sealed class Suite(Cases k, Action<string, Func<Case>> run)
{
    readonly Cases _k = k;
    static readonly (string Pass, int Event)[] Post =
    [
        ("ShadowMapGen", 393), ("ShadowBlurX", 395), ("ShadowBlurY", 397), ("SSDO", 399), ("SSDOBlurX", 401), ("SSDOBlurY", 403), ("ShadingOpacity", 406),
        ("SSSSBlurX", 413), ("SSSSBlurY", 415), ("ShadingOpacityAlbedo", 416), ("ShadingOpacitySpecular", 417), ("ShadingTransparent", 419),
        ("GlareDetection", 421), ("BloomBlurX1", 423), ("BloomBlurY1", 425), ("BloomDownsampleX2", 427), ("GlareLightComp", 451), ("HDRTonemapping", 453), ("FXAA", 456),
    ];
    Case MakePost(string pass, int e) { var c = _k.Post(pass, _k.Event(e)); if (pass.StartsWith("SSSSBlur")) { c.Depth = true; var s = _k.Post("SSSSStencilTest", _k.Event(410)); c.StencilFirst = s; foreach (var (n, t) in s.Textures) c.Textures.TryAdd(n, t); } return c; }
    static readonly Dictionary<string, float[]> LampControls = new() { ["mR"] = [1], ["mG"] = [0.8f], ["mB"] = [0.55f], ["mPosition"] = [6, 16, -9], ["mIntensityP"] = [0.1f], ["mRangeP"] = [0.1f] };
    static readonly Dictionary<string, float[]> SunControls = new() { ["mR"] = [1], ["mG"] = [0.7f], ["mB"] = [0.4f], ["mDirection"] = [0.4f, -0.8f, 0.3f], ["mPosition"] = [0, 20, -10], ["mIntensityP"] = [0.1f] };

    Case Pssm(int i) => _k.Model($"PSSM{i}", $@"Shadow\PSSM{i}.fx", "DepthTech", "CascadeShadowMap", 0, new[] { 71, 50, 29, 8 }[i - 1], 0);
    Case Ao() => _k.Model("SSAO visibility", @"Shadow\SSAO visibility 1.0.fx", "DepthTecBS", "DrawObject", 0, 92, 0xFFFFFFFF);
    Case Gbuffer(bool alpha) => _k.Model(alpha ? "G-buffer transparent" : "G-buffer opaque", @"Materials\material_2.0.fx", "MainTecBS0", alpha ? "DrawAlphaObject" : "DrawObject", 0, alpha ? 121 : 116, 0);
    Case Point(string tech) => _k.Lamp(tech == "MainTech0" ? "Point light" : "Point light ss", @"Lighting\PointLight\Default\point_lighting.fx", "PointLight.pmx", tech, LampControls);
    Case Directional() => _k.Lamp("Directional light", @"Lighting\DirectionalLight\Default\directional_lighting.fx", "DirectionalLight.pmx", "MainTech0", SunControls);

    public void Recorded()
    {
        for (var i = 1; i <= 4; i++) { var n = i; run($"mesh shadow PSSM{i}", () => Pssm(n)); }
        run("mesh SSAOvis", Ao); run("mesh gbuffer material", () => Gbuffer(false)); run("mesh gbuffer material", () => Gbuffer(true));
        run("light env", _k.EnvLight); run("light point", () => Point("MainTech0")); run("light directional", Directional);
        foreach (var (p, e) in Post) run("post " + p, () => MakePost(p, e));
    }
    /// The recording of a scene without a sky; only what does not need a mesh.
    public void RealNoSky() { foreach (var (p, e) in Post) run("post " + p, () => MakePost(p, e)); }
    /// The recorded inputs with the pixels of the sky as they are when there is none.
    public void NoSky()
    {
        run("light env", () => _k.NoSky(_k.EnvLight())); run("light point", () => _k.NoSky(Point("MainTech0"))); run("light directional", () => _k.NoSky(Directional()));
        foreach (var (p, e) in Post) if (e is < 415 and not 413 or 419 or 421) run("post " + p, () => _k.NoSky(MakePost(p, e)));
    }
    /// The same triangles with a texture whose alpha is 255 everywhere: no pixel sits at the threshold of clip().
    static Case Solid(Case c) { var t = c.Textures["DiffuseMap"]; var d = (byte[])t.Data.Clone(); for (var i = 3; i < d.Length; i += 4) d[i] = 255; c.Textures["DiffuseMap"] = t with { Data = d }; c.Name += " alpha 255"; return c; }
    static Tex Opaque(Tex t) { var d = (byte[])t.Data.Clone(); for (var i = 0; i < d.Length; i += 4) d[i + 3] = d[i] < 60 ? (byte)0 : (byte)255; return t with { Data = d }; }
    public void Synthetic()
    {
        run("mesh shadow PSSM1", () => _k.SyntheticMesh(Pssm(1), 5)); run("mesh gbuffer material", () => { var c = _k.SyntheticMesh(Gbuffer(false)); c.Draws[0].Values["MaterialDiffuse"] = [0.83f, 0.41f, 0.17f, 1]; c.Textures["DiffuseMap"] = Opaque(c.Textures["DiffuseMap"]); return c; }); run("mesh gbuffer material", () => _k.SyntheticMesh(Gbuffer(true)));
        run("mesh shadow PSSM1", () => Solid(_k.SyntheticMesh(Pssm(1), 5))); run("mesh gbuffer material", () => Solid(_k.SyntheticMesh(Gbuffer(true))));
        run("light env", () => _k.Synthetic(_k.EnvLight()));
        run("light point", () => _k.Synthetic(Point("MainTech0"), w => { foreach (var (n, v) in LampControls) w.ByName[n] = v; w.ByName["mRangeP"] = [0]; }));
        run("light directional", () => _k.Synthetic(Directional(), w => { foreach (var (n, v) in SunControls) w.ByName[n] = v; }));
        foreach (var (p, e) in Post) run("post " + p, () => _k.Synthetic(MakePost(p, e)));
    }
    public void Hostile()
    {
        for (var h = 1; h <= 2; h++) { var n = h; foreach (var (p, e) in Post) run("post " + p, () => { _k.Hostile = n; try { return _k.Synthetic(MakePost(p, e)); } finally { _k.Hostile = 0; } }); }
    }
    const int Divisor = 8;
    /// The small cases for the tests of the repository.
    public static void Data(FacetStage.Render.Gpu gpu)
    {
        var folder = Path.Combine(Cases.References, "..", "parity", "cases"); Directory.CreateDirectory(folder);
        var suite = new Suite(new Cases("scene2", Divisor), null); var real = new Suite(new Cases("scene2_nosky", Divisor), null); var k = suite._k;
        (string Name, Func<Suite, Case> Make, Func<Case, Case> Random)[] all =
        [
            ("PSSM1", s => s.Pssm(1), c => k.SyntheticMesh(c, 5)), ("Material", s => s.Gbuffer(false), c => { c = k.SyntheticMesh(c); c.Draws[0].Values["MaterialDiffuse"] = [0.83f, 0.41f, 0.17f, 1]; c.Textures["DiffuseMap"] = Opaque(c.Textures["DiffuseMap"]); return c; }),
            ("EnvLight", s => s._k.EnvLight(), c => k.Synthetic(c)), ("PointLight", s => s.Point("MainTech0"), c => k.Synthetic(c, w => { foreach (var (n, v) in LampControls) w.ByName[n] = v; w.ByName["mRangeP"] = [0]; })),
            .. Post.Where(p => p.Pass is "ShadowMapGen" or "SSDO" or "ShadingOpacity" or "ShadingTransparent" or "HDRTonemapping" or "FXAA").Select(p => (p.Pass, (Func<Suite, Case>)(s => s.MakePost(p.Pass, p.Event)), (Func<Case, Case>)(c => k.Synthetic(c)))),
        ];
        foreach (var (name, make, random) in all)
        {
            Save("recorded", make(suite)); Save("synthetic", random(make(suite)));
            if (name is not ("PSSM1" or "Material" or "HDRTonemapping" or "FXAA")) Save("nosky", k.NoSky(make(suite)));
            if (Post.Any(p => p.Pass == name)) Save("nosky-real", make(real));
            void Save(string kind, Case c)
            {
                c = Cases.Reduced(c, Divisor); var r = Runner.Run(gpu, c, null, false); foreach (var p in r.Problems) Program.Log($"!! {name} {kind}: {p}");
                var pass = FacetStage.Fx.PassBridge.Compile(Runner.Effect12(c.Fx), Runner.Effect12(c.Fx).Techniques.Single(t => t.Name == c.Tech).Passes.Single(p => p.Name == c.Pass)); var needed = pass.Textures.Select(t => t.Texture).ToHashSet(); var constants = pass.VsConstants.Entries.Concat(pass.PsConstants.Entries).Select(e => e.Name).ToHashSet();
                var file = Path.Combine(folder, $"{name} {kind}.zip");
                new ParityCase
                {
                    Effect = Path.GetRelativePath(Cases.Ray, c.Fx), Technique = c.Tech, Pass = c.Pass, States = c.States, HasDepth = c.Depth, Clear = c.Clear, Topology = c.Topology, Vertices = c.Vertices, Indices = c.Indices ?? [],
                    Parts = [.. c.Draws.Select(d => new ParityCase.Part(d.Start, d.Primitives, d.Values.Where(v => constants.Contains(v.Key)).ToDictionary()))], Textures = c.Textures.Where(t => needed.Contains(t.Key)).ToDictionary(t => t.Key, t => new ParityCase.Picture(t.Value.Width, t.Value.Height, t.Value.Format, t.Value.Levels) { Data = t.Value.Data }),
                    Targets = [.. c.Targets.Select((t, i) => new ParityCase.Picture(t.W, t.H, t.F, 1) { Data = r.Targets9[i], Before = c.Initial?[i] })],
                }.Save(file);
                Program.Log($"{(r.Results.All(x => x.Same) ? "same" : "DIFF")} {Path.GetFileName(file)}: {new FileInfo(file).Length / 1024} KB, over {string.Join(" ", r.Results.Select(x => x.Over))}");
            }
        }
    }
    /// Deliberate errors on the DX12 side only. Each must be reported.
    public void Faults()
    {
        void Both(string g, string label, Func<Case> make, Action<Case> spoil) => run(g, () => { var c = make(); c.Name += " FAULT " + label; spoil(c); c.Recorded = []; return c; });
        foreach (var (p, e) in Post.Where(x => x.Pass is "ShadowBlurX" or "SSDO" or "ShadingOpacity" or "FXAA" or "ShadingTransparent"))
        {
            Both(p, "half a pixel to the right", () => MakePost(p, e), c => c.Dx12ShiftX = 1f / 1280);
        }
        Both("G", "half a pixel to the right", () => Gbuffer(false), c => c.Dx12ShiftX = 0.0179f);
        Both("G", "vertex x moved by 0.001 units", () => Gbuffer(false), c => c.Dx12ShiftX = 0.001f);
        Both("O", "inverse projection 1 % larger", () => MakePost("ShadowMapGen", 393), c => c.Dx12Constant = "matProjectInverse");
        Both("O", "ViewportSize 1 % larger", () => MakePost("SSDO", 399), c => c.Dx12Constant = "ViewportSize");
        Both("O", "sun colour 1 % stronger", () => MakePost("ShadingOpacity", 406), c => c.Dx12Constant = "SunColor");
        Both("E", "camera matrix 1 % larger (cancels in the division by w)", _k.EnvLight, c => c.Dx12Constant = "matViewProject");
        Both("E", "inverse view 1 % larger", _k.EnvLight, c => c.Dx12Constant = "matViewInverse");
        Both("P", "lamp red 1 % stronger", () => Point("MainTech0"), c => c.Dx12Constant = "mR");
        Both("S", "texcoord x and y swapped in the vertex shader", () => MakePost("ShadowBlurX", 395), c => c.Dx12Fx = Swapped());
    }
    /// A copy of ray-mmd's sources whose full-screen vertex shader swaps the texture coordinates.
    static string Swapped()
    {
        var folder = Path.Combine(Program.Out, "swapped"); if (Directory.Exists(folder)) Directory.Delete(folder, true);
        foreach (var file in Directory.EnumerateFiles(Cases.Ray, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".fx" or ".fxsub" or ".conf"))
        { var copy = Path.Combine(folder, Path.GetRelativePath(Cases.Ray, file)); Directory.CreateDirectory(Path.GetDirectoryName(copy)); File.WriteAllBytes(copy, File.ReadAllBytes(file)); }
        var fx = Path.Combine(folder, "ray.fx"); var text = File.ReadAllText(fx, System.Text.Encoding.Latin1); var at = text.IndexOf(Place, StringComparison.Ordinal); if (at < 0) throw new Exception("ray.fx has changed");
        File.WriteAllText(fx, text.Insert(at, "oTexcoord0.xy = oTexcoord0.yx; "), System.Text.Encoding.Latin1); return fx;
    }
    const string Place = "oTexcoord0.zw = oTexcoord0.xy * ViewportSize;";
}
