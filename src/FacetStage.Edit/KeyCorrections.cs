using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>For ｶﾒﾗﾌﾚｰﾑ位置角度補正: by how much each value is multiplied, and what is added then.</summary>
/// <param name="Turn">In degrees, as the panel shows the angles.</param>
/// <param name="Distance">As in the file: negative in front of the model.</param>
public sealed record CameraCorrection((Vector3 Times, Vector3 Plus) Move, (Vector3 Times, Vector3 Plus) Turn, (float Times, float Plus) Distance, (float Times, float Plus) ViewAngle)
{
    public static readonly CameraCorrection None = new((Vector3.One, Vector3.Zero), (Vector3.One, Vector3.Zero), (1, 0), (1, 0));
}

/// <summary>Changes the values of the selected keys that the timeline shows, all in the same way. The first keys too, and the selection stays. What was changed without a key is lost.</summary>
public static class KeyCorrections
{
    /// <summary>Whether there is anything to correct: a selected key of this kind that the timeline shows.</summary>
    public static bool HasSelected(PmmDocument document, TrackKind kind)
    {
        var finding = new Finding();
        Tracks.Edit(document, EditRules.TracksShown(document).Where(t => t.Kind == kind), finding, out _);
        return finding.IsFound;
    }

    /// <summary>In whole degrees. ASSUMED: what a correction makes smaller or larger than MMD's panel takes stops there.</summary>
    private const int LeastViewAngle = 1, MostViewAngle = 125;

    /// <summary>
    /// ﾎﾞｰﾝﾌﾚｰﾑ位置角度補正. Confirmed by the recording correct: it multiplies first, the angles are those of the panel, and a bone that cannot be moved gets a place too.
    /// </summary>
    /// <param name="turnTimes">For the angles in degrees that <see cref="BoneAngles"/> has.</param>
    public static PmmDocument Correct(PmmDocument document, Vector3 moveTimes, Vector3 movePlus, Vector3 turnTimes, Vector3 turnPlus) => Change<PmmBoneKey>(document, TrackKind.Bone, (_, key) => key with
    {
        Move = (key.Move * moveTimes) + movePlus,

        // To go to the angles and back changes the last bits.
        Turn = (turnTimes, turnPlus) == (Vector3.One, Vector3.Zero) ? key.Turn : BoneAngles.Turn((BoneAngles.Of(key.Turn) * turnTimes) + turnPlus),
    });

    /// <summary>表情大きさ補正. Confirmed by the recording correct, after_2: a weight can come to more than 1.</summary>
    public static PmmDocument CorrectMorphs(PmmDocument document, float times, float plus) =>
        Change<PmmMorphKey>(document, TrackKind.Morph, (_, key) => key with { Weight = (key.Weight * times) + plus });

    /// <summary>ｶﾒﾗﾌﾚｰﾑ位置角度補正. Confirmed by the recording correct_camera: X of the angle counts the other way round than in the file, and what is left of a degree of the view angle goes.</summary>
    /// <remarks>What was changed of the light and the rest without a key stays, as recorded there.</remarks>
    public static PmmDocument CorrectCamera(PmmDocument document, CameraCorrection by)
    {
        var after = Change<PmmCameraKey>(document, TrackKind.Camera, (_, key) => Corrected(key, by));
        return ReferenceEquals(after, document) ? document : document with { Camera = after.Camera, CameraNow = after.CameraNow, View = after.View };
    }

    private static PmmCameraKey Corrected(PmmCameraKey key, CameraCorrection by) => key with
    {
        Position = (key.Position * by.Move.Times) + by.Move.Plus,
        Angle = by.Turn == CameraCorrection.None.Turn ? key.Angle : Radians((Degrees(key.Angle) * by.Turn.Times) + by.Turn.Plus),
        Distance = (key.Distance * by.Distance.Times) + by.Distance.Plus,
        ViewAngle = by.ViewAngle == CameraCorrection.None.ViewAngle ? key.ViewAngle : (int)Math.Clamp((key.ViewAngle * by.ViewAngle.Times) + by.ViewAngle.Plus, LeastViewAngle, MostViewAngle),
    };

