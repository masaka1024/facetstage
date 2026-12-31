using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Scene;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace FacetStage.Render;

/// <summary>
/// The vertices of one model on the graphics card, which moves them there: once per frame, for everything that draws the model. Holds nothing
/// of a frame that cannot be calculated again, so it can be made anew at any time.
/// </summary>
internal sealed class MeshDeformer : IDisposable
{
    /// <summary>Vertices that one thread group takes; also in deform.hlsl.</summary>
    private const int Group = 64;

    /// <summary>What Direct3D 12 allows in one call.</summary>
    private const int MostGroups = 65535;

    /// <summary>Bytes that the outlines may have more than they need.</summary>
    private const long MostRoom = 16 << 20;

    /// <summary>What morphs change of a vertex: first position and texture coordinate, then the additional ones.</summary>
    private const int FirstExtraUv = 5;

    private readonly Gpu _gpu;
    private readonly ModelData _data;
    private readonly GpuBuffer _rest;
    private readonly GpuBuffer? _spheres, _extraUvs, _morphs;
    private readonly bool _hasTurns;

    /// <summary>The vertex and UV morphs, and the weights that <see cref="_changes"/> were calculated with.</summary>
    private readonly int[] _morphIndices;
    private readonly float[] _weights;

    /// <summary>For each vertex its place among those that a morph changes, or -1.</summary>
    private readonly int[] _places;
    private readonly float[] _changes;

    /// <summary>What the frame needs of outlines, and where in <see cref="_outlines"/>.</summary>
    private readonly Dictionary<(uint Color, float Width), int> _wanted = [];
    private GpuBuffer? _outlines;

    /// <summary>Whether the graphics card does not have the morphs yet as <see cref="_weights"/> says, or not even the vertices.</summary>
    private bool _isStale = true;

