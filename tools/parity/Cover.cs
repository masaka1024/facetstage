using System.Collections.Concurrent;
using System.Diagnostics;
using FacetStage.Fx;

/// All passes of ray-mmd: how long compiling takes, and what fails.
static class Cover
{
    public static int Run()
    {
        var cache = new ShaderCache(Path.Combine(Program.Out, "cover", Guid.NewGuid().ToString("N"))); var watch = Stopwatch.StartNew(); var failed = 0; var distinct = new ConcurrentDictionary<string, FxEffect>();
        var files = Directory.EnumerateFiles(Cases.Ray, "*.fx", SearchOption.AllDirectories).Where(f => f.EndsWith(".fx", StringComparison.OrdinalIgnoreCase)).ToArray();
        Parallel.ForEach(files, f => { var e = FxEffect.Load(f); distinct.TryAdd(e.Identity, e); });
        var read = watch.Elapsed; var passes = distinct.Values.SelectMany(e => e.Techniques.SelectMany(t => t.Passes).Select(p => (e, p))).ToArray();
        foreach (var time in new[] { "first", "from the cache" })
        {
            var from = watch.Elapsed; var built = new ConcurrentBag<string>(); var fail = new ConcurrentBag<string>();
            Parallel.ForEach(Partitioner.Create(passes, EnumerablePartitionerOptions.NoBuffering), x => { try { built.Add(PassBridge.Compile(x.e, x.p, cache, Runner.Compiler).Identity); } catch (FxException q) { fail.Add(q.Message); } });
            Program.Log($"{time}: {files.Length} files read in {read.TotalSeconds:F1} s, {built.Count} of {passes.Length} passes, {built.Distinct().Count()} distinct pairs, {(watch.Elapsed - from).TotalSeconds:F1} s"); foreach (var f in fail.Take(10)) Program.Log("FAIL " + f); failed += fail.Count;
        }
        if (Directory.Exists(cache.Folder)) Directory.Delete(cache.Folder, true);
        if (passes.Length == 0) Program.Log("FAIL no passes in " + Cases.Ray); return failed > 0 || passes.Length == 0 ? 1 : 0;
    }
}
