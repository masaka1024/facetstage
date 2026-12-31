using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>外部親: a bone, or a whole model, hangs on a bone of another model.</summary>
public static partial class ModelEdits
{
    /// <summary>
    /// 外部親設定. It makes a key of the display with the new parent, like 登録 for 表示･IK･外観 (parent_none, parent_keep). 外親登録 does only that, and the bone goes where its own values lead it on the
    /// new parent. フレーム登録 also gives the bone the values with which it stays where it is, and registers them; only that key is selected then.
    /// </summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="bone">One of <see cref="PmmModel.ParentableBones"/>.</param>
    /// <param name="parent">Also <see cref="PmmBoneRef.None"/> or <see cref="PmmBoneRef.Ground"/>.</param>
    /// <param name="pose">The last picture for フレーム登録, as what is in it is kept; null for 外親登録.</param>
    /// <exception cref="EditException">The bone cannot hang there, or where it is cannot be said in numbers.</exception>
    public static PmmDocument SetParent(PmmDocument document, int model, int bone, PmmBoneRef parent, PoseState? pose, RegisterOptions options)
    {
        var source = document.Models[model];
        var at = source.ParentableBones.IndexOf(bone);
        if (at < 0)
        {
            throw new EditException(Speech.Say("このボーンには、外部親を付けられません。変えませんでした。", "This bone cannot have an outside parent. Nothing was changed."));
        }

        if (parent.IsBone && (parent.Model == source.Number || document.FindModel(parent.Model) is not { } other || parent.Bone < -1 || parent.Bone >= other.BoneNames.Length))
        {
            throw new EditException(Speech.Say("外部親には、別のモデルのボーンを選んでください。変えませんでした。", "Please choose a bone of another model as the outside parent. Nothing was changed."));
        }

        var kept = pose is null ? ((Vector3 Move, Quaternion Turn)?)null : KeptOn(document, model, bone, parent, pose) ?? throw new EditException(bone < 0
            ? Speech.Say("モデル全体（ルート）には、位置と角度のキーがありません。「外親登録」を使ってください。変えませんでした。", "The whole model (root) has no keys for position and angle. Please use \"register OP\". Nothing was changed.")
            : Speech.Say("このボーンの今の位置を、新しい外部親からの位置に直せません。変えませんでした。", "The present place of this bone cannot be expressed from the new outside parent. Nothing was changed."));
        var now = source.Now with { Parents = source.Now.Parents.SetItem(at, source.Now.Parents[at] with { Parent = parent }) };
        var frame = document.Settings.CurrentFrame;
        document = KeyEdits.Register(document with { Models = document.Models.SetItem(model, source with { Now = now }) }, [new TrackRef(TrackKind.Display, model, 0)], frame, options);
        if (kept is not var (move, turn))
        {
            return document;
        }

        // MMD marks the bone as selected and lets its panel show another one: here both are this one.
        source = document.Models[model];
        source = source with
        {
            Now = source.Now with { Bones = [.. source.Now.Bones.Select((b, i) => i == bone ? b with { Move = move, Turn = turn, IsSelected = true } : b.IsSelected ? b with { IsSelected = false } : b)] },
            Panel = source.Panel with { SelectedBone = bone },
        };
        return KeyEdits.Register(document with { Models = document.Models.SetItem(model, source) }, [new TrackRef(TrackKind.Bone, model, bone)], frame, options);
    }

    /// <summary>対象ボーンの相対位置角度(自動計算): the values with which a bone stays where it is in a picture when it gets another parent.</summary>
    /// <returns>Null for the whole model, which has no values, and when the picture does not have the bone or the parent.</returns>
    public static (Vector3 Move, Quaternion Turn)? KeptOn(PmmDocument document, int model, int bone, PmmBoneRef parent, PoseState pose)
    {
        if (bone < 0 || Shown(model) is not { } shown || shown.Places[bone] is not (>= 0 and var place))
        {
            return null;
        }

        var own = shown.Data.Bones[place];
        Matrix4x4? above;
        if (parent.IsBone)
        {
            above = WorldOf(parent) is var (rest, world) ? MmdAssumptions.OnOutsideParent(own.Position, rest, world) : null;
        }
        else
        {
            above = (uint)own.Parent < (uint)shown.Data.Bones.Length ? shown.SkinOf(own.Parent) : RootOf(model);
        }

        return above is { } matrix ? shown.MovementOn(place, matrix) : null;

        ModelPose? Shown(int index) => pose.Models.FirstOrDefault(m => m.Index == index);

        (Vector3 AtRest, Matrix4x4 World)? WorldOf(PmmBoneRef reference)
        {
            var index = document.Models.Select(m => m.Number).ToList().IndexOf(reference.Model);
            if (reference.Bone < 0)
            {
                return RootOf(index) is { } root ? (Vector3.Zero, root) : null;
            }

            return Shown(index) is { } its && reference.Bone < its.Places.Length && its.Places[reference.Bone] is >= 0 and var at ? (its.Data.Bones[at].Position, its.Worlds[at]) : null;
        }

        // Where a model stands as a whole: at the origin, or where the bone is on which it hangs.
        Matrix4x4? RootOf(int index)
        {
            var its = document.Models[index];
            var at = its.ParentableBones.IndexOf(-1);
            var hangsOn = at < 0 ? PmmBoneRef.None : its.Now.Parents[at].Parent;
            return hangsOn is { IsBone: true, Bone: >= 0 } ? WorldOf(hangsOn) is var (rest, world) ? MmdAssumptions.WholeModelOnOutsideParent(rest, world) : Matrix4x4.Identity : Matrix4x4.Identity;
        }
    }
}
