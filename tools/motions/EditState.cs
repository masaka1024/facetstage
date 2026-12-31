using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Motions;

/// <summary>Brings a project into the state in which somebody left MMD: the frame, what is selected, what is changed but not registered.</summary>
internal static class EditState
{
    private const float Epsilon = 1e-4f;

    public static PmmDocument Open(Project project) => PmmReader.Read(new MemoryStream(PmmWriter.Write(project)), ModelLoader.Load);

    public static PmmDocument With(this PmmDocument document, int model, Func<PmmModel, PmmModel> change) =>
        document with { Models = document.Models.SetItem(model, change(document.Models[model])) };

    /// <summary>Goes to a frame: the values of the moment are those of the motion there.</summary>
    /// <remarks>
    /// ASSUMED: the frames of a parent of the moment are those of its keys. The files that MMD saved have no parent; the recordings of
    /// the scene "models" show it.
    /// </remarks>
    public static PmmDocument At(this PmmDocument document, int frame) => document with
    {
        Models = [.. document.Models.Select(m => At(m, frame))],
        Settings = document.Settings with { CurrentFrame = frame },
    };

    private static PmmModel At(PmmModel model, int frame)
    {
        var scene = new SceneModel(model.Data!);
        new ModelMotion(model, model.Data!, _ => OutsideParent.None, []).Apply(frame, scene);
        var (moves, turns) = (scene.Moves.ToArray(), scene.Rotations.ToArray());
        var next = model.Display.FirstOrDefault(k => k.Frame > frame);
        var display = model.Display.Last(k => k.Frame <= frame);
        return model with
        {
            IsVisible = display.IsVisible,
            Now = new PmmModelNow(
                [.. model.Now.Bones.Select((b, i) => b with { Move = moves[i], Turn = turns[i] })], [.. scene.Morphs], display.Ik,
                [.. display.Parents.Select(p => p.IsNone ? new PmmParentNow(0, 0, p) : new PmmParentNow(display.Frame, next?.Frame ?? 0, p))]),
        };
    }

    public static ImmutableArray<T> Selected<T>(this ImmutableArray<T> keys, params int[] frames) where T : PmmKey =>
        frames.Except(keys.Select(k => k.Frame)).Any()
            ? throw new ArgumentException($"フレーム {string.Join("、", frames)} の全部にはキーがありません。")
            : [.. keys.Select(k => frames.Contains(k.Frame) ? (T)((PmmKey)k with { IsSelected = true }) : k)];

    public static PmmModel SelectBone(this PmmModel model, string bone, params int[] frames)
    {
        var place = model.Bone(bone);
        return model with { Bones = model.Bones.SetItem(place, model.Bones[place].Selected(frames)) };
    }

    public static PmmModel SelectMorph(this PmmModel model, string morph, params int[] frames)
    {
        var place = model.Morph(morph);
        return model with { Morphs = model.Morphs.SetItem(place, model.Morphs[place].Selected(frames)) };
    }

    /// <summary>The bones that the user has chosen in the picture; the first is the one whose name MMD shows.</summary>
    public static PmmModel Choose(this PmmModel model, params string[] bones)
    {
        var places = bones.Select(model.Bone).ToHashSet();
        return model with
        {
            Now = model.Now with { Bones = [.. model.Now.Bones.Select((b, i) => b with { IsSelected = places.Contains(i) })] },
            Panel = model.Panel with { SelectedBone = model.Bone(bones[0]) },
        };
    }

    /// <summary>A pose without a key.</summary>
    /// <param name="isMarked">Whether the flag stands that is ASSUMED to say so.</param>
    public static PmmModel Pose(this PmmModel model, string bone, Vector3 move, Vector3 axis, float degrees, bool isMarked = true)
    {
        var place = model.Bone(bone);
        var now = model.Now.Bones[place] with { Move = move, Turn = Shared.Around(axis, degrees), IsEdited = isMarked };
        return model with { Now = model.Now with { Bones = model.Now.Bones.SetItem(place, now) } };
    }

    public static PmmModel Pose(this PmmModel model, string morph, float weight) =>
        model with { Now = model.Now with { Morphs = model.Now.Morphs.SetItem(model.Morph(morph), weight) } };

    public static PmmModel Ik(this PmmModel model, string bone, bool isOn) =>
        model with { Now = model.Now with { Ik = model.Now.Ik.SetItem(model.IkBones.IndexOf(model.Bone(bone)), isOn) } };

