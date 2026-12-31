using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>
/// How MMD edits, where the recordings do not say all yet. Unless marked otherwise a rule here is ASSUMED: from readme.txt where that says it, else the most
/// likely one. Each names the recording in testdata\reference_edit that decides it (一覧.md there lists them), and is the only place to change when that shows
/// something else.
/// <para>
/// What MMD does and this program does not, on purpose (編集の働き.md, chapters 7 and 11):
/// Undo brings back everything here, also the selection and the frame of that time. MMD's 元に戻す brings back bones alone and leaves expressions and the display
/// changed (delete, scale_shrink), and does nothing after an edit in camera mode.
/// When a move moves nothing, nothing is lost here. MMD drops what was changed without a key even then (move_onto, after_2).
/// </para>
/// </summary>
internal static class EditRules
{
    /// <summary>The curve that a new key of MMD has.</summary>
    public static readonly KeyCurve Linear = new(20, 20, 107, 107);

    /// <summary>
    /// With 自動設定 off a new key is linear and one that is registered over another keeps the curves of that: readme.txt, version 7.10. Confirmed for bones by
    /// the recording register_auto_off (over a key: 左腕), where no other key changes. The camera has this also with 自動設定 on: a new key is linear and those
    /// beside it stay (camera_register, camera_follow). ASSUMED: that one over another keeps its curves.
    /// </summary>
    public static ImmutableArray<byte> CurvesWithoutSetting(ImmutableArray<byte>? replaced, bool isCamera) => replaced ?? (isCamera ? LinearCamera : LinearBone);

    // One array for all keys, for the sake of the memory that undo needs.
    private static readonly ImmutableArray<byte> LinearBone = KeyCurves.ToPmm([.. Enumerable.Repeat(Linear, 4)]);
    private static readonly ImmutableArray<byte> LinearCamera = KeyCurves.ToPmm([.. Enumerable.Repeat(Linear, 6)]);

    /// <summary>How many curves 自動設定 makes smooth: those of X, Y and Z, which come first. All others become linear.</summary>
    private const int SmoothCurves = 3;

    /// <summary>
    /// With 自動設定 on a place comes to rest where it turns back and at the ends, and goes through all other keys without a stop. For that the curve before the
    /// key in front gets another end, and the one behind the new key another beginning. A stretch without movement is left as it is. Confirmed for bones by the
    /// recordings register_auto_on (センター: new last key; 左足ＩＫ: between two; 首 and 左腕: no movement), parent_keep (センター, registered over a key, and the key
    /// in front is the first) and delete. Not for the camera: camera_register, scene_delete.
    /// </summary>
    /// <param name="keys">With the registered key in them.</param>
    /// <param name="at">Its position.</param>
    /// <returns>The curves of the key in front, of the registered one, and of the one behind; empty where there is no such key.</returns>
    public static (ImmutableArray<byte> Front, ImmutableArray<byte> New, ImmutableArray<byte> Behind) SmoothCurvesAround(PmmBoneKey[] keys, int at)
    {
        var bytes = new byte[]?[3];
        for (var i = 0; i < 3; i++)
        {
            var key = at - 1 + i;
            bytes[i] = i == 1 ? [.. LinearBone] : key >= 0 && key < keys.Length ? [.. keys[key].Interpolation] : null;
        }

        for (var curve = 0; curve < SmoothCurves; curve++)
        {
            Join(at - 1, bytes[0], bytes[1]!, curve);
            Join(at, bytes[1], bytes[2], curve);
        }

        return ([.. bytes[0] ?? []], [.. bytes[1]!], [.. bytes[2] ?? []]);

        void Join(int key, byte[]? into, byte[]? outOf, int curve)
        {
            if (key < 0)
            {
                return;
            }

            var way = key > 0 ? keys[key].Move[curve] - keys[key - 1].Move[curve] : 0;
            var next = key + 1 < keys.Length ? keys[key + 1].Move[curve] - keys[key].Move[curve] : 0;
            var goesOn = way > 0 && next > 0 || way < 0 && next < 0;
            if (way != 0)
            {
                (into![4 * curve + 2], into[4 * curve + 3]) = goesOn ? ((byte)87, (byte)87) : ((byte)64, (byte)127);
            }

            if (next != 0)
            {
                (outOf![4 * curve], outOf[4 * curve + 1]) = goesOn ? ((byte)40, (byte)40) : ((byte)64, (byte)0);
            }
        }
    }