    /// <summary>For a model with vertices and indices.</summary>
    /// <exception cref="GpuException"/>
    public MeshDeformer(Gpu gpu, ModelData data)
    {
        (_gpu, _data) = (gpu, data);
        var vertices = data.Vertices;
        _morphIndices = [.. Enumerable.Range(0, data.Morphs.Length).Where(i => data.Morphs[i].Vertices.Length > 0 || data.Morphs[i].Uvs.Length > 0)];
        _weights = new float[_morphIndices.Length];
        _places = new int[vertices.Length];
        var changed = FindChanged();
        var hasExtraUvs = Array.Exists(vertices, vertex => vertex.AddUv1 != default || vertex.AddUv2 != default || vertex.AddUv3 != default || vertex.AddUv4 != default)
            || Array.Exists(data.Morphs, morph => morph.Uvs.Length > 0 && morph.Type != MorphType.Uv);
        Layout = hasExtraUvs ? ObjectMesh.BodyWithUvs : ObjectMesh.Body;
        _changes = new float[changed * ChangeSize];
        _hasTurns = Array.Exists(vertices, vertex => vertex.WeightType is WeightType.Sdef or WeightType.Qdef);

        var spheres = new List<Sphere>();
        RestVertex[] rest = [.. vertices.Select((vertex, i) => Rest(vertex, _places[i], spheres))];
        try
        {
            _rest = gpu.UploadBuffer(rest);
            _spheres = spheres.Count > 0 ? gpu.UploadBuffer(spheres.ToArray()) : null;
            _extraUvs = hasExtraUvs ? gpu.UploadBuffer(vertices.Select(vertex => new ExtraUvs(vertex.AddUv1, vertex.AddUv2, vertex.AddUv3, vertex.AddUv4)).ToArray()) : null;
            _morphs = changed > 0 ? gpu.CreateBuffer((long)_changes.Length * sizeof(float)) : null;
            Indices = gpu.UploadBuffer(data.Indices);
            Vertices = gpu.CreateBuffer((long)vertices.Length * Layout.Stride, true);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>What <see cref="Update"/> has made, in <see cref="Layout"/>.</summary>
    public GpuBuffer Vertices { get; }

    public VertexLayout Layout { get; }

    /// <summary>Those of the model file, 32 bits each.</summary>
    public GpuBuffer Indices { get; }

    /// <summary>For tests, which put wrong numbers into it: the vertices as in the model file.</summary>
    internal GpuBuffer RestVertices => _rest;

    /// <summary>For tests: the outlines of the last frame, one after the other in the order in which they were asked for.</summary>
    internal GpuBuffer? Outlines => _outlines;

    /// <summary>How often the vertices were moved, and how often what the morphs change was sent. For tests.</summary>
    internal int TimesDeformed { get; private set; }

    internal int TimesSent { get; private set; }

    /// <summary>
    /// Records what moves the vertices to where the solved model has them, and forgets the outlines of the frame before. Once per frame, before
    /// anything is drawn. If the recording is dropped, <see cref="NotSent"/> has to be called.
    /// </summary>
    /// <param name="model">Of the same <see cref="ModelData"/>.</param>
    public void Update(CommandContext context, SceneModel model)
    {
        _wanted.Clear();
        var isChanged = CalculateChanges(model.Weights) || _isStale;
        if (isChanged)
        {
            SendChanges(context);
        }

        _isStale = false;
        if (!isChanged && _data.Bones.Length == 0)
        {
            return; // an accessory: it only moves as a whole
        }

        Barrier(context, Vertices, ResourceStates.Common, ResourceStates.UnorderedAccess);
        var list = context.List;
        list.SetComputeRootSignature(_gpu.Deforming.Signature);
        list.SetPipelineState(_gpu.Deforming.Body);
        var views = context.TakeViews(DeformShaders.Views);
        SetStructures<RestVertex>(views[0], _rest);
        SendBones(context, model.Skin, views[1]);
        SetStructures<Sphere>(views[2], _spheres);
        SetStructures<ExtraUvs>(views[3], _extraUvs);
        SetNumbers(views[4], _morphs);
        SetNumbers(views[5], null);
        SetResult(views[DeformShaders.Result], Vertices, 0, Vertices.Size);
        list.SetComputeRootDescriptorTable(DeformShaders.TableParameter, views.Start);
        Dispatch(list, new Job { Stride = Layout.Stride, HasUvs = _extraUvs is null ? 0 : 1 });
        Barrier(context, Vertices, ResourceStates.UnorderedAccess, ResourceStates.VertexAndConstantBuffer | ResourceStates.NonPixelShaderResource);
        context.PipelineWasChanged();
        TimesDeformed++;
    }

    /// <summary>Asks for the vertices of an outline or a ground shadow. After <see cref="Update"/>; each one is made once.</summary>
    /// <param name="color">D3DCOLOR.</param>
    public void WantOutline(uint color, float width) => _wanted.TryAdd((color, width), _wanted.Count);

    /// <summary>Records what makes all that <see cref="WantOutline"/> was asked for, as <see cref="ObjectMesh.Colored"/>.</summary>
    public void MakeOutlines(CommandContext context)
    {
        if (_wanted.Count == 0)
        {
            return;
        }

        if (_outlines is null || _outlines.Size < _wanted.Count * OutlineSize)
        {
            // With room for more, so that a morph that makes more and more colours different does not cost a buffer each time.
            var needed = _wanted.Count * OutlineSize;
            var size = needed + (_outlines is null ? 0 : Math.Min(needed, MostRoom));
            _outlines?.Dispose();
            _outlines = null;
            _outlines = _gpu.CreateBuffer(size, true);
        }

        Barrier(context, _outlines, ResourceStates.Common, ResourceStates.UnorderedAccess);
        var list = context.List;
        list.SetComputeRootSignature(_gpu.Deforming.Signature);
        list.SetPipelineState(_gpu.Deforming.Outline);
        foreach (var ((color, width), place) in _wanted)
        {
            var views = context.TakeViews(DeformShaders.Views);
            SetStructures<RestVertex>(views[0], _rest);
            SetStructures<BoneNumbers>(views[1], null);
            SetStructures<Sphere>(views[2], null);
            SetStructures<ExtraUvs>(views[3], null);
            SetNumbers(views[4], null);
            SetNumbers(views[5], Vertices);
            SetResult(views[DeformShaders.Result], _outlines, place * OutlineSize, OutlineSize);
            list.SetComputeRootDescriptorTable(DeformShaders.TableParameter, views.Start);
            Dispatch(list, new Job { Stride = Layout.Stride, Color = color, Width = width });
        }

        Barrier(context, _outlines, ResourceStates.UnorderedAccess, ResourceStates.VertexAndConstantBuffer);
        context.PipelineWasChanged();
    }

    /// <summary>Sets the vertices and indices for draws; gives what the vertices contain.</summary>
    /// <param name="key">An outline has to be one of those the frame asked for.</param>
    public VertexLayout Set(CommandContext context, MeshKey key)
    {
        if (key.IsColored)
        {
            context.SetMesh(_outlines!.Address + (ulong)(_wanted[(key.Color, key.Width)] * OutlineSize), OutlineSize, Indices);
            return ObjectMesh.Colored;
        }

        context.SetMesh(Vertices.Address, Vertices.Size, Indices);
        return Layout;
    }

    /// <summary>The recording with the last <see cref="Update"/> was dropped, so the graphics card has nothing of it.</summary>
    public void NotSent() => _isStale = true;

    public void Dispose()
    {
        _rest?.Dispose();
        _spheres?.Dispose();
        _extraUvs?.Dispose();
        _morphs?.Dispose();
        _outlines?.Dispose();
        Indices?.Dispose();
        Vertices?.Dispose();
    }

    /// <summary>Numbers for a changed vertex: all of it but the normal, which no morph changes.</summary>
    private int ChangeSize => (Layout.Stride / sizeof(float)) - 3;

    private long OutlineSize => (long)_data.Vertices.Length * ObjectMesh.Colored.Stride;

    /// <summary>Gives each vertex that some morph changes a place; returns how many there are.</summary>
    private int FindChanged()
    {
        Array.Fill(_places, -1);
        var count = 0;
        foreach (var index in _morphIndices)
        {
            foreach (var offset in _data.Morphs[index].Vertices)
            {
                _places[offset.Vertex] = _places[offset.Vertex] < 0 ? count++ : _places[offset.Vertex];
            }

            foreach (var offset in _data.Morphs[index].Uvs)
            {
                _places[offset.Vertex] = _places[offset.Vertex] < 0 ? count++ : _places[offset.Vertex];
            }
        }

        return count;
    }

    /// <summary>True when the weights are others than those of the last call.</summary>
    /// <param name="weights">For each morph of the model.</param>
    private bool CalculateChanges(ReadOnlySpan<float> weights)
    {
        var isChanged = false;
        for (var i = 0; i < _morphIndices.Length; i++)
        {
            isChanged |= _weights[i] != weights[_morphIndices[i]];
            _weights[i] = weights[_morphIndices[i]];
        }

        if (!isChanged)
        {
            return false;
        }

        Array.Clear(_changes);
        var size = ChangeSize;
        for (var i = 0; i < _morphIndices.Length; i++)
        {
            var (morph, weight) = (_data.Morphs[_morphIndices[i]], _weights[i]);
            if (weight == 0)
            {
                continue;
            }

            foreach (var (vertex, offset) in morph.Vertices)
            {
                Add(_changes.AsSpan(_places[vertex] * size, 3), offset * weight);
            }

            var first = morph.Type == MorphType.Uv ? 3 : FirstExtraUv + ((morph.Type - MorphType.Uv1) * 4);
            foreach (var (vertex, offset) in morph.Uvs)
            {
                var numbers = _changes.AsSpan((_places[vertex] * size) + first, morph.Type == MorphType.Uv ? 2 : 4);
                for (var k = 0; k < numbers.Length; k++)
                {
                    numbers[k] += offset[k] * weight;
                }
            }
        }

        return true;

        static void Add(Span<float> numbers, Vector3 more) => (new Vector3(numbers) + more).CopyTo(numbers);
    }

    private void SendChanges(CommandContext context)
    {
        if (_morphs is null)
        {
            return;
        }

        var slice = context.Upload(_changes.Length * sizeof(float), 16);
        MemoryMarshal.AsBytes(_changes.AsSpan()).CopyTo(slice.Bytes);
        Barrier(context, _morphs, ResourceStates.Common, ResourceStates.CopyDest);
        context.List.CopyBufferRegion(_morphs.Resource, 0, slice.Resource, slice.Offset, (ulong)_morphs.Size);
        Barrier(context, _morphs, ResourceStates.CopyDest, ResourceStates.NonPixelShaderResource);
        TimesSent++;
    }

    /// <param name="place">For the view of them. It reaches exactly over the bones, not over what else is in that memory.</param>
    private unsafe void SendBones(CommandContext context, ReadOnlySpan<Matrix4x4> skin, CpuDescriptorHandle place)
    {
        if (skin.IsEmpty)
        {
            SetStructures<BoneNumbers>(place, null);
            return;
        }

        // A view counts from the start of the memory in whole structures.
        var slice = context.Upload(skin.Length * sizeof(BoneNumbers), (uint)sizeof(BoneNumbers));
        var bones = MemoryMarshal.Cast<byte, BoneNumbers>(slice.Bytes);
        for (var i = 0; i < skin.Length; i++)
        {
            ref readonly var m = ref skin[i];
            var (turn, dual) = _hasTurns ? Skinning.DualQuaternion(m) : default;
            bones[i] = new BoneNumbers(
                new Vector4(m.M11, m.M21, m.M31, m.M41), new Vector4(m.M12, m.M22, m.M32, m.M42), new Vector4(m.M13, m.M23, m.M33, m.M43), turn, dual);
        }

        SetStructures<BoneNumbers>(place, slice.Resource, (long)slice.Offset, slice.Bytes.Length);
    }

    private RestVertex Rest(in Vertex vertex, int place, List<Sphere> spheres)
    {
        var bones = (A: Known(vertex.Bone0), B: Known(vertex.Bone1), C: Known(vertex.Bone2), D: Known(vertex.Bone3));
        var kind = vertex.WeightType == WeightType.Qdef ? DeformKind.Dual : DeformKind.Linear;
        var sphere = -1;
        if (vertex.WeightType == WeightType.Sdef && bones.A >= 0 && bones.B >= 0)
        {
            kind = DeformKind.Spherical;
            sphere = spheres.Count;
            var (centre0, centre1) = Skinning.SdefCentres(vertex);
            spheres.Add(new Sphere(vertex.SdefC, centre0, centre1));
        }

        return new RestVertex(
            vertex.Position, vertex.Normal, vertex.Uv, bones.A, bones.B, bones.C, bones.D,
            new Vector4(vertex.Weight0, vertex.Weight1, vertex.Weight2, vertex.Weight3), vertex.EdgeScale, kind, place, sphere);
    }

    /// <summary>A bone that the model does not have counts as none.</summary>
    private int Known(int bone) => (uint)bone < (uint)_data.Bones.Length ? bone : -1;

    // Views with exactly the size of what they show. One of nothing, for what a model does not have, gives 0 everywhere.
    private void SetStructures<T>(CpuDescriptorHandle place, GpuBuffer? buffer) where T : unmanaged => SetStructures<T>(place, buffer?.Resource, 0, buffer?.Size ?? 0);

    /// <param name="offset">In bytes, a multiple of the size of a structure, as is <paramref name="size"/>.</param>
    private unsafe void SetStructures<T>(CpuDescriptorHandle place, ID3D12Resource? resource, long offset, long size) where T : unmanaged =>
        _gpu.Device.CreateShaderResourceView(resource, new ShaderResourceViewDescription
        {
            ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Buffer,
            Shader4ComponentMapping = ShaderComponentMapping.Default,
            Buffer = new BufferShaderResourceView { FirstElement = (ulong)(offset / sizeof(T)), NumElements = (uint)(size / sizeof(T)), StructureByteStride = (uint)sizeof(T) },
        }, place);

    private void SetNumbers(CpuDescriptorHandle place, GpuBuffer? buffer) =>
        _gpu.Device.CreateShaderResourceView(buffer?.Resource, new ShaderResourceViewDescription
        {
            Format = Format.R32_Typeless,
            ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Buffer,
            Shader4ComponentMapping = ShaderComponentMapping.Default,
            Buffer = new BufferShaderResourceView { NumElements = (uint)((buffer?.Size ?? 0) / sizeof(float)), Flags = BufferShaderResourceViewFlags.Raw },
        }, place);

    /// <param name="offset">In bytes, a multiple of 16.</param>
    private void SetResult(CpuDescriptorHandle place, GpuBuffer buffer, long offset, long size) =>
        _gpu.Device.CreateUnorderedAccessView(buffer.Resource, null, new UnorderedAccessViewDescription
        {
            Format = Format.R32_Typeless,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = (ulong)(offset / sizeof(float)), NumElements = (uint)(size / sizeof(float)), Flags = BufferUnorderedAccessViewFlags.Raw },
        }, place);

    private unsafe void Dispatch(ID3D12GraphicsCommandList list, Job job)
    {
        for (var first = 0; first < _data.Vertices.Length; first += MostGroups * Group)
        {
            (job.First, job.Count) = (first, Math.Min(_data.Vertices.Length - first, MostGroups * Group));
            list.SetComputeRoot32BitConstants(0, DeformShaders.Numbers, &job, 0);
            list.Dispatch((uint)((job.Count + Group - 1) / Group), 1, 1);
        }
    }

    /// <summary>
    /// Between two submissions a buffer always goes back to Common. Leaving that state by a barrier also makes the graphics card finish the
    /// frame before, which may still read it.
    /// </summary>
    private static void Barrier(CommandContext context, GpuBuffer buffer, ResourceStates before, ResourceStates after) =>
        context.List.ResourceBarrierTransition(buffer.Resource, before, after);

    private enum DeformKind { Linear, Spherical, Dual }

    // As in deform.hlsl.
    [StructLayout(LayoutKind.Sequential)]
    private struct Job
    {
        public int First, Count, Stride, HasUvs;
        public uint Color;
        public float Width;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct RestVertex(
        Vector3 Position, Vector3 Normal, Vector2 Uv, int Bone0, int Bone1, int Bone2, int Bone3, Vector4 Weights, float EdgeScale, DeformKind Kind, int Place, int Sphere);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct BoneNumbers(Vector4 X, Vector4 Y, Vector4 Z, Quaternion Turn, Quaternion Dual);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Sphere(Vector3 Centre, Vector3 Centre0, Vector3 Centre1);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct ExtraUvs(Vector4 Uv1, Vector4 Uv2, Vector4 Uv3, Vector4 Uv4);
}
