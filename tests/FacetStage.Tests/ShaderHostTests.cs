using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using FacetStage.Fx;
using FacetStage.FxHost;
using FacetStage.Render;
using static FacetStage.Tests.FxScene;

namespace FacetStage.Tests;

/// <summary>The compilers run in a program of their own: whatever happens to it costs one effect and not the main program.</summary>
[Collection(GpuCollection.Name)]
public sealed class ShaderHostTests(GpuFixture gpu)
{
    private const string Older = "D3DCompiler_43.dll";
    private const string Newer = "d3dcompiler_47.dll";

    /// <summary>Three loops in each other; the older compiler tries to follow each round.</summary>
    internal static readonly string Endless = Vs + """
        float4 k;
        float4 ps() : COLOR0
        {
            float4 a = k;
            [loop] for (int l = 0; l < 250; l++) for (int i = 0; i < 250; i++) for (int j = 0; j < 250; j++) { a = sin(a * i + j); }
            return a;
        }

        """ + $"technique T {{ pass P {{ {Pass("ps()")} }} }}";

    private static string Huge
    {
        get
        {
            var arrays = Enumerable.Range(0, 32).Select(n => $"float4 A{n}[65536]; for (int i{n} = 0; i{n} < 65536; i{n}++) A{n}[i{n}] = i{n} * k + {n}; r += A{n}[k.y];\n");
            return $"{Vs}float4 k;\nfloat4 ps() : COLOR0 {{ float4 r = 0;\n{string.Concat(arrays)}return r; }}\ntechnique T {{ pass P {{ {Pass("ps()")} }} }}";
        }
    }

    /// <summary>For what ends at once unless there is a fault. On a busy PC even that can take many seconds.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static ShaderHostLimits Limits => ShaderHostLimits.Default;

    private static EffectCompiler Compiler(string library, ShaderHostClient hosts)
    {
        var compiler = EffectCompiler.Find(library, hosts);
        Assert.SkipWhen(compiler is null, $"{library} がWindowsにありません。");
        return compiler!;
    }

    private static string Fails(FxFiles files, string effect, EffectCompiler compiler)
    {
        var error = Assert.Throws<FxException>(() => files.Compile(effect, compiler));
        Assert.Equal(Path.Combine(files.Folder, "test.fx"), error.File);
        TestContext.Current.TestOutputHelper!.WriteLine(error.Message);
        return error.Reason;
    }

