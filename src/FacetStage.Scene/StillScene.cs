using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>Builds the state of one frame from a scene file. Physics is left out.</summary>
public static class StillScene
{
    private const float Radians = MathF.PI / 180;

    /// <summary>MME's scale of an accessory of size 1.</summary>
    private const float AccessoryScale = 10;

    public static FrameState Build(SceneFile scene, TestData data, bool inverseKinematics = true)
    {
        var camera = scene.Camera;
        var light = scene.Light;
        var warnings = new List<string>();
        var objects = scene.Objects.Select(o => Load(o, scene.Folder, data, inverseKinematics, warnings)).ToArray();

        var frame = new FrameState
        {
            Width = scene.Width,
            Height = scene.Height,
            Antialias = scene.Antialias,
            ShadowMode = (ShadowMode)scene.SelfShadow,
            GroundShadow = scene.GroundShadow,
            Background = Colour(scene.Background),
            Camera = new Camera(
                Vector(camera.Target), camera.Distance, Vector(camera.Rotation) * Radians, camera.Fov * Radians,
                (float)scene.Width / scene.Height),
            Light = new Light(Vector3.Normalize(Vector(light.Direction)), Vector(light.Color), Vector(light.Direction).Length()),
            Objects = objects,
        };

        frame.Warnings.AddRange(warnings);
        return frame;
    }

    /// <summary>
    /// Poses a loaded model as <paramref name="settings"/> says: morphs, then bones.
    /// Its file and effect entries are not read.
    /// </summary>
    /// <param name="inverseKinematics">Off, the bones stay where the parents and the pose put them.</param>
    public static ObjectState BuildObject(
        ModelData model, SceneObject settings, ICollection<string> warnings, bool inverseKinematics = true)
    {
        var label = model.Name.Length > 0 ? model.Name : Path.GetFileName(settings.File);

        var scene = new SceneModel(model);
        foreach (var warning in scene.Warnings)
        {
            warnings.Add($"{label}: {warning}");
        }

        foreach (var (name, weight) in settings.Morphs ?? [])
        {
            var index = Array.FindIndex(model.Morphs, m => m.Name == name);
            if (index >= 0)
            {
                scene.Morphs[index] = weight;
            }
            else
            {
                warnings.Add($"{label}: モーフ「{name}」はありません。");
            }
        }

        foreach (var (name, bone) in settings.Bones ?? [])
        {
            var index = Array.FindIndex(model.Bones, b => b.Name == name);
            if (index < 0)
            {
                warnings.Add($"{label}: ボーン「{name}」はありません。");
                continue;
            }

            if (bone.Move is { } move)
            {
                scene.Moves[index] = Vector(move);
            }

            if (bone.Rotate is { } rotate)
            {
                scene.Rotations[index] = Rotation(Vector(rotate) * Radians);
            }
        }

        if (!inverseKinematics)
        {
            scene.IkOn.Clear();
        }

        scene.SolveBeforePhysics();
        scene.SolveAfterPhysics();
        if (scene.IsCutShort)
        {
            warnings.Add($"{label}: IKの計算が多すぎるため、途中で打ち切りました。");
        }

        WarnImpulses(scene, label, warnings);
        WarnPhysics(scene, label, warnings);

        if (settings.Size is not null && !model.IsAccessory)
        {
            warnings.Add($"{label}: size はアクセサリだけに使えます。無視します。");
        }

        return new ObjectState
        {
            Pose = scene,
            World = model.IsAccessory
                ? Matrix4x4.CreateScale((settings.Size ?? 1) * AccessoryScale)
                : Matrix4x4.Identity,
        };
    }

    /// <summary>
    /// A bone rotation from radians about X, Y and Z: Z, then X, then Y.
    /// NOT VERIFIED against MMD (every recorded still pose is the rest pose). This is the only place to change it.
    /// </summary>
    private static Quaternion Rotation(Vector3 angles) => Quaternion.CreateFromYawPitchRoll(angles.Y, angles.X, angles.Z);