    /// <summary>
    /// The flag 物理オフ of a new key. Confirmed by the recordings register_auto_on and register_auto_off: with the button 物理 pressed no bone gets it; without
    /// it only those that physics moves get it, there 左髪１ and none of the six others.
    /// </summary>
    /// <param name="isMoved">Whether physics moves the bone; null when the model file is missing.</param>
    /// <param name="now">What the flag is at that frame.</param>
    public static bool IsPhysicsOff(bool withPhysics, bool? isMoved, bool now) => !withPhysics && (isMoved ?? now);

    /// <summary>
    /// After registering just the registered keys are selected, so that their curves can be edited at once: of the model that is worked on, or in camera mode of
    /// all there, every other key loses it. Confirmed for bones by the recordings register_auto_on and register_auto_off, for all expressions at once by
    /// register_all_morphs, for the display by register_morph_display, and for the camera mode by camera_register, light_shadow_gravity, scene_enter and
    /// accessory_register. ASSUMED: that one expression alone is selected too. In register_morph_display its new key is not, but there the display was registered
    /// after it before MMD saved, which takes the selection from it in either case.
    /// </summary>
    public const bool RegisteringSelects = true;

    /// <summary>
    /// What is changed without a key is marked, and the mark goes with registering: <see cref="PmmBoneNow.IsEdited"/>. Confirmed by the recordings pose_numbers and
    /// register_auto_on: bones that are not registered keep it.
    /// </summary>
    public static PmmBoneNow Marked(PmmBoneNow bone, bool isEdited) => bone.IsEdited == isEdited ? bone : bone with { IsEdited = isEdited };

    /// <summary>
    /// The distance of a new key of the camera. While it follows a bone, Z of its place is the distance: MMD has the same numbers in the place and in the eye then, so that both are in the file
    /// (camera_follow, after and after_2; orders). ASSUMED: that MMD writes a distance that was typed there in the same way; its own keys have it in both. When Z is that of the motion the key
    /// keeps the distance that the motion has, as a file can have another one there, which nobody sees.
    /// </summary>
    /// <param name="motion">What the motion says at the frame that is shown, and its distance.</param>
    public static float CameraDistance(PmmCameraNow now, PmmCameraNow motion, float distance) =>
        !now.Follow.IsBone ? now.Eye.Z : now.Follow == motion.Follow && now.Position.Z == motion.Position.Z ? distance : now.Position.Z;

    /// <summary>
    /// What becomes of the first key of a track, normally at frame 0, when it is selected and deleted. Confirmed by the recording delete, センター: a bone goes back
    /// to its rest and is selected no more. Its curves stay as they are, as another key is left behind it; see <see cref="SetAnewAfterDeleting"/>.
    /// Confirmed for the camera mode by scene_delete: each gets the values of a new project, and the camera linear curves, but it keeps its view angle. ASSUMED:
    /// that a weight becomes 0, that the display stays as it is, and that all that could not be told apart there stays: whom the camera or an accessory follows,
    /// the perspective, the mode of the self shadow, whether gravity has noise, and whether an accessory is seen and has a shadow.
    /// </summary>
    public static T DeletedFirstKey<T>(T key) where T : PmmKey => (T)((PmmKey)key switch
    {
        PmmBoneKey bone => bone with { Move = Vector3.Zero, Turn = Quaternion.Identity, IsSelected = false },
        PmmMorphKey morph => morph with { Weight = 0, IsSelected = false },
        PmmCameraKey camera => camera with { Distance = -45, Position = new Vector3(0, 10, 0), Angle = Vector3.Zero, Interpolation = LinearCamera, IsSelected = false },
        PmmLightKey light => light with { Color = new Vector3(0.602f), Direction = new Vector3(-0.5f, -1, 0.5f), IsSelected = false },
        PmmSelfShadowKey shadow => shadow with { Distance = 0.01125f, IsSelected = false },
        PmmGravityKey gravity => gravity with { Strength = 9.8f, Noise = 10, Direction = -Vector3.UnitY, IsSelected = false },
        PmmAccessoryKey accessory => accessory with { Position = Vector3.Zero, Turn = Vector3.Zero, Size = 1, Transparency = 0, IsSelected = false },
        var other => other with { IsSelected = false },
    });