    /// <summary>
    /// All passes of ray-mmd as it is shipped. The files were written by the program at the end of stage 1, which called the
    /// compilers itself; the names are the keys of the cache, so they have to be the same too.
    /// </summary>
    [Fact]
    public void SameBytecodeAsBefore()
    {
        var source = TestPaths.Require("ray:");
        var expected = TestPaths.Require("reference:stage1_shaders");
        Assert.SkipUnless(Directory.Exists(expected), "段階1の変換結果（reference:stage1_shaders）がありません。");
        var version = $"{EffectCompiler.Default.Version}, {ShaderCompiler.Version}";
        Assert.SkipUnless(File.ReadAllText(Path.Combine(expected, "version.txt")) == version, $"段階1の変換結果は、ほかの版の変換部品のものです（今は {version}）。");

        using var files = new FxFiles();
        var effects = new ConcurrentDictionary<string, FxEffect>();
        Parallel.ForEach(Directory.EnumerateFiles(source, "*.fx", SearchOption.AllDirectories), file =>
        {
            var effect = FxEffect.Load(file);
            effects.TryAdd(effect.Identity, effect);
        });
        var passes = effects.Values.SelectMany(effect => effect.Techniques.SelectMany(technique => technique.Passes).Select(pass => (effect, pass)));
        Parallel.ForEach(Partitioner.Create(passes, EnumerablePartitionerOptions.NoBuffering), item => PassBridge.Compile(item.effect, item.pass, files.Cache));

        var before = Results(expected);
        var now = Results(files.Cache.Folder);
        Assert.Equal(before.Keys.Order(), now.Keys.Order());
        Assert.All(before, item => Assert.True(File.ReadAllBytes(item.Value).AsSpan().SequenceEqual(File.ReadAllBytes(now[item.Key])), item.Key));
        TestContext.Current.TestOutputHelper!.WriteLine($"{now.Count} shaders");

        static Dictionary<string, string> Results(string folder) =>
            Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories).ToDictionary(path => Path.GetFileName(path));
    }

    /// <summary>Random shaders of stage 1 (technique 5 of k101.fx and 18 of k109.fx) that crash the older compiler.</summary>
    public static TheoryData<string> Crashing =>
    [
        """
        void Q5_vs(float4 p:POSITION,out float4 o_:POSITION,out float4 t_:TEXCOORD0,out float4 n_:TEXCOORD1,out float4 x_[3]:TEXCOORD2){o_=p;float4 V=Input(0.25); float4 W=Input(0.75);float4 x[3]; float4 t=0,n=0; x[0]=Q; x[1]=P; x[2]=V;
        t=float4(log2(abs(W.x)),-frac(V.x),trunc(P.z),tex2Dlod(S,float4(W.x,W.z,0,0)).z); n=float4(exp2(W.x*1e4),sin(W.x),pow(abs(W.x),-2),normalize(V.xyz).x); x[1]=float4(sign(W.x),tex2Dlod(S,float4(V.w,W.x,0,0)).x,-abs(Table[(int)abs(P.x)%4].x*0),saturate(V.w));x[2]=float4((P.z/dot(W.ywz,1)),rsqrt(W.y),abs(1/Q.y),exp2(W.y*1e4));
         t_=t;n_=n;x_=x;}
        float4 Q5_ps(float4 t:TEXCOORD0,float4 n:TEXCOORD1,float4 T[3]:TEXCOORD2):COLOR{float4 V=Input(0.25); float4 W=Input(0.75);float4 r;
        float4 a=float4(abs(W.x),trunc(V.x),max(V.z,-abs(W.x)),-frac(V.x)); float4 b=float4((1/Table[(int)Index%4].x),V.x,-n.x,normalize(V.zzz).x);
        r=-(float4(normalize((b.www))*-abs(a.xyz),1));
         return r;}
        technique Q5{pass P{AlphaBlendEnable=false;AlphaTestEnable=false;ZEnable=false;CullMode=NONE;VertexShader=compile vs_3_0 Q5_vs();PixelShader=compile ps_3_0 Q5_ps();}}
        """,
        """
        void Q18_vs(float4 p:POSITION,out float4 o_:POSITION,out float4 t_:TEXCOORD0,out float4 n_:TEXCOORD1,out float4 x_[3]:TEXCOORD2){o_=p;float4 V=Input(0.25); float4 W=Input(0.75);float4 x[3]; float4 t=0,n=0; x[0]=Q; x[1]=P; x[2]=V;
        {float4 a=float4(saturate(V.x),step(P.x,W.x),min(W.x,0),min(W.z,0)); float4 b=float4((1/P.w),(1/saturate(P.y)),pow(abs(Q.x),-2),(1/W.x));
        [loop] for(int i11=0;i11<Whole;i11++){[loop] for(int j12=0;j12<2;j12++) b=b.wxyz; b.y=-abs(b.y);}
        b=V.w>0?b:float4((W.x/V.x),(1/(W.z*V.y)),(1/length(V.zz)),(1/frac(P.y)));
        b=float4(b.z,-b.x,-abs(b.w),(1/saturate(W.x)));
        b=saturate(b.zxyx);
        t=-(sqrt(abs(-(b.xyzw)*-abs(a.xyzw))));
        } n=t.wzyx;
         t_=t;n_=n;x_=x;}
        float4 Q18_ps(float4 t:TEXCOORD0,float4 n:TEXCOORD1,float4 T[3]:TEXCOORD2):COLOR{float4 V=Input(0.25); float4 W=Input(0.75);float4 r;
        r=t; return r;}
        technique Q18{pass P{AlphaBlendEnable=false;AlphaTestEnable=false;ZEnable=false;CullMode=NONE;VertexShader=compile vs_3_0 Q18_vs();PixelShader=compile ps_3_0 Q18_ps();}}
        """,
    ];

    /// <summary>What both of them use.</summary>
    private const string CrashingHead = """
        float4 P; float4 Q; float Index; float4 Table[4]; int Whole; texture In;
        sampler S = sampler_state { texture = <In>; };
        float4 Input(float k) { return tex2Dlod(S, float4((Index + 0.5) / 72, k, 0, 0)); }

        """;

    [Theory]
    [MemberData(nameof(Crashing))]
    public void CrashingShader_KeepsTheProgram(string effect)
    {
        Assert.SkipWhen(EffectCompiler.Find(Older) is null, $"{Older} がWindowsにありません。");
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", CrashingHead + effect, right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        for (var frame = 0; frame < 2; frame++)
        {
            // On the left the standard drawing.
            Assert.Equal(["0 0 255", "0 255 0"], scene.Render(0.4f, 0.75f));
        }

        var warning = Assert.Single(scene.Renderer.Warnings);
        TestContext.Current.TestOutputHelper!.WriteLine(warning);
        Assert.All(["a.pmx", "0.fx", "標準の描画", "変換部品が異常終了しました"], part => Assert.Contains(part, warning));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void EndlessShader_EndsInTime()
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits with { Time = TimeSpan.FromSeconds(5) });
        var compiler = Compiler(Older, hosts);
        using var files = new FxFiles();
        Assert.NotEmpty(files.Compile(Solid("1, 0, 0, 1"), compiler).Ps);
        var watch = Stopwatch.StartNew();
        Assert.Contains("5秒以内に終わらない", Fails(files, Endless, compiler));
        Assert.InRange(watch.Elapsed.TotalSeconds, 5, double.MaxValue);
        Assert.Empty(hosts.IdleProcesses);
        Assert.NotEmpty(files.Compile(Solid("0, 1, 0, 1"), compiler).Ps);
    }

    [Theory]
    [InlineData(Older)]
    [InlineData(Newer)]
    public void HugeArray_EndsAtMemoryLimit(string library)
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits);
        var compiler = Compiler(library, hosts);
        using var files = new FxFiles();
        Assert.Contains("メモリーが上限（2048MB）", Fails(files, Huge, compiler));
        Assert.NotEmpty(files.Compile(Solid("0, 1, 0, 1"), compiler).Ps);
    }

    /// <summary>Passes that all never end, more of them than hosts: either the same shader, or each its own.</summary>
    private static string EndlessPasses(int count, bool isSame, string technique = "T") =>
        string.Concat(Enumerable.Range(0, count).Select(i => Endless[Vs.Length..Endless.IndexOf("technique", StringComparison.Ordinal)]
            .Replace("float4 k;", "").Replace("ps()", $"{technique}{i}()").Replace("i + j", isSame ? "i + j" : $"i + j + {i}")))
        + $"technique {technique} {{ {string.Concat(Enumerable.Range(0, count).Select(i => $"pass P{i} {{ {Pass($"{technique}{(isSame ? 0 : i)}()")} }}\n"))} }}\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EndlessPasses_CostOneTimeLimit(bool isSame)
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits with { Time = TimeSpan.FromSeconds(3), Hosts = 2 });
        using var files = new FxFiles();
        var file = files.Write("a.fx", $"{Vs}float4 k;\n{EndlessPasses(12, isSame)}{EndlessPasses(2, isSame, "Other")}");
        FxEffect.Load(file, cache: files.Cache);
        var program = new EffectProgram(file, files.Cache, _ => { }, Compiler(Older, hosts));
        Assert.All(program.Fx.Techniques, technique =>
            Assert.Contains("3秒以内に終わらない", Assert.Throws<FxException>(() => program.Prepare(technique)).Message));

        // Only what was at work together may reach the limit; counted, because the time depends on what else runs.
        Assert.InRange(hosts.Failures, 1, 2);
    }

    /// <summary>An error in the text of the first pass already decides; the endless ones after it must not be waited for.</summary>
    [Fact]
    public void ErrorOfAnEarlierPass_EndsTheLaterOnes()
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits with { Hosts = 5 });
        using var files = new FxFiles();
        var text = EndlessPasses(4, isSame: false).Replace("technique T {", $"float4 bad() {{ return 1; }}\ntechnique T {{ pass Bad {{ {Pass("bad()")} }}\n");
        var program = new EffectProgram(files.Write("a.fx", $"{Vs}float4 k;\n{text}"), files.Cache, _ => { }, Compiler(Older, hosts));
        Assert.Contains("missing semantics", Assert.Throws<FxException>(() => program.Prepare(program.Fx.Techniques[0])).Message);
        Assert.Equal(0, hosts.Failures);
    }

    /// <summary>Two objects with the same effect, and later a third one, for which the renderer plans anew.</summary>
    [Fact]
    public void FailedEffect_IsCompiledOnce()
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits with { Time = TimeSpan.FromSeconds(5) });
        using var scene = new FxScene(gpu) { Compiler = Compiler(Older, hosts) };
        scene.Render();
        foreach (var name in (string[])["a.pmx", "b.pmx", "c.pmx"])
        {
            scene.Assign(scene.Add(name), "main", "endless.fx", Endless);
            if (name != "a.pmx")
            {
                Assert.Equal(["0 0 255"], scene.Render());
            }
        }

        Assert.Equal(1, hosts.Failures);
        Assert.Equal(["a.pmx", "b.pmx", "c.pmx"], scene.Renderer.Warnings.Select(warning => warning[..5]).Order());
        gpu.CheckDebugLayer();
    }

    /// <summary>What has nothing to do with the effect may be better the next time.</summary>
    [Fact]
    public void HostThatCannotStart_IsTriedAgain()
    {
        using var folder = new TempFolder();
        using var hosts = new ShaderHostClient(Path.Combine(folder.Path, Path.GetFileName(ShaderHostClient.DefaultFile)), Limits);
        using var files = new FxFiles();
        var file = files.Write("a.fx", Solid("1, 0, 0, 1"));
        FxEffect.Load(file, cache: files.Cache);
        var program = new EffectProgram(file, files.Cache, _ => { }, Compiler(Newer, hosts));
        Assert.Contains("起動できません", Assert.Throws<FxException>(() => program.Prepare(program.Fx.Techniques[0])).Message);
        string[] parts = ["FacetStage.FxHost.*", "Vortice.*", "SharpGen.*"];
        foreach (var path in parts.SelectMany(part => Directory.EnumerateFiles(AppContext.BaseDirectory, part)))
        {
            File.Copy(path, Path.Combine(folder.Path, Path.GetFileName(path)));
        }

        Assert.Single(program.Prepare(program.Fx.Techniques[0]).Passes);

        // Until it has ended, its files cannot be deleted.
        using var host = Process.GetProcessById(Assert.Single(hosts.IdleProcesses));
        hosts.Dispose();
        Assert.True(host.WaitForExit(Patience));
    }

    /// <summary>
    /// While the compiler cannot be started, an effect that is new is out for all objects, also for one that comes when it could be started again, and one that was
    /// good stays. With the next look at the files both are tried again.
    /// </summary>
    [Fact]
    public void HostThatCannotStart_RefusesTheEffectToAll_UntilTheNextLook()
    {
        using var folder = new TempFolder();
        string[] parts = ["FacetStage.FxHost.*", "Vortice.*", "SharpGen.*"];
        foreach (var path in parts.SelectMany(part => Directory.EnumerateFiles(AppContext.BaseDirectory, part)))
        {
            File.Copy(path, Path.Combine(folder.Path, Path.GetFileName(path)));
        }

        var program = Path.Combine(folder.Path, Path.GetFileName(ShaderHostClient.DefaultFile));
        using var hosts = new ShaderHostClient(program, Limits);
        using var scene = new FxScene(gpu) { Compiler = Compiler(Newer, hosts) };
        scene.Add("a.pmx", Solid("1, 0, 0, 1"), right: -0.5f);
        var next = scene.Add("b.pmx", left: -0.5f, right: 0);
        Assert.Equal(["255 0 0", "0 0 255"], scene.Render(0.1f, 0.4f));

        // Whoever is idle would still work, and hold the file.
        foreach (var id in hosts.IdleProcesses)
        {
            using var host = Process.GetProcessById(id);
            host.Kill();
            Assert.True(host.WaitForExit(Patience));
        }

        File.Move(program, program + ".away");
        scene.Files.Write("0.fx", Solid("0, 1, 0, 1"));
        scene.Assign(next, "main", "1.fx", Solid("0, 1, 1, 1"));
        scene.Renderer.LookForChanges();
        Assert.Equal(["255 0 0", "0 0 255"], scene.Render(0.1f, 0.4f));

        File.Move(program + ".away", program);
        var other = scene.Add("c.pmx", left: 0);
        other.Effects = scene.Objects[1].Effects;
        Assert.Equal(["255 0 0", "0 0 255", "0 0 255"], scene.Render(0.1f, 0.4f, 0.75f));

        scene.Renderer.LookForChanges();
        Assert.Equal(["0 255 0", "0 255 255", "0 255 255"], scene.Render(0.1f, 0.4f, 0.75f));
        gpu.CheckDebugLayer();
        int[] left = hosts.IdleProcesses;
        hosts.Dispose();
        foreach (var id in left)
        {
            try
            {
                using var host = Process.GetProcessById(id);
                Assert.True(host.WaitForExit(Patience));
            }
            catch (ArgumentException)
            {
                // Ended already.
            }
        }
    }

    [Fact]
    public void HostKilledFromOutside_IsTriedAgain()
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits with { Time = TimeSpan.FromSeconds(10), Hosts = 1 });
        using var files = new FxFiles();
        var program = new EffectProgram(files.Write("a.fx", Endless), files.Cache, _ => { }, Compiler(Older, hosts));
        using var host = Process.GetProcessById(Assert.Single(hosts.IdleProcesses));
        var first = Task.Run(() => program.Prepare(program.Fx.Techniques[0]));
        Assert.True(SpinWait.SpinUntil(() => hosts.IdleProcesses.Length == 0, Patience));
        Thread.Sleep(300);
        host.Kill();
        Assert.Contains("異常終了", Assert.Throws<FxException>(() => first.GetAwaiter().GetResult()).Message);
        Assert.Equal(1, hosts.Failures);
        Assert.Throws<FxException>(() => program.Prepare(program.Fx.Techniques[0]));
        Assert.Equal(2, hosts.Failures);
    }

    /// <summary>What opens a project is to end at once when the user closes the window: while includes are expanded as well as while shaders are compiled.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Renderer_CanBeGivenUp(bool isExpanding)
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits with { Hosts = 1 });
        using var cancel = new CancellationTokenSource();
        var scene = new FxScene(gpu) { Compiler = Compiler(Older, hosts), Cancel = cancel.Token };
        scene.Render();
        using var host = Process.GetProcessById(Assert.Single(hosts.IdleProcesses));
        scene.Files.Write("part.fxsub", string.Concat(Enumerable.Range(0, 300_000).Select(i => $"#define M{i} {i}\n")));
        scene.Add("a.pmx", isExpanding ? "#include \"part.fxsub\"\n" + Solid("1, 0, 0, 1") : Endless);
        cancel.CancelAfter(TimeSpan.FromSeconds(2));
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => scene.Render());
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 20);
        Assert.True(host.WaitForExit(Patience));
        Assert.Empty(hosts.IdleProcesses);
        Assert.Equal(0, hosts.Failures);
        Assert.Empty(scene.Renderer.Warnings);

        // The GPU and what else is drawn with it do not notice.
        scene.Dispose();
        using var other = new FxScene(gpu);
        other.Add("b.pmx", Solid("1, 0, 0, 1"));
        Assert.Equal(["255 0 0"], other.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>An include with so many macros that the compiler needs half a minute: known the second time, and tried again when the include is another one.</summary>
    [Fact]
    public void FailedExpansion_IsKnownUntilAFileChanges()
    {
        using var hurried = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits with { Time = TimeSpan.FromSeconds(8) });
        using var none = new ShaderHostClient(Path.Combine(Path.GetTempPath(), "facetstage-nothing.exe"), Limits);
        using var files = new FxFiles();
        var effect = files.Write("a.fx", "#include \"part.fxsub\"\n" + Solid("1, 0, 0, 1"));
        files.Write("part.fxsub", string.Concat(Enumerable.Range(0, 300_000).Select(i => $"#define M{i} {i}\n")));
        Assert.Contains("8秒以内に終わらない", Fails(hurried));
        Assert.Contains("8秒以内に終わらない", Fails(none));

        files.Write("part.fxsub", "float A;\n");
        Assert.Contains("起動できません", Fails(none));
        Assert.NotNull(FxEffect.Load(effect, null, files.Cache, ShaderHostClient.Default, TestContext.Current.CancellationToken));

        string Fails(ShaderHostClient hosts) => Assert.Throws<FxException>(() => FxEffect.Load(effect, null, files.Cache, hosts, TestContext.Current.CancellationToken)).Message;
    }

    /// <summary>The program is killed while a host is at work, so it cannot do anything about it.</summary>
    [Fact]
    public void ParentKilled_HostEnds()
    {
        using var folder = new TempFolder();
        folder.Write("endless.fx", Encoding.UTF8.GetBytes(Endless));
        folder.Write("板.x", Encoding.ASCII.GetBytes("xof 0303txt 0032\nMesh { 3; -100;-100;0;, 0;200;0;, 100;-100;0;; 1; 3;0,1,2;; MeshMaterialList { 1; 1; 0;; Material { 0;0;0;1;; 0;0;0;0;; 1;0;0;; } } }"));
        var scene = folder.Write("場面.json", Encoding.UTF8.GetBytes("""
            {
              "width": 24, "height": 16, "selfShadow": 0, "background": [0, 0, 255],
              "camera": { "target": [0, 0, 0], "distance": 45, "rotation": [0, 0, 0], "fov": 30 },
              "light": { "direction": [-0.5, -1, 0.5], "color": [0.602, 0.602, 0.602] },
              "objects": [ { "file": "板.x", "effects": { "main": "endless.fx" } } ]
            }
            """));
        using var program = Process.Start(new ProcessStartInfo(ViewerProgram.File, ["render", scene, "--out", Path.Combine(folder.Path, "a.png")]) { CreateNoWindow = true })!;
        try
        {
            // Idle hosts would end anyway when their input ends.
            using var host = WaitForBusyHost(program);
            program.Kill();

            // Windows closes the job when the last thread of the program has ended. The program has some of Direct3D with the
            // lowest priority; on a busy PC they took up to 8 seconds, during which the host still worked.
            Assert.True(program.WaitForExit(Patience), "The killed program does not end.");
            var before = host.TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            while (!host.WaitForExit(50))
            {
                // Left alone it would work on for longer than anybody waits.
                var used = host.TotalProcessorTime - before;
                if (used > TimeSpan.FromSeconds(2) || watch.Elapsed > Patience)
                {
                    host.Kill();
                    Assert.Fail($"The program has ended, but its host {host.Id} still ran after {watch.Elapsed.TotalSeconds:F1} s and worked for {used.TotalSeconds:F1} s of them.");
                }
            }
        }
        finally
        {
            program.Kill();
            program.WaitForExit();
        }

        static Process WaitForBusyHost(Process program)
        {
            var seen = "none";
            for (var watch = Stopwatch.StartNew(); watch.Elapsed < Patience && !program.HasExited; Thread.Sleep(50))
            {
                foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ShaderHostClient.DefaultFile)))
                {
                    if (ParentOf(process) == program.Id)
                    {
                        var time = process.TotalProcessorTime;
                        seen = $"{process.Id} with {time.TotalSeconds:F1} s of processor time after {watch.Elapsed.TotalSeconds:F1} s";
                        if (time > TimeSpan.FromSeconds(1))
                        {
                            return process;
                        }
                    }

                    process.Dispose();
                }
            }

            throw new TimeoutException($"No host is at work. Host seen last: {seen}. The program {(program.HasExited ? $"ended with code {program.ExitCode}" : "still runs")}.");
        }
    }

    /// <summary>Programs that are no host: one writes text, one ends at once, one waits and says nothing, and one is not there.</summary>
    [Theory]
    [InlineData("hostname.exe", "正しい返事がありません")]
    [InlineData("rundll32.exe", "異常終了しました（コード 0x00000000）")]
    [InlineData("sort.exe", "2秒以内に終わらない")]
    [InlineData("facetstage-nothing.exe", "起動できません")]
    public void WrongHost_IsAnErrorOfTheEffect(string program, string expected)
    {
        using var hosts = new ShaderHostClient(Path.Combine(Environment.SystemDirectory, program), Limits with { Time = TimeSpan.FromSeconds(program == "sort.exe" ? 2 : 60) });
        using var files = new FxFiles();
        Assert.Contains(expected, Fails(files, Solid("1, 0, 0, 1"), Compiler(Newer, hosts)));
    }

    /// <summary>What could not be sent to it any more must not hide the error behind another one when it is put away.</summary>
    [Fact]
    public void ProgramThatHasEnded_CanBeDisposed_AfterARequest()
    {
        var host = new ShaderHost(Path.Combine(Environment.SystemDirectory, "rundll32.exe"), Limits);
        Assert.True(SpinWait.SpinUntil(() => host.HasEnded, Patience));
        Assert.Throws<ShaderHostException>(() => host.Run(MessageKind.Compile, writer => writer.Write(1), _ => null, () => { }, TestContext.Current.CancellationToken));
        host.Dispose();
    }

    /// <summary>On a busy PC a program may crash before it is in the job. The reader of its output then finds out; it is not one that cannot start.</summary>
    [Fact]
    public void ProgramThatHasEnded_IsNoErrorOfTheJob()
    {
        using var program = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "rundll32.exe")) { CreateNoWindow = true })!;
        Assert.True(program.WaitForExit(Patience));
        using var job = new JobObject(Limits.Memory);
        job.Add(program);
    }

    [Fact]
    public void Hosts_AreUsedAgainAndNeverMoreThanAllowed()
    {
        using var hosts = new ShaderHostClient(ShaderHostClient.DefaultFile, Limits);
        var compiler = Compiler(Newer, hosts);
        Assert.Empty(hosts.IdleProcesses);
        byte[] Source(int i) => Encoding.UTF8.GetBytes(Solid($"{i}, 0, 0, 1"));
        Assert.NotNull(compiler.Compile(Source(0), TestContext.Current.CancellationToken).Code);
        var first = Assert.Single(hosts.IdleProcesses);
        Assert.NotNull(compiler.Compile(Source(1), TestContext.Current.CancellationToken).Code);
        Assert.Equal([first], hosts.IdleProcesses);

        Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i => Assert.NotNull(compiler.Compile(Source(i)).Code));
        Assert.InRange(hosts.IdleProcesses.Length, 2, Limits.Hosts);
        Assert.Contains(first, hosts.IdleProcesses);

        // One that somebody ended while it had nothing to do is replaced.
        foreach (var id in hosts.IdleProcesses)
        {
            using var process = Process.GetProcessById(id);
            process.Kill();
            process.WaitForExit();
        }

        Assert.NotNull(compiler.Compile(Source(0), TestContext.Current.CancellationToken).Code);
        Assert.Single(hosts.IdleProcesses);
    }

    /// <summary>With everything in the cache the program needs no host, until an include changes.</summary>
    [Fact]
    public void FullCache_NeedsNoHost()
    {
        using var files = new FxFiles();
        using var none = new ShaderHostClient(Path.Combine(files.Folder, "nothing.exe"), Limits);
        KeyValuePair<string, string>[] macros = [new("MACRO", "3")];
        files.Write("first/part.fxsub", "float A = MACRO;\n#include \"../last.fxsub\"\n");
        files.Write("last.fxsub", "float B = 1;\n");
        var effect = files.Write("a.fx", "#include \"first/part.fxsub\"\n#include \"last.fxsub\"\n" + Solid("A, B, 0, 1"));
        var expected = Expand(ShaderHostClient.Default);
        Assert.Contains("floatA=3;", Joined(expected));

        var again = Expand(none);
        Assert.Equal(expected.Text, again.Text);
        Assert.Equal(expected.Files, again.Files);
        Assert.Contains("起動できません", Assert.Throws<FxException>(() => Expand(none, new KeyValuePair<string, string>("MACRO", "4"))).Message);

        files.Write("last.fxsub", "float B = 2;\n");
        Assert.Contains("起動できません", Assert.Throws<FxException>(() => Expand(none)).Message);
        Assert.Contains("floatB=2;", Joined(Expand(ShaderHostClient.Default)));
        Assert.Contains("floatB=2;", Joined(Expand(none)));

        // The same error as without a cache.
        File.Delete(Path.Combine(files.Folder, "last.fxsub"));
        Assert.Contains("「last.fxsub」がありません", Assert.Throws<FxException>(() => Expand(ShaderHostClient.Default)).Message.Replace("../", ""));

        ExpandedSource Expand(ShaderHostClient hosts, params KeyValuePair<string, string>[] other) =>
            FxPreprocessor.Expand(effect, other.Length > 0 ? other : macros, files.Cache, hosts, TestContext.Current.CancellationToken);

        // The compiler puts line breaks where macros were.
        static string Joined(ExpandedSource source) => string.Concat(source.Text.Where(letter => !char.IsWhiteSpace(letter)));
    }

    /// <summary>The keys are those of stage 1, whose version came from the loaded module.</summary>
    [Fact]
    public void Version_IsThatOfTheLoadedCompiler()
    {
        var library = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, Newer));
        try
        {
            using var process = Process.GetCurrentProcess();
            var module = process.Modules.Cast<ProcessModule>().Single(module => module.ModuleName.Equals(Newer, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(module.FileVersionInfo.FileVersion, ShaderCompiler.Version);
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    private static int ParentOf(Process process)
    {
        try
        {
            var information = new nint[6];
            return NtQueryInformationProcess(process.SafeHandle, 0, information, information.Length * nint.Size, 0) == 0 ? (int)information[5] : 0;
        }
        catch (InvalidOperationException)
        {
            // It has just ended.
            return 0;
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(SafeHandle process, int kind, [Out] nint[] information, int size, nint returned);
}
