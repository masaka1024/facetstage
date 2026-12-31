using FacetStage.Fx;

namespace FacetStage.Tests;

public class ShaderCacheTests
{
    private const string Key = "AB0123";

    private const string Effect = """
        float4 VS(float4 p : POSITION) : POSITION { return p; }
        float4 PS(uniform float a) : COLOR { return a; }
        technique T {
          pass One { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(1); }
          pass Two { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(2); }
        }
        """;

    private static string[] Entries(ShaderCache cache) =>
        Directory.Exists(cache.Folder) ? Directory.GetFiles(cache.Folder, "*", SearchOption.AllDirectories) : [];

    [Fact]
    public void Cache_IsUsedAndSharedBetweenEqualShaders()
    {
        using var files = new FxFiles();
        var effect = files.Load(Effect);
        var passes = effect.Techniques[0].Passes;
        var one = PassBridge.Compile(effect, passes[0], files.Cache);
        Assert.Equal(3, Entries(files.Cache).Length);
        var two = PassBridge.Compile(effect, passes[1], files.Cache);
        Assert.Equal(5, Entries(files.Cache).Length);
        Assert.NotEqual(one.Identity, two.Identity);

        // Another file and other lines, but the same shaders.
        var moved = FxEffect.Load(files.Write("moved.fx", "// comment\n\n" + Effect.Replace("pass One", "pass Uno")));
        Assert.Equal(one.Identity, PassBridge.Compile(moved, moved.Techniques[0].Passes[0], files.Cache).Identity);
        Assert.Equal(5, Entries(files.Cache).Length);
        Assert.False(effect.Identity == moved.Identity);
    }

    [Fact]
    public void Cache_CorruptEntry_IsRebuilt()
    {
        using var files = new FxFiles();
        var effect = files.Load(Effect);
        var pass = effect.Techniques[0].Passes[0];
        var expected = PassBridge.Compile(effect, pass, files.Cache).Identity;
        var entries = Entries(files.Cache);
        var good = entries.ToDictionary(path => path, File.ReadAllBytes);
        Func<byte[], byte[]>[] damages =
        [
            bytes => [],
            bytes => bytes[..20],
            bytes => bytes[..^1],
            bytes => [.. bytes[..^1], (byte)(bytes[^1] ^ 1)],
            bytes => [(byte)(bytes[0] ^ 1), .. bytes[1..]],
            bytes => new byte[bytes.Length],
        ];
        foreach (var damage in damages)
        {
            foreach (var (path, bytes) in good)
            {
                File.WriteAllBytes(path, damage(bytes));
            }

            Assert.Equal(expected, PassBridge.Compile(effect, pass, files.Cache).Identity);
            Assert.All(good, pair => Assert.Equal(pair.Value, File.ReadAllBytes(pair.Key)));
        }

        Assert.Equal(entries.Order(), Entries(files.Cache).Order());
    }

    [Fact]
    public void Cache_WorksWithoutAFolder()
    {
        // The folder cannot be made, because there is a file of that name.
        using var files = new FxFiles();
        var cache = new ShaderCache(Path.Combine(files.Write("occupied", ""), "cache"));
        var effect = files.Load(Effect);
        Assert.NotEmpty(PassBridge.Compile(effect, effect.Techniques[0].Passes[0], cache).Vs);
        Assert.Equal([1], cache.Get(Key, () => [1]));
        Assert.Equal([2], cache.Get(Key, () => [2]));
    }

    [Fact]
    public void Cache_EntryInUse_IsNoProblem()
    {
        using var files = new FxFiles();
        files.Cache.Get(Key, () => [1]);
        using (new FileStream(files.Cache.FileOf(Key), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal([2], files.Cache.Get(Key, () => [2]));
        }

        Assert.Equal([1], files.Cache.Get(Key, () => [3]));
        Assert.Single(Entries(files.Cache));
    }

    [Fact]
    public void Cache_FailuresAreNotStored()
    {
        using var files = new FxFiles();
        Assert.Throws<FormatException>(() => files.Cache.Get(Key, () => throw new FormatException()));
        Assert.Equal([1], files.Cache.Get(Key, () => [1]));
    }

    [Fact]
    public void Cache_SharedFailure_KeepsOwnMessage()
    {
        using var files = new FxFiles();
        using var entered = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var first = Task.Run(() => files.Cache.Get(Key, () =>
        {
            entered.Set();
            go.Wait();
            throw new FormatException("first");
        }));
        entered.Wait(TestContext.Current.CancellationToken);
        var second = Task.Run(() => files.Cache.Get(Key, () => throw new FormatException("second")));
        Thread.Sleep(50);
        go.Set();
        Assert.Equal("first", Assert.Throws<FormatException>(() => first.GetAwaiter().GetResult()).Message);
        Assert.Equal("second", Assert.Throws<FormatException>(() => second.GetAwaiter().GetResult()).Message);
    }

    [Fact]
    public void Cache_ManyThreadsAndInstances()
    {
        // Separate objects for one folder behave like separate programs.
        using var files = new FxFiles();
        var caches = Enumerable.Range(0, 4).Select(_ => new ShaderCache(files.Cache.Folder)).ToArray();
        var made = 0;
        Parallel.For(0, 2000, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
        {
            var value = (byte)(i % 10);
            var bytes = caches[i % 4].Get($"{value:X6}", () =>
            {
                Interlocked.Increment(ref made);
                return Enumerable.Repeat(value, 10_000).ToArray();
            });
            Assert.True(bytes.Length == 10_000 && bytes.All(b => b == value));
        });
        Assert.Equal(10, Entries(files.Cache).Length);
        Assert.InRange(made, 10, 1000);
    }
}