    /// <summary>
    /// With 自動設定 on the curves around the key behind a deleted one are set anew, or around the last key when nothing is behind. Confirmed by the recording
    /// delete: センター, 左肩, and 右髪ＩＫ, where only the first key is left and becomes linear though it was not selected. ASSUMED: that this goes on to the key
    /// behind that one, as when registering; and the same when a first key has lost its values; and that without 自動設定 all curves stay. Those of the camera stayed
    /// in scene_delete, which does not say how 自動設定 was; ASSUMED: in either case.
    /// </summary>
    /// <param name="keys">Those that are left.</param>
    /// <param name="next">For each deleted one, the position that the one behind it has now; the number of keys when there is none.</param>
    public static IEnumerable<int> SetAnewAfterDeleting(int keys, IEnumerable<int> next) => next.Select(i => Math.Min(i, keys - 1)).Distinct();

    /// <summary>
    /// Where a selected key comes to when the selection is moved. It goes no further than beside the next key of its track that is not selected; the others go on,
    /// and none is overwritten. The first key never moves and stops those behind it, so they come to 1 at most. The curves stay with the keys. Confirmed for bones
    /// by the recordings move_onto and move_left, 下半身, and the first key where it alone was dragged (move_onto, after_2). ASSUMED: that it stays also when others
    /// are moved with it; that several which are stopped by the same key keep their order, one frame apart; and the same for expressions, the display and the
    /// camera mode.
    /// </summary>
    /// <param name="frames">To the left when negative.</param>
    /// <param name="next">Where the next key that way is, or has come to when it is selected too; null when there is none.</param>
    public static long MovedTo(int frame, int frames, int? next)
    {
        var to = (long)frame + frames;
        return next is not { } stop ? to : frames > 0 ? Math.Min(to, stop - 1L) : Math.Max(to, stop + 1L);
    }

    /// <summary>
    /// What a bone shows after keys were deleted or moved: the motion. What was changed without a key is lost, in all that the timeline shows, but the mark stays.
    /// Confirmed for models by the recordings delete, move_onto and move_left, and by paste; for deleting in camera mode by scene_delete. ASSUMED for moving there.
    /// </summary>
    /// <param name="motion">As the motion has it.</param>
    public static PmmBoneNow AfterDeleting(PmmBoneNow motion, PmmBoneNow old) => Marked(motion, old.IsEdited);

    /// <summary>
    /// Deleting and moving mean the selected keys that MMD's timeline shows: of the model that is worked on, or in camera mode those of the camera, light, self
    /// shadow, gravity and accessories. No recording asks for selected keys that are not shown; that they are left alone is what a user expects.
    /// </summary>
    public static IEnumerable<TrackRef> TracksShown(PmmDocument document)
    {
        if (document.View.IsEditingCamera)
        {
            return
            [
                new(TrackKind.Camera, 0, 0), new(TrackKind.Light, 0, 0), new(TrackKind.SelfShadow, 0, 0), new(TrackKind.Gravity, 0, 0),
                .. Enumerable.Range(0, document.Accessories.Length).Select(i => new TrackRef(TrackKind.Accessory, i, 0)),
            ];
        }

        var place = document.View.SelectedModel;
        if ((uint)place >= (uint)document.Models.Length)
        {
            return [];
        }

        var model = document.Models[place];
        return
        [
            .. Enumerable.Range(0, model.Bones.Length).Select(i => new TrackRef(TrackKind.Bone, place, i)),
            .. Enumerable.Range(0, model.Morphs.Length).Select(i => new TrackRef(TrackKind.Morph, place, i)), new(TrackKind.Display, place, 0),
        ];
    }