    /// <summary>The panel shows this morph.</summary>
    public static PmmModel ShowMorph(this PmmModel model, string morph)
    {
        var place = model.Morph(morph);
        return model with { Panel = model.Panel with { SelectedMorphs = model.Panel.SelectedMorphs.SetItem(model.Data!.Morphs[place].Panel - 1, place) } };
    }

    /// <summary>ASSUMED: the rows are Root, 表示・IK・外親, 表情 and then the other display frames, so one more than the frames.</summary>
    public static PmmModel Open(this PmmModel model, params string[] frames)
    {
        var places = frames.Select(f => Array.FindIndex(model.Data!.DisplayFrames, d => d.Name == f) is >= 0 and var i ? i + 1 : throw new ArgumentException($"枠「{f}」がありません。"));
        return model with { Panel = model.Panel with { OpenFrames = [.. model.Panel.OpenFrames.Select((o, i) => o || places.Contains(i))] } };
    }

    public static int Bone(this PmmModel model, string name) => Find(model.BoneNames, name);

    public static int Morph(this PmmModel model, string name) => Find(model.MorphNames, name);

    private static int Find(ImmutableArray<Cp932Text> names, string name) =>
        names.IndexOf(name) is >= 0 and var place ? place : throw new ArgumentException($"「{name}」がありません。");

    /// <summary>What one should see after opening the project, for the person who records.</summary>
    public static IEnumerable<string> Describe(PmmDocument document)
    {
        yield return document.View.IsEditingCamera ? "カメラモード（モデル操作の欄は「ｶﾒﾗ･照明･ｱｸｾｻﾘ」）" : $"モデルの編集。操作中のモデル: {Named(document.Models[document.View.SelectedModel])}";
        yield return $"表示中のフレーム: {document.Settings.CurrentFrame}";
        foreach (var model in document.Models)
        {
            var bones = model.Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => model.BoneNames[b.Index].Text);
            yield return $"{Named(model)}: 選択中のボーン {string.Join("、", bones)}";
            var keys = model.BoneNames.Zip(model.Bones).Select(t => Keys(t.First, t.Second)).Concat(model.MorphNames.Zip(model.Morphs).Select(t => Keys(t.First, t.Second)))
                .Append(Keys("表示・IK・外親", model.Display)).Where(t => t.Length > 0).ToList();
            if (keys.Count > 0)
            {
                yield return $"{Named(model)}: 選択中のキー（赤い印） {string.Join("、", keys)}";
            }

            var at = At(model, document.Settings.CurrentFrame).Now;
            var changed = model.Now.Bones.Zip(at.Bones).Index()
                .Where(b => Vector3.Distance(b.Item.First.Move, b.Item.Second.Move) > Epsilon || Quaternion.Dot(b.Item.First.Turn, b.Item.Second.Turn) < 1 - Epsilon)
                .Select(b => model.BoneNames[b.Index].Text)
                .Concat(model.Now.Morphs.Zip(at.Morphs).Index().Where(m => Math.Abs(m.Item.First - m.Item.Second) > Epsilon).Select(m => $"{model.MorphNames[m.Index]}（{m.Item.First:0.00}）"))
                .Concat(model.IkBones.Index().Where(b => model.Now.Ik[b.Index] != at.Ik[b.Index]).Select(b => $"{model.BoneNames[b.Item]}（IKオフ）")).ToList();
            if (changed.Count > 0)
            {
                yield return $"{Named(model)}: 変えたまま登録していない物 {string.Join("、", changed)}";
            }
        }

        var stage = new[] { Keys("カメラ", document.Camera), Keys("照明", document.Light), Keys("セルフ影", document.SelfShadow), Keys("重力", document.Gravity) }
            .Concat(document.Accessories.Select(a => Keys(a.Name, a.Keys))).Where(t => t.Length > 0).ToList();
        if (stage.Count > 0)
        {
            yield return $"選択中のキー（赤い印） {string.Join("、", stage)}";
        }

        static string Named(PmmModel model) => $"{model.Number}番 {model.Name}";
        static string Keys<T>(string name, ImmutableArray<T> keys) where T : PmmKey =>
            keys.Any(k => k.IsSelected) ? $"{name}@{string.Join(",", keys.Where(k => k.IsSelected).Select(k => k.Frame))}" : "";
    }
}
