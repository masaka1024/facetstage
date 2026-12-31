using System.Numerics;

namespace FacetStage.Motions;

/// <summary>A model in a project, with its motion. The first key of everything is at frame 0, also when it is not given.</summary>
public sealed class ProjectModel(ModelInfo info, string path)
{
    public ModelInfo Info { get; } = info;
    public string Path { get; } = path;

    /// <summary>The number that parents and cameras use; the position in the project when null.</summary>
    public int? Number { get; init; }

    /// <summary>Position in the order of calculation, from 1; the position in the project when null.</summary>
    public int? CalculationOrder { get; init; }

    /// <summary>加算合成 of the menu.</summary>
    public bool IsAdditive { get; init; }

    /// <summary>エッジ太さ of the menu.</summary>
    public float EdgeSize { get; init; } = 1;

    /// <summary>セルフシャドウ of the menu for this model alone.</summary>
    public bool HasSelfShadow { get; init; } = true;

    public Dictionary<string, List<BoneKey>> Bones { get; } = [];
    public Dictionary<string, List<MorphKey>> Morphs { get; } = [];
    public List<DisplayKey> Displays { get; } = [];

    public void Bone(string name, params BoneKey[] keys)
    {
        _ = Info.Bone(name);
        Add(Bones, name, keys);
    }

    public void Morph(string name, params MorphKey[] keys)
    {
        _ = Info.Morph(name);
        Add(Morphs, name, keys);
    }

    /// <param name="ikOff">Names of the IK bones that do not work.</param>
    /// <param name="parents">Bone (null for the whole model) and what it hangs on.</param>
    public void Display(int frame, bool visible = true, string[]? ikOff = null, params (string? Bone, Parent Parent)[] parents)
    {
        var hanging = parents.ToDictionary(p => p.Bone is null ? -1 : Info.Bone(p.Bone), p => p.Parent);
        if (hanging.Keys.FirstOrDefault(b => !Info.ParentableBones.Contains(b), -1) is var wrong and not -1)
        {
            throw new ArgumentException($"「{Info.Bones[wrong]}」には外部親を付けられません。");
        }

        var off = (ikOff ?? []).Select(Info.Bone).ToHashSet();
        Displays.Add(new DisplayKey(
            frame, visible, [.. Info.IkBones.Select(b => !off.Contains(b))],
            [.. Info.ParentableBones.Select(b => hanging.GetValueOrDefault(b, Parent.None))]));
    }

    public int LastFrame => Bones.Values.SelectMany(k => k).Cast<Key>().Concat(Morphs.Values.SelectMany(k => k)).Concat(Displays)
        .Select(k => k.Frame).DefaultIfEmpty(0).Max();

    private static void Add<T>(Dictionary<string, List<T>> all, string name, T[] keys)
    {
        if (!all.TryGetValue(name, out var list))
        {
            all[name] = list = [];
        }

        list.AddRange(keys);
    }
}

public sealed class ProjectAccessory(string path)
{
    public string Path { get; } = path;
    public bool IsAdditive { get; init; }
    public List<AccessoryKey> Keys { get; } = [];
}

/// <summary>The setting 物理演算. Only "off" is known from a file that MMD saved; the recordings tell which is which of the others.</summary>
public enum PhysicsNumber : byte { Off = 0, One = 1, Two = 2, Three = 3 }

/// <summary>An MMD project, limited to what the test projects need. The rest has the values of a new project.</summary>
public sealed class Project
{
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    public List<ProjectModel> Models { get; } = [];
    public List<ProjectAccessory> Accessories { get; } = [];
    public List<CameraKey> Camera { get; } = [];
    public List<LightKey> Light { get; } = [];
    public List<GravityKey> Gravity { get; } = [];
    public List<SelfShadowKey> SelfShadow { get; } = [];
    public PhysicsNumber Physics { get; init; } = PhysicsNumber.Off;
    public bool Floor { get; init; } = true;

    /// <summary>A WAV file, or null for none.</summary>
    public string? Sound { get; init; }

    public bool GroundShadow { get; init; } = true;
    public float GroundShadowStrength { get; init; } = 1;
    public bool GroundShadowTransparent { get; init; } = true;

    /// <summary>From 0 to 255. Which of the three is red was not recorded yet.</summary>
    public (int Red, int Green, int Blue) EdgeColor { get; init; }

    public static readonly CameraKey FirstCamera = new(0, -45, new Vector3(0, 10, 0), Vector3.Zero);
    public static readonly LightKey FirstLight = new(0, new Vector3(0.602f), new Vector3(-0.5f, -1, 0.5f));
    public static readonly AccessoryKey FirstAccessory = new(0, Vector3.Zero, Vector3.Zero, 1);
    public static readonly GravityKey FirstGravity = new(0, 9.8f, new Vector3(0, -1, 0));
    public static readonly SelfShadowKey FirstSelfShadow = new(0, 1, 0.01125f);

    public int LastFrame => Models.Select(m => m.LastFrame)
        .Concat(Accessories.SelectMany(a => a.Keys).Cast<Key>().Concat(Camera).Concat(Light).Concat(Gravity).Concat(SelfShadow).Select(k => k.Frame))
        .DefaultIfEmpty(0).Max();
}