    /// <summary>Says which bones MMD would move differently because of physics; nothing about those that rest.</summary>
    private static void WarnPhysics(SceneModel scene, string label, ICollection<string> warnings)
    {
        var bones = scene.Data.Bones;
        var skin = scene.Skin.ToArray();
        var moved = scene.Data.RigidBodies.Where(r => r.Mode != 0 && r.Bone >= 0 && !skin[r.Bone].IsIdentity).Select(r => r.Bone).Distinct().ToList();
        if (moved.Count > 0)
        {
            var names = string.Join("、", moved.Take(5).Select(i => $"「{bones[i].Name}」"));
            warnings.Add($"{label}: 物理は未対応のため、ボーン{names}{(moved.Count > 5 ? $"ほか{moved.Count - 5}本" : "")}の付近はMMDと違う形になります。");
        }
    }

    /// <summary>They push bodies, and here is no physics.</summary>
    private static void WarnImpulses(SceneModel scene, string label, ICollection<string> warnings)
    {
        var morphs = scene.Data.Morphs;
        for (var i = 0; i < morphs.Length; i++)
        {
            if (morphs[i].Type == MorphType.Impulse && scene.Weights[i] != 0)
            {
                warnings.Add($"{label}: 物理は未対応のため、インパルスモーフは無視します。");
                return;
            }
        }
    }

    private static ObjectState Load(
        SceneObject settings, string folder, TestData data, bool inverseKinematics, List<string> warnings)
    {
        var path = Resolve(settings.File, folder, data);
        var name = Path.GetFileName(path);
        ModelData model;
        ObjectState state;
        try
        {
            model = ModelLoader.Load(path);
            warnings.AddRange(model.Warnings.Select(w => $"{name}: {w}"));
            state = BuildObject(model, settings, warnings, inverseKinematics);
        }
        catch (OutOfMemoryException error)
        {
            throw new FormatException($"「{path}」は大きすぎて、メモリーに入りません。", error);
        }

        state.File = path;

        var effects = new List<EffectAssignment>();
        foreach (var (tab, file) in settings.Effects ?? [])
        {
            effects.Add(new EffectAssignment(tab, Resolve(file, folder, data), null));
        }

        foreach (var entry in settings.MaterialEffects ?? [])
        {
            var materials = MaterialNumbers(entry.Materials, model.Materials.Length, out var outside);
            if (outside)
            {
                warnings.Add($"{name}: 材質の指定「{entry.Materials}」に、無い番号があります（材質は{model.Materials.Length}個）。");
            }

            effects.Add(new EffectAssignment(entry.Target, Resolve(entry.File, folder, data), materials));
        }

        state.Effects = [.. effects];
        return state;
    }

    private static string Resolve(string path, string folder, TestData data)
    {
        var resolved = data.Resolve(path) ?? throw new FormatException(
            $"「{path}」の場所が分かりません。testdata.json に「{path[..path.IndexOf(':')]}」を指定してください。");
        var full = Path.GetFullPath(resolved, folder);
        return File.Exists(full) ? full : throw new FileNotFoundException($"ファイル「{full}」がありません。", full);
    }

    /// <summary>Reads "0-3,5": the numbers that exist, and whether some did not.</summary>
    private static int[] MaterialNumbers(string text, int count, out bool outside)
    {
        var numbers = new SortedSet<int>();
        outside = false;
        foreach (var part in text.Split(','))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            var first = 0;
            var last = 0;
            if (ends.Length > 2 || !int.TryParse(ends[0], out first) || !int.TryParse(ends[^1], out last) || last < first)
            {
                throw new FormatException($"材質の指定「{text}」を読めません（例: \"0-3,5\"）。");
            }

            outside |= last >= count;
            for (var i = first; i <= Math.Min(last, count - 1); i++)
            {
                numbers.Add(i);
            }
        }

        return [.. numbers];
    }

    private static Vector3 Vector(float[] values) => new(values[0], values[1], values[2]);

    private static Vector3 Colour(int[] values) => new Vector3(values[0], values[1], values[2]) / 255;
}
