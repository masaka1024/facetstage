using System.Buffers.Binary;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>The PMM files on this PC, and small ones made here.</summary>
internal static class PmmFiles
{
    private static readonly Dictionary<string, ModelData> Loaded = [];

    /// <summary>The copy of MMD in which the scenes were recorded.</summary>
    public static string Recording => Path.GetFullPath(Path.Combine(TestPaths.Require("check:"), "..", "MMD_記録用"));

    public static string UserFile(string name)
    {
        var path = Path.Combine(Recording, "UserFile", name);
        Assert.SkipUnless(File.Exists(path), $"{name} がありません。");
        return path;
    }

    /// <summary>A model as a project names it, from the copy of MMD if it is from another PC.</summary>
    public static ModelData? Model(string written)
    {
        var path = new AssetLocator(Recording, Path.Combine(Recording, "UserFile", "x.pmm")).Find(written);
        if (path is null)
        {
            return null;
        }

        lock (Loaded)
        {
            return Loaded.TryGetValue(path, out var model) ? model : Loaded[path] = ModelLoader.Load(path);
        }
    }

    public static PmmDocument Read(byte[] file, Func<string, ModelData?>? findModel = null) => PmmReader.Read(new MemoryStream(file), findModel ?? Model);

    public static PmmDocument ReadUserFile(string name) => Read(File.ReadAllBytes(UserFile(name)));

    /// <summary>A model with an IK bone, a hidden toe and a morph, which is in no file.</summary>
    public static ModelData Doll { get; } = new()
    {
        Name = "人形",
        Bones = [new Bone { Name = "親", Flags = BoneFlags.Movable }, new Bone { Name = "子" }, new Bone { Name = "足ＩＫ", Flags = BoneFlags.Ik }],
        IkOrder = [2],
        Morphs = [new Morph { Name = "笑い", Panel = 3 }, new Morph { Name = "怒り", Panel = 1 }],
    };

    public static ProjectModel DollAt(string path, int? number = null) => new(new ModelInfo(Doll), path) { Number = number };

    /// <summary>A project of <see cref="Motions.PmmWriter"/> with other values in MMD's panel for playing, which the writer leaves empty.</summary>
    public static byte[] WithPlayPanel(byte[] file, bool repeats, bool startsAtShown, bool stays, int from, int to)
    {
        // Four numbers, the look, the marks くり返し, ﾌﾚ･ｽﾄｯﾌﾟ and ﾌﾚ･ｽﾀｰﾄ, two numbers.
        byte[] before = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var at = file.AsSpan().LastIndexOf(before) + 17;
        Assert.True(at > 17);
        (file[at], file[at + 1], file[at + 2]) = (Convert.ToByte(repeats), Convert.ToByte(stays), Convert.ToByte(startsAtShown));
        Put(file, at + 3, from);
        Put(file, at + 7, to);
        return file;
    }

    /// <summary>Where a key with this frame number is, which must stand only once in the file; its "next" is 8 bytes further.</summary>
    public static int KeyAt(byte[] file, int frame)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, frame);
        var at = file.AsSpan().IndexOf(bytes);
        Assert.True(at >= 0 && file.AsSpan(at + 1).IndexOf(bytes) < 0, $"{frame} does not stand there exactly once");
        return at;
    }

    public static void Put(byte[] file, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
}
