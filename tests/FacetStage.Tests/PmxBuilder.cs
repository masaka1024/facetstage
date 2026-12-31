using System.Text;

namespace FacetStage.Tests;

/// <summary>Writes small PMX files for cases the real files do not cover.</summary>
internal sealed class PmxBuilder
{
    private readonly float _version;
    private readonly bool _utf8;
    private readonly byte _addUv;
    private readonly byte _vertexSize;
    private readonly byte _otherSize;

    public PmxBuilder(float version = 2.0f, bool utf8 = false, byte addUv = 0, byte vertexSize = 1, byte otherSize = 1) =>
        (_version, _utf8, _addUv, _vertexSize, _otherSize) = (version, utf8, addUv, vertexSize, otherSize);

    public List<Action<PmxBuilder, BinaryWriter>> Vertices { get; } = [];
    public List<int> Indices { get; } = [];
    public List<string> Textures { get; } = [];
    public List<Action<PmxBuilder, BinaryWriter>> Materials { get; } = [];
    public List<Action<PmxBuilder, BinaryWriter>> Bones { get; } = [];
    public List<Action<PmxBuilder, BinaryWriter>> Morphs { get; } = [];
    public List<Action<PmxBuilder, BinaryWriter>> Frames { get; } = [];
    public List<Action<PmxBuilder, BinaryWriter>> RigidBodies { get; } = [];
    public List<Action<PmxBuilder, BinaryWriter>> Joints { get; } = [];
    public List<Action<PmxBuilder, BinaryWriter>> SoftBodies { get; } = [];

    public PmxBuilder Textured(params string[] names)
    {
        Textures.AddRange(names);
        return this;
    }

    public void Text(BinaryWriter w, string text)
    {
        var bytes = (_utf8 ? Encoding.UTF8 : Encoding.Unicode).GetBytes(text);
        w.Write(bytes.Length);
        w.Write(bytes);
    }

    /// <summary>A bone, material, morph, rigid body or texture index.</summary>
    public void Index(BinaryWriter w, int value) => Write(w, value, _otherSize);

    public void VertexIndex(BinaryWriter w, int value) => Write(w, value, _vertexSize);

    private static void Write(BinaryWriter w, int value, int size)
    {
        var bytes = BitConverter.GetBytes(value);
        w.Write(bytes, 0, size);
    }

    public static void Floats(BinaryWriter w, params float[] values)
    {
        foreach (var value in values)
        {
            w.Write(value);
        }
    }

    public byte[] Build()
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("PMX "u8);
        w.Write(_version);
        w.Write((byte)8);
        w.Write([(byte)(_utf8 ? 1 : 0), _addUv, _vertexSize, _otherSize, _otherSize, _otherSize, _otherSize, _otherSize]);
        Text(w, "試験");
        Text(w, "test");
        Text(w, "説明");
        Text(w, "comment");

        Section(w, Vertices);
        w.Write(Indices.Count);
        foreach (var index in Indices)
        {
            VertexIndex(w, index);
        }

        w.Write(Textures.Count);
        foreach (var texture in Textures)
        {
            Text(w, texture);
        }

        Section(w, Materials);
        Section(w, Bones);
        Section(w, Morphs);
        Section(w, Frames);
        Section(w, RigidBodies);
        Section(w, Joints);
        if (_version > 2.0f)
        {
            Section(w, SoftBodies);
        }

        return stream.ToArray();
    }

    private void Section(BinaryWriter w, List<Action<PmxBuilder, BinaryWriter>> items)
    {
        w.Write(items.Count);
        foreach (var item in items)
        {
            item(this, w);
        }
    }
}