    /// <summary>
    /// センター位置バイアス付加: the whole pose is moved. Recorded (centre_bias) is only that センター and 左足ＩＫ are, and 右髪ＩＫ is not, with keys of all three selected. ASSUMED: a bone is moved when
    /// the file lets it be, unless one that carries it has a selected key and can be moved too, as then it goes along already. So it is right also for models that have one more bone below
    /// センター, or none of these names. Without the model file nobody knows what carries what; then it is センター and the IK of the two feet.
    /// </summary>
    public static PmmDocument AddCentreBias(PmmDocument document, Vector3 move)
    {
        if (document.View.IsEditingCamera || (uint)document.View.SelectedModel >= (uint)document.Models.Length)
        {
            return document;
        }

        var moved = Carrying(document.Models[document.View.SelectedModel]);
        return Change<PmmBoneKey>(document, TrackKind.Bone, (bone, key) => moved.Contains(bone) ? key with { Move = key.Move + move } : key);
    }

    /// <summary>Those of the bones with selected keys that carry the others.</summary>
    private static HashSet<int> Carrying(PmmModel model)
    {
        var selected = Enumerable.Range(0, model.Bones.Length).Where(i => KeyEdits.HasSelected(model.Bones[i]));
        if (model.Data is not { } data || ProjectBones.PlacesInFile(model) is not var (places, _))
        {
            return [.. selected.Where(i => model.BoneNames[i].Text is "センター" or "左足ＩＫ" or "右足ＩＫ")];
        }

        var meant = selected.Where(i => places[i] >= 0 && data.Bones[places[i]].Flags.HasFlag(BoneFlags.Movable)).ToDictionary(i => places[i]);
        return [.. meant.Where(bone => !IsCarried(bone.Key)).Select(bone => bone.Value)];

        bool IsCarried(int bone)
        {
            // A broken file can go around in a circle.
            var parent = data.Bones[bone].Parent;
            for (var steps = 0; (uint)parent < (uint)data.Bones.Length && steps < data.Bones.Length; steps++, parent = data.Bones[parent].Parent)
            {
                if (parent != bone && meant.ContainsKey(parent))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static Vector3 Degrees(Vector3 angle) => new Vector3(-angle.X, angle.Y, angle.Z) * (180 / MathF.PI);

    private static Vector3 Radians(Vector3 degrees) => new Vector3(-degrees.X, degrees.Y, degrees.Z) * (MathF.PI / 180);

    /// <exception cref="EditException">A value would be none that a file can have. Nothing was changed.</exception>
    private static PmmDocument Change<TKey>(PmmDocument document, TrackKind kind, Func<int, TKey, TKey> change) where TKey : PmmKey =>
        KeyEdits.EditShown(document, EditRules.TracksShown(document).Where(t => t.Kind == kind), new Changing<TKey>(change));

    /// <summary>Changes nothing.</summary>
    private sealed class Finding : ITrackEdit
    {
        public bool IsFound { get; private set; }

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            IsFound |= KeyEdits.HasSelected(keys);
            return keys;
        }
    }

    private sealed class Changing<TKey>(Func<int, TKey, TKey> change) : ITrackEdit where TKey : PmmKey
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            ImmutableArray<T>.Builder? after = null;
            for (var i = 0; i < keys.Length; i++)
            {
                if (keys[i] is TKey { IsSelected: true } key && change(track.Item, key) is var its && its != key)
                {
                    (after ??= keys.ToBuilder())[i] = IsNumber(its) ? (T)(PmmKey)its : throw new EditException(Speech.Say($"フレーム {key.Frame:N0} のキーの値が、大きくなりすぎます。何も変えませんでした。", $"The values of the key at frame {key.Frame:N0} would become too large. Nothing was changed."));
                }
            }

            return after?.MoveToImmutable() ?? keys;
        }

        private static bool IsNumber(PmmKey key) => key switch
        {
            PmmBoneKey bone => float.IsFinite(bone.Move.LengthSquared()) && float.IsFinite(bone.Turn.LengthSquared()),
            PmmMorphKey morph => float.IsFinite(morph.Weight),
            PmmCameraKey camera => float.IsFinite(camera.Position.LengthSquared()) && float.IsFinite(camera.Angle.LengthSquared()) && float.IsFinite(camera.Distance),
            _ => true,
        };
    }
}
