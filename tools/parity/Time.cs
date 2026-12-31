using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;
using Vortice.Direct3D12;

static partial class Runner
{
    /// GPU milliseconds of one full-screen draw. Both sides take turns; the median counts.
    public static void Time(Gpu gpu, Case c)
    {
        const int draws = 40, rounds = 41; var fx9 = Effect9(c.Fx); var fx12 = Effect12(c.Fx); var pass = fx12.Techniques.Single(t => t.Name == c.Tech).Passes.Single(p => p.Name == c.Pass); var d = c.Draws[0];
        var t9 = c.Textures.ToDictionary(t => t.Key, t => Dx9.Texture(t.Value)); var t12 = c.Textures.ToDictionary(t => t.Key, t => Dx12.Texture(gpu, t.Value));
        foreach (var p in Params9[fx9]) if (p.Class == 4 && p.Type is >= 5 and <= 9) Dx9.SetTexture(fx9, p.Name, t9.GetValueOrDefault(p.Name)); else if (p.Numeric && d.Values.TryGetValue(p.Name, out var v)) Dx9.Set(fx9, p, v);
        var r9 = c.Targets.Select(t => Dx9.Target(t.W, t.H, t.F)).ToArray(); var r12 = c.Targets.Select(t => gpu.CreateTarget(t.W, t.H, Dx12.Format(t.F))).ToArray(); var (w, h, _) = c.Targets[0];
        string[] modes = ["DX12"]; var pair = PassBridge.Compile(fx12, pass, Cache, Compiler);
        using var queue = gpu.Device.CreateCommandQueue<ID3D12CommandQueue>(new CommandQueueDescription(CommandListType.Direct)); queue.GetTimestampFrequency(out ulong frequency).CheckError();
        using var heap = gpu.Device.CreateQueryHeap<ID3D12QueryHeap>(new QueryHeapDescription(QueryHeapType.Timestamp, 2)); using var back = gpu.Device.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer(16), ResourceStates.CopyDest);
        var all = modes.Append("D3D9").ToDictionary(m => m, _ => new List<double>()); var states = pass.RenderStates.Apply(ToStates(c.States));
        for (var round = 0; round < rounds; round++)
        {
            foreach (var m in modes)
            {
                gpu.Submit(x =>
                {
                    x.SetTargets(null, r12); x.SetViewport(0, 0, w, h); x.SetPipeline(pair, states, Dx12.Layout); x.SetVertices<float>(c.Vertices); if (c.Indices is not null) x.SetIndices(c.Indices);
                    foreach (var s in pair.Textures) { x.SetTexture(s.Stage, s.TextureRegister, t12.GetValueOrDefault(s.Texture), s.States.SrgbTexture); x.SetSampler(s.Stage, s.SamplerRegister, s.States); }
                    if (pair.HasAlphaTest) x.SetConstants(ShaderStage.Pixel, PassBridge.AlphaTestRegister, PassBridge.AlphaTestConstants(states));
                    foreach (var (stage, layout) in new[] { (ShaderStage.Vertex, pair.VsConstants), (ShaderStage.Pixel, pair.PsConstants) }) { var b = layout.CreateValues(); foreach (var e in layout.Entries) if (d.Values.TryGetValue(e.Name, out var v)) e.Write(b, v); if (layout.Size > 0) x.SetConstants(stage, layout.Register, b.Finish()); }
                    void One() { if (c.Indices is null) x.Draw((PrimitiveTopology)c.Topology, c.Topology == 6 ? d.Primitives + 2 : d.Primitives * 3); else x.DrawIndexed(PrimitiveTopology.TriangleList, d.Primitives * 3, d.Start); }
                    One(); x.List.EndQuery(heap, QueryType.Timestamp, 0); for (var i = 0; i < draws; i++) One(); x.List.EndQuery(heap, QueryType.Timestamp, 1); x.List.ResolveQueryData(heap, QueryType.Timestamp, 0, 2, back, 0);
                });
                gpu.ReadBack(r12[0]); unsafe { void* p; back.Map(0, &p).CheckError(); var q = (ulong*)p; all[m].Add((q[1] - q[0]) * 1000.0 / frequency / draws); back.Unmap(0); }
            }
            Dx9.Targets(r9, 0, [0, 0, w, h]); Dx9.RefRepeat(draws); Dx9.Draw(fx9, c.Tech, c.Pass, StateArray(c.States), c.Vertices, c.Indices, d.Start, d.Primitives, c.Topology, null, null, null); Dx9.RefRepeat(0); if (Dx9.RefMs() > 0) all["D3D9"].Add(Dx9.RefMs());
        }
        double Median(List<double> l) { l.Sort(); return l.Count == 0 ? -1 : l[l.Count / 2]; }
        var one = Median(all[modes[0]]); Program.Log($"TIME {c.Name}: " + string.Join("  ", all.Select(p => $"{p.Key} {Median(p.Value):F4} ms x{Median(p.Value) / one:F3} [{p.Value[p.Value.Count / 10]:F4}..{p.Value[p.Value.Count * 9 / 10]:F4}]")));
        foreach (var t in t9.Values.Concat(r9)) Dx9.Release(t); foreach (var t in t12.Values.Concat(r12)) t.Dispose();
    }
}
