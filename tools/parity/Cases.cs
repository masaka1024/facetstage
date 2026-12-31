using System.Numerics;
using System.Text.Json;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;

/// Builds the inputs: recorded ones from scene2/run1, and synthetic ones from a fixed seed.
sealed class Cases
{
    static readonly TestData Data = TestData.Find(AppContext.BaseDirectory);
    static string Folder(string prefix) => Data.Resolve(prefix) ?? throw new Exception(prefix + " is not in testdata.json");
    public static readonly string Repository = Path.GetFullPath(Path.Combine(Program.Root, "..", ".."));
    public static readonly string Ray = Environment.GetEnvironmentVariable("PARITY_RAY") ?? Folder("ray:").TrimEnd('\\');
    public static readonly string Mmd = Folder("mmd:").TrimEnd('\\'), References = Folder("reference:").TrimEnd('\\'), RecordedMmd = Path.Combine(Path.GetDirectoryName(References), "MMD_記録用");
    public const int W = 1280, H = 720;
    public readonly Recording Recording;
    readonly World _world;
    readonly JsonElement _pose;
    readonly Dictionary<int, int> _events = [];
    static string Fx(string p) => Path.Combine(Ray, p);

    /// <param name="divisor">The size of the screen the effects are told, for cases that go through Reduced.</param>
    public Cases(string scene, int divisor = 1)
    {
        var folder = Path.Combine(References, scene, "run1"); Recording = new(folder); _pose = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "pose.json"))).RootElement;
        if (scene != "scene2") foreach (var (a, b) in Posts(new Recording(Path.Combine(References, "scene2", "run1"))).Zip(Posts(Recording))) _events[a] = b;
        var camera = new Camera(new(0, 10, 0), 45, Vector3.Zero, 30 * MathF.PI / 180, (float)W / H); // scenes/scene2.json
        _world = new World { View = camera.View, Projection = camera.Projection, CameraPosition = camera.Position, CameraDirection = Vector3.UnitZ, LightDirection = Vector3.Normalize(new(-0.5f, -1, 0.5f)), LightColor = new(0.602f), Width = W / divisor, Height = H / divisor };
    }

    /// The draws MMD makes for effects themselves, not for models: the same ones in the same order in all scenes.
    static IEnumerable<int> Posts(Recording r) => Enumerable.Range(0, r.Events.Length).Where(e => r.Events[e].GetProperty("kind").GetString() == "Draw" && r.Events[e].GetProperty("object").GetInt32() == 0);
    /// The event of this scene that is event e of scene2.
    public int Event(int e) => _events.Count == 0 ? e : _events[e];

    // ---- meshes
    public (float[] V, ushort[] I, Material[] M, ModelData D) Mesh(string file, int poseIndex = -1)
    {
        var d = ModelLoader.Load(file); var n = d.Vertices.Length; var (p, q) = (new Vector3[n], new Vector3[n]);
        var skin = d.Bones.Select(b => Matrix4x4.Identity).ToArray();
        if (poseIndex >= 0)
        {
            var bones = _pose.GetProperty("models")[poseIndex].GetProperty("bones"); if (bones.GetArrayLength() != d.Bones.Length) throw new Exception("bones");
            for (var i = 0; i < skin.Length; i++) { var m = Recording.Floats(bones[i].GetProperty("world")); skin[i] = Matrix4x4.CreateTranslation(-d.Bones[i].Position) * new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]); }
        }
        if (skin.Length > 0) new Skinning(skin.Length).Apply(d.Vertices, [.. d.Vertices.Select(v => v.Position)], skin, p, q); else for (var i = 0; i < n; i++) (p[i], q[i]) = (d.Vertices[i].Position, d.Vertices[i].Normal);
        var v = new float[n * 8]; for (var i = 0; i < n; i++) { var u = d.Vertices[i].Uv; float[] f = [p[i].X, p[i].Y, p[i].Z, q[i].X, q[i].Y, q[i].Z, u.X, u.Y]; f.CopyTo(v, i * 8); }
        return (v, [.. d.Indices.Select(i => (ushort)i)], d.Materials, d);
    }
    static readonly float[] Quad = [-1, 1, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 1, 0, 1, -1, 0, 0, 0, 0, 1, 1, -1, -1, 0, 0, 0, 0, 0, 1];

    // ---- textures
    static Tex FromImage(string path, int max)
    {
        var im = ImageLoader.Load(path); var data = new List<byte>(); int w = im.Width, h = im.Height, levels = 0; var px = im.Rgba.ToArray();
        for (var i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);
        for (; ; levels++)
        {
            data.AddRange(px); if (w == 1 && h == 1 || levels + 1 == max) break; int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2); var next = new byte[nw * nh * 4];
            for (var y = 0; y < nh; y++) for (var x = 0; x < nw; x++) for (var k = 0; k < 4; k++) { int S(int a, int b) => px[(Math.Min(b, h - 1) * w + Math.Min(a, w - 1)) * 4 + k]; next[(y * nw + x) * 4 + k] = (byte)((S(x * 2, y * 2) + S(x * 2 + 1, y * 2) + S(x * 2, y * 2 + 1) + S(x * 2 + 1, y * 2 + 1) + 2) / 4); }
            (px, w, h) = (next, nw, nh);
        }
        return new Tex(im.Width, im.Height, 21, levels + 1, [.. data]);
    }
    static Tex FromHdr(string path, bool float32) { var im = Dx9.LoadFile(path); return float32 ? new Tex(im.W, im.H, 116, 1, System.Runtime.InteropServices.MemoryMarshal.AsBytes(im.Rgba.AsSpan()).ToArray()) : throw new Exception(); }

    static Dictionary<string, double> States(JsonElement e) => Runner.StateIds.Keys.ToDictionary(k => k, k => e.GetProperty("states").GetProperty(k).GetDouble());
    static float[] Clip(float[] v) => v;

    // ---- recorded cases
    /// A full-screen pass of ray.fx with the textures MMD had bound at that event.
    public Case Post(string pass, int e, string note = "")
    {
        var ev = Recording.Events[e]; var fx = Fx("ray.fx"); var c = new Case { Name = $"{pass} (recorded, event {e})", Fx = fx, Tech = "DeferredLighting", Pass = pass, Vertices = Quad, Topology = 6, States = States(ev), RecordedEvent = e, RecordedNote = note };
        var effect = Runner.Effect12(fx); c.Draws.Add(new DrawCall { Values = _world.For(effect), Primitives = 2 });
        BindRecorded(c, ev, e, effect);
        var ids = Recording.Ids(ev); c.Targets = [.. ev.GetProperty("renderTargets").EnumerateArray().Where(t => t.ValueKind == JsonValueKind.Object).Select(t => t.GetProperty("multisample").GetInt32() > 0 ? (W, H, 21) : (t.GetProperty("width").GetInt32(), t.GetProperty("height").GetInt32(), t.GetProperty("format").GetInt32()))];
        c.Recorded = [.. ids.Select(id => id == 1 ? default : Recording.After(id, e))];
        c.Clear = 0; for (var i = e - 1; i > 0 && Recording.Events[i].GetProperty("kind").GetString() != "Draw"; i--) if (Recording.Events[i].GetProperty("kind").GetString() == "Clear" && (Recording.Events[i].GetProperty("flags").GetInt32() & 1) != 0) { c.Clear = (uint)Recording.Events[i].GetProperty("color").GetInt64(); break; }
        if (c.States["ALPHABLENDENABLE"] != 0) c.Initial = [.. ids.Select(id => pass switch
        {
            "ShadingOpacityAlbedo" => Recording.After(ids[0], Event(406)).Tex.Data, // the skin blur in between draws nothing here (shown by the SSSS cases)
            "ShadingOpacitySpecular" => File.Exists(Path.Combine(Program.Out, "albedo.dx9")) ? File.ReadAllBytes(Path.Combine(Program.Out, "albedo.dx9")) : null, // D3D9's own result of the pass before
            _ => Recording.Before(id, e).Tex?.Data,
        })];
        if (c.Initial?.Any(i => i is null) == true) c.Initial = null;
        return c;
    }
    void BindRecorded(Case c, JsonElement ev, int e, FxEffect effect)
    {
        var (_, samplers) = Dx9.Shader(Runner.Effect9(c.Fx), c.Tech, c.Pass, true);
        foreach (var (stage, sampler) in samplers)
        {
            var texture = effect.Samplers.Single(s => s.Name == sampler).Texture; var t = ev.GetProperty("textures")[stage];
            if (t.ValueKind != JsonValueKind.Object) { Program.Log($"   (nothing was bound to s{stage} {sampler})"); continue; }
            var id = t.GetProperty("id").GetInt32(); var (tex, file) = Recording.Before(id, e);
            if (tex is null && effect.FindParam(texture)?.Annotations.Find("ResourceName") is string name)
            { (tex, file) = (FromHdr(Path.Combine(Path.GetDirectoryName(c.Fx), name), t.GetProperty("format").GetInt32() == 116), name); }
            if (tex is null) { Program.Log($"   (no dump for s{stage} {sampler} #{id})"); continue; }
            if (tex.Width != t.GetProperty("width").GetInt32() || tex.Format != t.GetProperty("format").GetInt32()) throw new Exception($"{texture}: size or format is not the recorded one ({tex.Width} {tex.Format})");
            c.Textures[texture] = tex; Program.Log($"   {c.Pass}: s{stage} {sampler} <- {texture} = #{id} {file}");
        }
    }

    Dictionary<string, float[]> MaterialValues(FxEffect fx, JsonElement m, bool texture)
    {
        Vector4 V(string n) { var f = Recording.Floats(m.GetProperty(n)); return new(f[0], f[1], f[2], f[3]); }
        (_world.Diffuse, _world.Ambient, _world.Specular, _world.Emissive, _world.Power) = (V("diffuse"), V("ambient"), V("specular"), V("emissive"), m.GetProperty("power").GetSingle());
        _world.ByName = new() { ["use_texture"] = [texture ? 1 : 0], ["use_toon"] = [1], ["use_spheremap"] = [0], ["use_subtexture"] = [0], ["opadd"] = [0], ["parthf"] = [0], ["transp"] = [0] };
        return _world.For(fx);
    }

    /// The draws of one model into one set of targets.
    public Case Model(string name, string fxFile, string tech, string pass, int model, int first, uint clear)
    {
        var info = _pose.GetProperty("models")[model]; var file = info.GetProperty("file").GetString().Replace(Path.Combine(RecordedMmd, "ray-mmd"), Ray).Replace(RecordedMmd, Mmd);
        var (v, ix, materials, data) = Mesh(file, model); var ev = Recording.Events[first]; var fx = Fx(fxFile); var effect = Runner.Effect12(fx);
        if (ev.GetProperty("vertexCount").GetInt32() != v.Length / 8) throw new Exception("vertices");
        var c = new Case { Name = $"{name} (recorded, event {first}..)", Fx = fx, Tech = tech, Pass = pass, Vertices = v, Indices = ix, States = States(ev), Depth = true, Clear = clear, RecordedEvent = first };
        var same = Recording.Ids(ev); int last = first, k = 0;
        for (var e = first; e < Recording.Events.Length && k < materials.Length; e++)
        {
            var x = Recording.Events[e]; if (x.GetProperty("kind").GetString() != "Draw") continue;
            if (!Recording.Ids(x).SequenceEqual(same)) continue;
            if (x.GetProperty("primitiveCount").GetInt32() != materials[k].IndexCount / 3) throw new Exception("material order");
            var tex = materials[k].TextureIndex is >= 0 and var t ? data.TexturePaths[t] : null;
            c.Draws.Add(new DrawCall { Start = materials[k].IndexStart, Primitives = materials[k].IndexCount / 3, Values = MaterialValues(effect, info.GetProperty("materials")[k], tex is not null) });
            if (tex is not null) { var im = FromImage(tex, x.GetProperty("textures")[0].TryGetProperty("levels", out var lv) ? lv.GetInt32() : 1); c.Textures["DiffuseMap"] = im; Program.Log($"   material {k}: {Path.GetFileName(tex)} {im.Width}x{im.Height}; recorded s0 {x.GetProperty("textures")[0].GetRawText()[..Math.Min(90, x.GetProperty("textures")[0].GetRawText().Length)]}"); }
            last = e; k++;
        }
        c.Targets = [.. ev.GetProperty("renderTargets").EnumerateArray().Where(t => t.ValueKind == JsonValueKind.Object).Select(t => (t.GetProperty("width").GetInt32(), t.GetProperty("height").GetInt32(), t.GetProperty("format").GetInt32()))];
        c.Recorded = [.. same.Select(id => Recording.After(id, last, true))]; c.MaskRecorded = true;
        return c;
    }

    public Case EnvLight()
    {
        var c = Model("EnvLight sky", @"Skybox\Sky Hemisphere\Sky with lighting.fx", "MainTecBS0", "DrawObject", 1, 357, 0x7F007F00);
        c.Draws[0].Values = _world.For(Runner.Effect12(c.Fx)); BindRecorded(c, Recording.Events[357], 357, Runner.Effect12(c.Fx)); return c;
    }

    /// Lights are not in the scene: recorded G-buffer, invented lamp.
    public Case Lamp(string name, string fxFile, string model, string tech, Dictionary<string, float[]> controls)
    {
        var (v, ix, m, _) = Mesh(Path.Combine(Ray, "Lighting", model)); var fx = Fx(fxFile); var effect = Runner.Effect12(fx); _world.ByName = controls;
        var c = new Case { Name = $"{name} (recorded G-buffer, invented lamp)", Fx = fx, Tech = tech, Pass = "DrawObject", Vertices = v, Indices = ix, Targets = [(W, H, 113), (W, H, 113), (W, H, 113)], Depth = true, States = States(Recording.Events[357]) };
        c.Draws.Add(new DrawCall { Values = _world.For(effect), Primitives = ix.Length / 3 }); _world.ByName = [];
        (string, int)[] g = [("MaterialMap", 16), ("Gbuffer2RT", 18), ("Gbuffer3RT", 19), ("Gbuffer4RT", 20), ("Gbuffer5RT", 21), ("Gbuffer6RT", 22), ("Gbuffer7RT", 23), ("Gbuffer8RT", 24)];
        foreach (var (n, id) in g) c.Textures[n] = Recording.Before(id, 357).Tex;
        return c;
    }

    /// The recorded inputs of a scene that has no sky: its G-buffer pixels keep the cleared value 0.
    public Case NoSky(Case c)
    {
        var depth = Recording.Load("rt_145.bin").Data; var sky = new bool[W * H]; for (var i = 0; i < sky.Length; i++) sky[i] = (float)BitConverter.ToHalf(depth, i * 8) > 1000;
        c.Name = c.Name.Split(" (")[0] + " (recorded, sky pixels cleared)"; c.Recorded = []; c.RecordedEvent = -1; c.RecordedNote = $"{sky.Count(x => x)} of {W * H} pixels cleared";
        foreach (var n in c.Textures.Keys.Where(n => n is "MaterialMap" || n.StartsWith("Gbuffer")).ToArray())
        { var t = c.Textures[n]; var d = (byte[])t.Data.Clone(); var b = Tex.Bytes(t.Format); for (var i = 0; i < sky.Length; i++) if (sky[i]) d.AsSpan(i * b, b).Clear(); c.Textures[n] = t with { Data = d }; }
        return c;
    }

    public Case Probe(string op)
    {
        float[] edge = [0, 1, -1, 1e-30f, -1e-30f, 1e-6f, 0.5f, -0.5f, 2, 3, 10, 100, 1000, 65504, 1e20f, -7, float.PositiveInfinity, float.NegativeInfinity, float.NaN, -0f];
        var d = new byte[256 * 256 * 16]; var r = new Random(7);
        for (var i = 0; i < 65536; i++) for (var k = 0; k < 4; k++)
        {
            int x = i % 256, y = i / 256; var hostile = x < 20 && y < 20; // rows 0-19: the edge values against each other; the rest: ordinary positive numbers
            BitConverter.TryWriteBytes(d.AsSpan(i * 16 + k * 4), hostile ? edge[k == 0 ? x : k == 1 ? y : 1] : (float)(r.NextDouble() * (k == 0 ? 120 : k == 1 ? 4 : 1)) + (k == 0 && y > 200 ? -60 : 0));
        }
        var c = new Case { Name = "Probe " + op, Fx = Path.Combine(Program.Root, "probe.fx"), Tech = op, Pass = "P", Vertices = Quad, Topology = 6, States = States(Recording.Events[395]), Targets = [(256, 256, 116)], Textures = { ["In"] = new Tex(256, 256, 116, 1, d) } };
        c.Draws.Add(new DrawCall { Values = new() { ["ViewportSize"] = [256, 256], ["Zero"] = [0, 1], ["Count"] = [5], ["Flag"] = [1], ["Table"] = [.. Enumerable.Range(0, 32).Select(q => q * 0.37f - 2)] }, Primitives = 2 }); return c;
    }

    // ---- synthetic cases
    Random _r = new(20261225);
    public int Hostile; // 1: also negative numbers, 2: also infinity and NaN in float textures

    float Some(double low, double high, double zero = 0.06, double one = 0.06)
    {
        var x = _r.NextDouble(); if (x < zero) return 0; if (x < zero + one) return 1; if (x < zero + one + 0.03) return 1e-6f;
        var v = (float)Math.Exp(Math.Log(low) + _r.NextDouble() * (Math.Log(high) - Math.Log(low)));
        if (Hostile >= 1 && _r.NextDouble() < 0.1) v = -v; if (Hostile >= 2 && _r.NextDouble() < 0.01) v = _r.Next(3) switch { 0 => float.PositiveInfinity, 1 => float.NegativeInfinity, _ => float.NaN };
        return v;
    }
    /// Left half: every pixel by itself. Right half: blocks of 16 x 16 pixels.
    Tex Noise(string name, int w, int h, int format)
    {
        var b = Tex.Bytes(format); var d = new byte[w * h * b];
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++)
        {
            var at = (y * w + x) * b;
            if (x >= w / 2 && (x % 16 != 0 || y % 16 != 0)) { Buffer.BlockCopy(d, ((y - y % 16) * w + x - x % 16) * b, d, at, b); continue; }
            void Half(int k, float f) => BitConverter.TryWriteBytes(d.AsSpan(at + k * 2), (System.Half)f);
            byte Byte() { var q = _r.NextDouble(); return q < 0.1 ? (byte)0 : q < 0.2 ? (byte)255 : (byte)_r.Next(256); }
            if (name is "Gbuffer4RT" or "Gbuffer8RT") { Half(0, _r.Next(30) == 0 ? 0 : (float)Math.Exp(_r.NextDouble() * 7)); Half(1, Some(0.01, 20)); Half(2, _r.Next(4) == 0 ? 0 : (float)_r.NextDouble()); Half(3, _r.Next(11) + _r.Next(5) switch { 0 => 0, 1 => 255f / 256, _ => (float)_r.NextDouble() * 0.99f }); }
            else if (format == 113) for (var k = 0; k < 4; k++) Half(k, Some(1e-4, 30));
            else if (format == 114) BitConverter.TryWriteBytes(d.AsSpan(at), _r.Next(20) == 0 ? 0 : (float)(960 + _r.NextDouble() * 80));
            else if (format == 116) for (var k = 0; k < 4; k++) BitConverter.TryWriteBytes(d.AsSpan(at + k * 4), Some(1e-3, 1));
            else for (var k = 0; k < b; k++) d[at + k] = Byte();
        }
        return new Tex(w, h, format, 1, d);
    }

    World RandomWorld()
    {
        var turn = new Vector3(0.21f, -0.63f, 0.08f); var camera = new Camera(new(1.5f, 9, -2), 38, turn, 41 * MathF.PI / 180, (float)W / H);
        return new World { View = camera.View, Projection = camera.Projection, CameraPosition = camera.Position, CameraDirection = Vector3.Normalize(camera.Target - camera.Position), LightDirection = Vector3.Normalize(new(0.37f, -0.71f, 0.44f)), LightColor = new(0.9f, 0.55f, 0.31f), Width = _world.Width, Height = _world.Height, Time = 1.7f, Elapsed = 0.033f,
            Diffuse = new(0.83f, 0.41f, 0.17f, 0.9f), Ambient = new(0.3f, 0.2f, 0.6f, 1), Emissive = new(0.42f, 0.2f, 0.09f, 1), Specular = new(0.3f, 0.7f, 0.2f, 1), Power = 37 };
    }

    /// The same pass, targets, states and texture sizes with other contents and constants.
    public Case Synthetic(Case c, Action<World> change = null)
    {
        var seed = 20261225; foreach (var ch in c.Pass + Path.GetFileName(c.Fx)) seed = unchecked(seed * 31 + ch); _r = new Random(seed & 0x7FFFFFFF); // the same inputs however the run is filtered
        var world = RandomWorld(); world.Controller = p => p.Rows == 4 ? World.M(Matrix4x4.Identity) : [.. Enumerable.Range(0, Math.Max(1, p.Rows * p.Columns)).Select(_ => _r.Next(8) switch { 0 => 0f, 1 => 1f, _ => (float)_r.NextDouble() * 0.6f })];
        world.ByName = new() { ["use_texture"] = [1], ["use_toon"] = [1], ["use_spheremap"] = [0], ["use_subtexture"] = [0], ["opadd"] = [0], ["parthf"] = [0], ["transp"] = [0] }; change?.Invoke(world);
        var s = new Case { Name = c.Name.Split(" (")[0] + (Hostile > 0 ? $" (synthetic, hostile {Hostile})" : " (synthetic)"), Fx = c.Fx, Tech = c.Tech, Pass = c.Pass, Vertices = c.Vertices, Indices = c.Indices, Topology = c.Topology, States = c.States, Targets = c.Targets, Depth = c.Depth, Clear = c.Clear, Viewport = c.Viewport, StencilFirst = c.StencilFirst };
        foreach (var (n, t) in c.Textures) s.Textures[n] = n == "BRDF" ? t : Noise(n, t.Width, t.Height, t.Format);
        if (c.Initial is not null) s.Initial = [.. c.Targets.Select(t => Noise("", t.W, t.H, t.F).Data)];
        if (s.StencilFirst is { } f) s.StencilFirst = new Case { Name = f.Name, Fx = f.Fx, Tech = f.Tech, Pass = f.Pass, Vertices = f.Vertices, Topology = f.Topology, States = f.States, Targets = f.Targets, Textures = f.Textures, Draws = [new DrawCall { Values = world.For(Runner.Effect12(f.Fx)), Primitives = 2 }] };
        s.Draws.Add(new DrawCall { Values = world.For(Runner.Effect12(c.Fx)), Primitives = c.Draws.Sum(d => d.Primitives) });
        return s;
    }
    /// 1500 random triangles in front of the camera: any normal (also away from the camera, unnormalised, zero), any texture coordinate.
    public Case SyntheticMesh(Case c, float spread = 14)
    {
        var s = Synthetic(c); const int n = 1500; var v = new float[n * 24]; float R(double a) => (float)((_r.NextDouble() * 2 - 1) * a);
        for (var t = 0; t < n; t++)
        {
            float x = R(spread) + 1.5f, y = R(spread) + 9, z = R(spread) - 2, size = _r.Next(6) == 0 ? 8 : 2;
            for (var k = 0; k < 3; k++) { float[] f = [x + R(size), y + R(size), z + R(size), R(1), R(1), R(1), R(3), R(3)]; if (_r.Next(40) == 0) f[3] = f[4] = f[5] = 0; if (_r.Next(10) == 0) (f[3], f[4], f[5]) = (0, 0, _r.Next(2) * 2 - 1); f.CopyTo(v, (t * 3 + k) * 8); }
        }
        s.Vertices = v; s.Indices = [.. Enumerable.Range(0, n * 3).Select(i => (ushort)i)]; s.Draws[0].Primitives = n; s.Textures["DiffuseMap"] = Mips(Noise("", 64, 64, 21));
        return s;
    }
    /// Deliberately not averages of each other, so that a wrong level is seen.
    Tex Mips(Tex t) { var d = t.Data.ToList(); var l = 1; for (var w = t.Width / 2; ; w /= 2, l++) { d.AddRange(Noise("", w, w, t.Format).Data); if (w == 1) return new Tex(t.Width, t.Height, t.Format, l + 1, [.. d]); } }
    /// The same case at a fraction of the size: every n-th pixel of the inputs. Tables up to 256 pixels wide stay.
    public static Case Reduced(Case c, int n)
    {
        const int keep = 256; bool Small(int w, int h) => w <= keep && h <= keep;
        byte[] Less(byte[] d, int w, int h, int format)
        {
            var b = Tex.Bytes(format); var o = new byte[(w / n) * (h / n) * b];
            for (var y = 0; y < h / n; y++) for (var x = 0; x < w / n; x++) Buffer.BlockCopy(d, (y * n * w + x * n) * b, o, (y * (w / n) + x) * b, b);
            return o;
        }
        Tex Reduce(Tex t)
        {
            if (Small(t.Width, t.Height)) return t;
            if (t.Levels == 1) return new Tex(t.Width / n, t.Height / n, t.Format, 1, Less(t.Data, t.Width, t.Height, t.Format));
            int l = 0, at = 0; for (; !Small(t.Width >> l, t.Height >> l) && l < t.Levels - 1; l++) at += Math.Max(1, t.Width >> l) * Math.Max(1, t.Height >> l) * Tex.Bytes(t.Format);
            return new Tex(t.Width >> l, t.Height >> l, t.Format, t.Levels - l, t.Data[at..]);
        }
        if (c.StencilFirst is not null) throw new Exception("not needed so far");
        if (c.Initial is not null) c.Initial = [.. c.Initial.Zip(c.Targets, (d, t) => Small(t.W, t.H) ? d : Less(d, t.W, t.H, t.F))];
        c.Targets = [.. c.Targets.Select(t => Small(t.W, t.H) ? t : (t.W / n, t.H / n, t.F))];
        foreach (var name in c.Textures.Keys.ToArray()) c.Textures[name] = Reduce(c.Textures[name]);
        c.Recorded = []; c.RecordedEvent = -1; c.Name += $" 1/{n}"; return c;
    }
}