    /// <summary>
    /// <see cref="PmmModel.LastFrame"/> after keys were set or moved. Confirmed: it grows with them (scale_grow: 157, paste_model: 57) and stays when the last key
    /// comes to an earlier frame (scale_shrink: 150, with the last at 145). ASSUMED: that it stays also when the last key is deleted.
    /// </summary>
    public static int LastFrame(int old, int lastKey) => Math.Max(old, lastKey);

    /// <summary>
    /// How far the scroll bar of the timeline goes, the second number of <see cref="PmmSettings.TimelineState"/>, after keys were set, loaded, moved or scaled: for a model to its last frame (register_auto_on,
    /// move_onto, scale_grow, vmd_ik), else to the last key that was set (camera_register: 40, with keys at 81). MMD leaves it with what deletes or corrects (delete, correct). Nothing
    /// but the bar goes by it. ASSUMED: that it never gets smaller.
    /// </summary>
    /// <param name="before">When nothing was changed the number stays, too.</param>
    /// <param name="lastSet">Of camera, light and so on: the last frame that a key was set at or came to. ASSUMED: so also when they were moved or scaled, as when columns are inserted.</param>
    internal static PmmDocument WithReach(PmmDocument before, PmmDocument after, int lastSet = 0)
    {
        if (ReferenceEquals(before, after) || after.Settings.TimelineState is not [_, var old, _] state)
        {
            return after;
        }

        var reach = !after.View.IsEditingCamera && (uint)after.View.SelectedModel < (uint)after.Models.Length ? after.Models[after.View.SelectedModel].LastFrame : lastSet;
        return reach <= old ? after : after with { Settings = after.Settings with { TimelineState = state.SetItem(1, reach) } };
    }

    /// <summary>
    /// The same after what writes the number only in camera mode: pasting, and inserting and removing columns (scene_paste: 42, the last key pasted; columns_camera: 81, removed at 80 and then
    /// inserted at 40). In a model it stays (paste, columns). ASSUMED: that removing alone writes it, too, when it moves a key.
    /// </summary>
    internal static PmmDocument WithReachOfStage(PmmDocument before, PmmDocument after, int lastSet) => before.View.IsEditingCamera ? WithReach(before, after, lastSet) : after;

    /// <summary>Whether selecting can be undone like an edit. In MMD choosing bones can (undo_steps); not here on purpose, as nothing of the work changes.</summary>
    public static bool SelectingIsAStep => false;

    /// <summary>
    /// Whether going to another frame can be undone: only when a value without a key is lost by it, so that undo brings that back.
    /// Confirmed for that case by the recording undo_steps, after_4. ASSUMED: that it is no step in MMD when nothing is lost.
    /// </summary>
    public static bool GoingIsAStep(bool losesValues) => losesValues;

    /// <summary>How much two values may differ and still be the same: those that MMD saves differ from the motion in their last bits.</summary>
    private const float Close = 1e-4f;

    public static bool IsSame(float a, float b) => MathF.Abs(a - b) <= Close;

    public static bool IsSame(Vector3 a, Vector3 b) => IsSame(a.X, b.X) && IsSame(a.Y, b.Y) && IsSame(a.Z, b.Z);

    /// <summary>Turns with opposite signs are the same.</summary>
    public static bool IsSame(Quaternion a, Quaternion b) => (a - b).Length() <= Close || (a + b).Length() <= Close;
}
