using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>What IK does to a chain while physics moves one of its links, and maybe not all: see <see cref="MmdAssumptions.IkOnSwinging"/>.</summary>
internal enum SwingingChain : byte { IsLeftAlone, TurnsItsOtherLinks, IsTurned }

/// <summary>
/// What only a recording of the real MMD can decide. Each member is one rule and the only place that knows it, so that a wrong one is
/// corrected by one edit here. "Confirmed" says which recordings (testdata\reference_motion) show that MMD does so, "Undecided" that none
/// does.
/// </summary>
public static class MmdAssumptions
{
    /// <summary>
    /// What one of the 127 steps of a bone's curve is: MMD multiplies by a rounded number. It is less than 1/127 by so little that it shows only
    /// where a curve passes the middle at just half the time. Confirmed by move_basic and move_basic_60: 右髪ＩＫ has come 0.5086 of the way along
    /// Z at frame 15, where the curve is vertical, and not 0.4998 or 0.5; it shows also along Y at 47.5, and all other frames agree.
    /// </summary>
    public const double BoneCurveUnit = 0.007874;

    /// <summary>
    /// The same for the camera, where it is exact. Confirmed by camera and camera_60: with the same curve Z is 5 at frame 185 and the
    /// view angle 45 at 215, just half the way.
    /// </summary>
    public const double CameraCurveUnit = 1 / 127.0;

    /// <summary>
    /// Whether bones and morphs jump between keys on neighbouring frames: no, half frames are half way. Confirmed by move_basic_60,
    /// frames 240.5 and 241.5 of the bone 右足ＩＫ and 40.5 and 41.5 of the morph あ (0.5 and 0.625).
    /// </summary>
    public static bool IsMotionCut(int from, int to) => false;

    /// <summary>
    /// Whether a bone that physics moves follows its keys instead: from the key before one that switches physics off to the next one that does not.
    /// Confirmed by physics_2 and physics_3, bone 肩髪１, whose keys are 420 (on), 430 and 450 (off), 460 (on): it follows them from 420 on, and physics
    /// has it again at 460. In physics_1 the keys do not matter: with that mode physics always goes on.
    /// <para>
    /// From 420 to 430 the bone does not start at the key of 420 but where physics had it last (420 shows the same as 419),
    /// and from there turns and moves to the key of 430 as between two keys. Both recordings agree with that to 0.000001.
    /// <see cref="SceneModel.PhysicsPoses"/> are for that. Undecided: what such a bone does after a jump into this time; here it starts from the key.
    /// </para>
    /// </summary>
    public static bool IsPhysicsOff(bool from, bool to) => from || to;

    /// <summary>
    /// Whether the camera jumps from one key to the next instead of moving. Then all of it stays as in the first key until the
    /// frame of the second is reached, also at half frames. Confirmed by camera_60, frames 150.5, 160.5 and 330.5.
    /// </summary>
    public static bool IsCameraCut(int from, int to) => (long)to - from <= 1;

    /// <summary>Whether the light does the same: no. Confirmed by camera_60, frame 60.5, whose colour and direction are half way.</summary>
    public static bool IsLightCut(int from, int to) => false;

    /// <summary>
    /// What the flag of a camera key means; it holds until the next key. Confirmed by camera, all frames from 110 to 140: without
    /// perspective from 120 to 139.
    /// </summary>
    /// <param name="flag">True when the file has a 1.</param>
    public static bool IsPerspective(bool flag) => !flag;

    /// <summary>
    /// How much of the scene fits into the width of the picture without perspective: as much as the camera is away. The view angle has no
    /// influence. Confirmed by camera, frames 120 to 139, for pictures of 16 to 9.
    /// <para>
    /// Undecided: whether the width is what counts in pictures of another shape too, or the height, which would then be 9/16 of the distance. No
    /// recording has another shape without perspective. Also undecided: a distance behind the target, and a camera that follows a bone.
    /// </para>
    /// </summary>
    public static float OrthographicWidth(float distance) => MathF.Abs(distance);

    /// <summary>
    /// How fast the depth grows without perspective, beginning with 0 at the camera itself; so what is further away than 769 is cut off. Confirmed by
    /// camera, frames 120 to 139, at distances from 30 to 45.
    /// </summary>
    public const float OrthographicDepth = 0.0013f;

    /// <summary>
    /// How the camera is turned, for <see cref="Camera"/>: Z, then X, then Y. A positive X looks down on the target, a positive Y moves the
    /// camera towards +X, a positive Z tilts the top of the camera to its right, so that the picture seems to turn against the clock.
    /// Confirmed by camera, frames 20 to 70: at 40 Z alone, at 60 all three, whose order it decides; and by the samples.
    /// </summary>
    public static Matrix4x4 CameraTurn(Vector3 rotation) =>
        Matrix4x4.CreateRotationZ(-rotation.Z) * Matrix4x4.CreateRotationX(rotation.X) * Matrix4x4.CreateRotationY(-rotation.Y);

    /// <summary>
    /// The view angle between two keys, which hold whole degrees, is not rounded. Confirmed by camera and camera_60 in all frames, such as 80
    /// (52.5), 95 and 210.
    /// </summary>
    public static float ViewAngle(float degrees) => degrees;

    /// <summary>
    /// A camera that follows a bone moves and turns with it: it is turned by the angles of the key and then as the bone. What it looks at is
    /// the bone, moved by X and Y of the key's position along the picture, and Z of the position says how far it is away, negative in front as the
    /// distance is. The distance of the key does not count; in keys that MMD made both are the same. Confirmed by camera, frames 270 to 330, where
    /// they differ, and sample2, frames 130 to the end.
    /// <para>
    /// Undecided: whether the distance then goes along the curve of Z, as here, or along that of the distance. In the recordings both are straight.
    /// </para>
    /// </summary>
    /// <param name="position">Of the key.</param>
    /// <param name="rotation">Of the key, as <see cref="CameraTurn"/> has it.</param>
    /// <returns>All as for <see cref="Camera"/>.</returns>
    public static (Vector3 Target, float Distance, Vector3 Rotation) Followed(Vector3 position, Vector3 rotation, in Matrix4x4 bone)
    {
        var turn = CameraTurn(rotation) * bone with { M41 = 0, M42 = 0, M43 = 0 };
        return (bone.Translation + Vector3.TransformNormal(new Vector3(position.X, position.Y, 0), turn), -position.Z, AnglesOf(turn));
    }

    /// <summary>The angles that <see cref="CameraTurn"/> makes this of.</summary>
    private static Vector3 AnglesOf(in Matrix4x4 turn)
    {
        var x = MathF.Atan2(-turn.M32, MathF.Sqrt((turn.M31 * turn.M31) + (turn.M33 * turn.M33)));
        var y = MathF.Atan2(turn.M31, turn.M33);

        // What is left is Z alone. So the sum is right too where X is a quarter and only Y and Z together say anything.
        var left = turn * Matrix4x4.CreateRotationY(-y) * Matrix4x4.CreateRotationX(-x);
        return new Vector3(x, -y, -MathF.Atan2(left.M12, left.M11));
    }

    /// <summary>
    /// How far the position of the camera has gone to that of a key with another bone to follow, or none, while it still follows
    /// the old one: as far as everything else. Confirmed by camera, frames 261 to 269, for the way from no bone to one.
    /// <para>
    /// Undecided: the ways from one bone to another, and from a bone to none, between keys that are more than one frame apart. There Z is a distance at
    /// one key and a place at the other, so what we make of it is a guess. In the recordings such keys always stand on neighbouring frames, where
    /// the camera jumps.
    /// </para>
    /// </summary>
    public static float RateToOtherFollow(float rate) => rate;

    /// <summary>
    /// The direction in Direct3D's light, which is what is recorded. MMD turns the world instead of the camera, and the light turns with it,
    /// also with a bone that the camera follows. It is as long as the keys make it. Confirmed by camera, camera_60 and the samples in all frames.
    /// </summary>
    public static Vector3 RecordedLightDirection(Vector3 direction, in Matrix4x4 view) => Vector3.TransformNormal(direction, view);

    /// <summary>
    /// The three colours of Direct3D's light: ambient and specular are that of the panel, diffuse is black, and all have alpha 0. Confirmed by every
    /// recording.
    /// </summary>
    public static (Vector4 Diffuse, Vector4 Ambient, Vector4 Specular) RecordedLightColors(Vector3 color) =>
        (Vector4.Zero, new Vector4(color, 0), new Vector4(color, 0));

    /// <summary>
    /// 1 is opaque. The files hold percent of transparency, which between keys are not rounded. Confirmed by move_parent, frames 60 to 170: 0.7333 at
    /// 76, 0.7167 at 77.
    /// </summary>
    public static float Opacity(float transparency) => Math.Clamp(1 - (transparency / 100), 0, 1);

    /// <summary>
    /// How an accessory is turned: radians, about Z, then X, then Y, as for bones. Confirmed by move_parent, frame 40, with three angles.
    /// </summary>
    public static Matrix4x4 AccessoryTurn(Vector3 turn) => Matrix4x4.CreateFromYawPitchRoll(turn.Y, turn.X, turn.Z);

    /// <summary>
    /// How far place and turn of an accessory have gone to those of the next key: they stay until it is reached, while size and transparency change
    /// evenly, also on the way to a key with another parent. Confirmed by move_parent and move_parent_swapped in all frames, in the world
    /// matrix and in the numbers of the panel, and by the numbers of effects_misc. All of that is what MMD tells its plugins; there is no picture of an
    /// accessory between two such keys.
    /// <para>
    /// In the first recording of effects_misc place and turn were exchanged at frame 0. That was the fault of our file and not a rule: MMD draws the first
    /// picture with the values of now that the file holds, and we had written these in the wrong order. With the order put right frame 0 agrees too.
    /// </para>
    /// </summary>
    public static float AccessoryPlaceRate(float rate) => 0;

    /// <summary>
    /// Whether 剛体表示 shows the bodies where the file of the model has them while physics is off (演算しない), and not where the bones are: this is the one place that says so. Confirmed by the recording bodies: the
    /// pendulum of before_2 is moved by 17 with a key, and its bodies are shown where it would be without. Undecided: where MMD leaves them when physics had moved them before; here they go back to the file, too.
    /// </summary>
    public static bool BodiesStayWithoutPhysics => true;

    /// <summary>
    /// How far gravity has gone to the next key. Confirmed by physics_1, physics_2 and physics_3, bone 肩髪５, that it does not wait for the key: the hair
    /// swings to the side from 190 on, long before the key at 210. Undecided: that it goes there evenly, though the hair is about as far to the
    /// side then (3.4 here, 3.7 in MMD, frames 205 to 239). ASSUMED: that the number of the noise goes evenly, too. In the recording noise, between 0 at 0 and 100 at 240, it is not that of the key before: the pull chosen at 127 is 2.22 of the usual, for which it must be 21 or more. Evenly it is 53, which agrees with that.
    /// </summary>
    public static float GravityRate(float rate) => rate;

    /// <summary>
    /// How far the range of the self shadow has gone to the next key: it holds, as the mode does. Not in the recorded values, but confirmed by
    /// the pictures of move_basic: 315 and 320 are the same as 310 and not as 330 for the range, 350 as 340 and 370 as 360 for the mode.
    /// </summary>
    public static float ShadowRate(float rate) => 0;

    // Bones. "Exact" means that all bones that the rule is for have the numbers of the recording to the last bit, in every frame. Some things
    // that other players do and MMD does not need no member here, only this list, so that nobody adds them:
    //  - A key of a bone with a fixed axis turns the bone as it is, about whatever axis (move_rig, 軸固定, frames 60 and 80: 90 degrees about Y, Z).
    //  - The flag for local append has no effect (move_rig, ローカル is as 回転移動 in all frames).
    //  - A bone that itself follows another passes on its whole movement by append, own keys included (move_rig, 多重先, frames 301 to 399).
    //  - IK does not start from the bend of the frame before (move_rig, IK制限なし: straight again when its goal is back, frames 200 to 300;
    //    and all IK is exact without anything of that frame).

    /// <summary>
    /// The frame that MMD calculates bones and morphs for: it has the time in seconds, in single precision, and where 30 times that is a little
    /// more than the frame, as at 241 and 490, it takes the larger number. Confirmed by sample2 (490, without this 左髪６ is 0.06 off) and
    /// by move_basic_60, which has half frames too.
    /// </summary>
    public static float FrameOfBones(float frame) => MathF.Max(frame, frame / 30f * 30f);

    /// <summary>
    /// What stands for the frame while a model is hidden: it goes on moving. If it stops, that is the frame before
    /// <paramref name="hiddenSince"/>. Confirmed by move_basic, bone ﾈｸﾀｲＩＫ, frames 215, 220, 225: 21.5, 22, 22.5 along X.
    /// </summary>
    /// <param name="hiddenSince">The frame of the key that hides it.</param>
    public static float FrameWhileHidden(float frame, int hiddenSince) => frame;

    /// <summary>
    /// The frame at which a bone jumps from one of its keys to the next instead of moving there, or -1: when an outer parent of just this bone begins,
    /// ends or changes on the way, the bone keeps the earlier key up to there and has the later one from there on. Confirmed by move_parent,
    /// センター of ミク (keys 0 and 300, parent from 140 to 180: jumps at 140) and of ルカ (keys 0, 150, 300, parents 30, 80 to 110: jumps at 30,
    /// and moves evenly after 150, although the model as a whole gets a parent at 230). Undecided when the change is at the later key
    /// itself; here the bone waits for that key.
    /// </summary>
    /// <param name="from">The frame of the earlier key.</param>
    /// <param name="to">That of the later one.</param>
    /// <param name="switches">The frames at which the outer parent of the bone changes, in their order.</param>
    public static int JumpBetween(int from, int to, ReadOnlySpan<int> switches)
    {
        foreach (var frame in switches)
        {
            if (frame > from && frame <= to)
            {
                return frame;
            }
        }

        return -1;
    }

    /// <summary>
    /// The place of a bone of a PMD in the order of calculation: first all bones, then IK, then what takes its turn from another bone. Confirmed by
    /// sample3, カイト, bones 左裾１ and 左裾２, which stand before the IK but take the turns of the leg, and by move_parent, ルカ, bone 左足連動.
    /// </summary>
    public static int PmdLayer(Bone bone) =>
        bone.Ik is not null ? 1 : (bone.Flags & (BoneFlags.AppendRotation | BoneFlags.AppendTranslation)) != 0 ? 2 : 0;

    /// <summary>
    /// Whether a bone that hangs on a link of IK, without being a link, target or follower itself, stays where it was before IK: in a PMD.
    /// Confirmed by sample2 and sample3, 亞北ネル, bone 携帯 on 左足, frames 0 to 628 (up to 3 units), and 携帯先. Undecided for a PMX, as none that was
    /// recorded has such a bone; there it follows, as the bones of a layer are calculated again after its IK
    /// (<see cref="FollowersSeeIk"/>).
    /// <para>
    /// Confirmed for every kind of bone by ik_bones, exact: visible, hidden and of the type for bones under IK, before and after the IK in the file, and a child of such a bone.
    /// Also below a bone that physics swings, as <see cref="SwingsOnePictureLate"/> says.
    /// </para>
    /// </summary>
    public static bool IkLeavesBehind(ModelFormat format) => format == ModelFormat.Pmd;

    /// <summary>
    /// Whether what hangs on bones of physics follows them one picture late: yes. MMD calculates the bones of a picture with the movement that physics gave its bones in
    /// the picture before, as their parents saw it; then physics replaces the matrices of its own bones only. So the others make each movement of the body at once and only the
    /// swing late, and IK below a swinging bone reaches from there. Confirmed by alicia_physics, sample1 to 3_physics, physics_1, 1_nofloor, 2 and 3 and ik_bones: every such bone,
    /// also of more than one below, in all frames, to 0.00004. For the legs below an IK that is so but for rounding, see the test.
    /// <para>
    /// Also confirmed: a bone that keys take out of physics follows its keys at once; when they give it back, the first picture still has the movement from before it was taken out (physics_2 and 3,
    /// frame 460), and those without a move of physics (<c>位置合わせ</c>) stand on their parent as it is now. Undecided, as no recording has it: a bone of physics below one that only hangs on another of
    /// physics; append from a swinging bone, which takes the late turn here; a model that hangs on one of another, as <see cref="Project.SolveAfterPhysics"/> says; and
    /// bones that are calculated after physics, which follow at once here.
    /// </para>
    /// <para>Which picture that is at 60 a second: <c>FacetStage.Physics.SwingMemory</c>.</para>
    /// </summary>
    public static bool SwingsOnePictureLate => true;

    /// <summary>
    /// What IK does to a chain with links that physics moves. Where physics moves them all, it leaves them alone: confirmed by the ends of the chains 左髪ＩＫ, 右髪ＩＫ and ﾈｸﾀｲＩＫ of alicia_physics and
    /// sample1 to 3_physics, which hang on such links and are up to 24 units off otherwise.
    /// <para>
    /// Where physics moves only some, it leaves the whole chain alone too, also those that do not swing. Confirmed by v4x_hair, 左髪ＩＫ and 右髪ＩＫ of Tda式初音ミクV4X, whose first link of eight,
    /// the one at the head, has no moving body: it does not turn in any of 152 pictures, and every bone that physics does not move is where it should be to 0.000007. If IK turned the others
    /// only, the end of the hair would be 7.0 units off, and 7.5 if it turned all. So it is in the first picture too, before anything has swung
    /// (<see cref="SceneModel.PhysicsMoves"/>).
    /// </para>
    /// <para>
    /// Undecided, as no recording has it: a chain whose free link is not the first or that has only few swinging ones; one whose links stand still but whose target has a moving body, where IK
    /// goes on here; one that keys take out of physics in part; and one in a PMD.
    /// </para>
    /// </summary>
    internal static SwingingChain IkOnSwinging => SwingingChain.IsLeftAlone;

    /// <summary>
    /// Whether append takes the turn after IK also when the follower is calculated before the IK, in the same layer: yes. Confirmed by move_rig, bone
    /// IK前の付与, frames 301 to 399, which is as 付与IK中 is in the end.
    /// </summary>
    public static bool FollowersSeeIk => true;

    /// <summary>
    /// Whether a bone hangs on its parent although that is calculated later: yes, where the parent was in the frame before
    /// (<see cref="FrameOfLaterParent"/>), without what physics did there. Confirmed by move_rig, bones 先の子 and 物理後の子, exact; with the parent of the
    /// same frame they are up to 0.20 and 0.26 units off. Later is in a PMX the order of layers and physics; in a PMD a larger number.
    /// Undecided for a larger number in a PMD, which none that was recorded has, and for bones inside of an IK (<see cref="LaterBones"/>).
    /// </summary>
    public static bool FollowsLaterParent => true;

    /// <summary>
    /// Whether append takes something from a bone that is calculated later: yes, the shift of the same frame as the keys have it, and the turn of the
    /// frame before with all that append and IK had done to it. Confirmed by move_rig, bones 先の階層 and 物理後への付与, whose sources are of a later layer
    /// and after physics. Undecided for a later one of the same layer: here that is the same, but after an IK of the layer, when append is
    /// calculated again (<see cref="FollowersSeeIk"/>), it is the turn of the same frame.
    /// </summary>
    public static bool AppendsFromLater => true;

    /// <summary>
    /// The part of a turn that append passes on: the same axis, the angle times the rate, whatever the rate is. More than 180
    /// degrees count as the shorter way back, by an angle that is less 6.28 and not 2 pi. In a PMD with a rate of 1 it is the turn itself. Confirmed by
    /// move_pmx, 右目 and 左目, move_rig, 回転半分, 回転逆 and 回転二倍 (frame 80: -79.909 and 40.365 degrees of -159.8175), and by the PMDs, exact.
    /// </summary>
    public static Quaternion AppendedTurn(Quaternion turn, float rate, bool isPmd) => isPmd && rate == 1 ? turn : MmdMath.Part(turn, rate);

    /// <summary>A bone's own turn together with an appended one: a child turns by the appended one first. Confirmed by move_pmx, bone 右目, frames 90 and 110.</summary>
    public static Quaternion WithAppended(Quaternion own, Quaternion appended) => MmdMath.Multiply(own, appended);

    /// <summary>The way back: a bone's own turn.</summary>
    internal static Quaternion WithoutAppended(Quaternion both, Quaternion appended) => MmdMath.Multiply(both, Quaternion.Inverse(appended));

    /// <summary>
    /// Whether bones after physics that follow a bone of physics by append take what physics did to it, as its parent sees that: yes, because
    /// following such bones is what they are for. Otherwise they take its keys. Undecided, as no model at hand has bones after physics that follow a body.
    /// </summary>
    public static bool AppendSeesPhysics => true;

    /// <summary>
    /// Whether append also moves a bone that is calculated after physics, and not only turns it: no. Confirmed by move_rig, bones 物理後付与 and
    /// 物理後ローカル, frames 301 to 399. Undecided whether it would if the source had keys that move it; here the source only follows another bone.
    /// </summary>
    public static bool AppendShiftsAfterPhysics => false;

    /// <summary>The turn of a bone's keys together with that of a morph: a child turns by the key first. Confirmed by move_rig, bone モーフとキー.</summary>
    public static Quaternion WithMorph(Quaternion own, Quaternion morph) => MmdMath.Multiply(morph, own);

    /// <summary>The way back: the turn of the keys.</summary>
    internal static Quaternion WithoutMorph(Quaternion both, Quaternion morph) => MmdMath.Multiply(Quaternion.Inverse(morph), both);

    /// <summary>
    /// Which of its morphs a flip morph switches on, all others staying off: its slider is divided into one part more than it has morphs, and in the first
    /// part there is none. The chosen one gets the rate that stands beside it, whatever the slider says. That is how PMX 2.1 describes these morphs as far
    /// as we know it. Undecided: that MMD does so, as no model at hand has one, and what a slider beyond 0 and 1 does; here it is the
    /// nearest end.
    /// </summary>
    /// <returns>Position in <see cref="Morph.Groups"/>, or -1 for none.</returns>
    public static int FlipChoice(float slider, int count) => (int)Math.Clamp((count + 1) * slider, 0, count) - 1;

    /// <summary>
    /// What a bone's own movement comes on top of while it hangs on a bone of another model: without a movement of its own it is just where that
    /// bone is, wherever its place in the model file. The others: that place is added (<c>parent</c> alone), or it keeps the distance that both
    /// have in their files (<c>-parentRest</c> instead of <c>-rest</c>). Confirmed by move_parent, frames 30 to 109 and 140 to 179 for センター,
    /// 200 to 229 for ルカ's 左足ＩＫ, exact.
    /// <para>
    /// MMD has a fault that we do not copy: a bone that has an outer parent at some time and only one key of its own is not a number there, in every
    /// frame until that parent ends, and with it what depends on it, such as the leg of an IK bone. Here such a bone simply
    /// hangs on its parent. That is why 左足ＩＫ has two keys in move_parent.
    /// </para>
    /// </summary>
    /// <param name="rest">Where the bone is in its model file.</param>
    /// <param name="parentRest">Where the other one is in its.</param>
    /// <param name="parent">The other one's world matrix.</param>
    public static Matrix4x4 OnOutsideParent(Vector3 rest, Vector3 parentRest, in Matrix4x4 parent) => MmdMath.Multiply(Matrix4x4.CreateTranslation(-rest), parent);

    /// <summary>The same for a model as a whole: its origin is where the bone is. Confirmed by move_parent, ルカ, frames 230 to 259, exact.</summary>
    public static Matrix4x4 WholeModelOnOutsideParent(Vector3 parentRest, in Matrix4x4 parent) => parent;

    /// <summary>
    /// The frame from which a model takes its outside parent when that is calculated later: the one before, as MMD goes through the
    /// models one after the other. Confirmed by move_parent, bone センター of ミク, frames 140 to 179, and move_parent_swapped, bone センター of ルカ,
    /// frames 30 to 109, both exact.
    /// <para>
    /// Only the parent itself is taken from there. Where MMD, playing in order, would go back further, this does not, so that a time always gives the
    /// same picture: a later parent of a later parent is one frame late, not two; in a ring the first model of the frame before hangs on nothing
    /// where MMD would carry on all that was played; and with 60 pictures per second "the frame before" is a whole frame, not half a one.
    /// </para>
    /// </summary>
    public static float FrameOfLaterParent(float frame) => Math.Max(0, frame - 1);

    /// <summary>
    /// The most frames before a frame that are solved for it, in which later bones are taken from the frame before that (<see cref="FollowsLaterParent"/>,
    /// <see cref="AppendsFromLater"/>). Bones whose way back is longer, or a ring, for which MMD goes back to the first picture it showed, begin in the
    /// earliest of these frames as if everything had been calculated in time. No model at hand needs more than 1.
    /// </summary>
    public const int MostEarlierFrames = 8;

    /// <summary>
    /// Whether a link that also follows another bone keeps in IK what append gave it: no. The first step still sees the bone where append put it, but IK
    /// then goes on from the turn of its keys, and nothing is added at the end. Confirmed by move_rig, bones 付与IK中 and 付与IK根, frames 301 to 399.
    /// </summary>
    public static bool IkKeepsAppend => false;

    /// <summary>
    /// How many passes IK makes: as many as the file says, but 25 when it says less than 4. Confirmed with 3 by the toes of the samples and by move_rig,
    /// IK制限なし, frames 152 to 199, and with 8, 12, 15, 20 and 40. Undecided: 4 to 7, of which none was recorded, and 1 and 2, which are taken to be as 3; an
    /// IK with 0 does nothing here. At most 256, as no real model
    /// has more and a file may ask for billions.
    /// <para>
    /// A long chain goes on until it is there, whatever the file says. Confirmed by the work with ニコニ立体ちゃん (recording alicia), 右髪IK and 左髪IK, 8 links and 10 in the file:
    /// every one of 3618 frames is exact, after 1 to 102 passes, and none ended before its goal. Undecided: whether the number of links is the reason. What else sets these two
    /// apart is that they are of a PMX with a limit of only 5 degrees. Chains of up to 5 links (PMD, limit 0.12, 8 and 15 passes) end as the file says, exact. So
    /// the border between 5 and 8 links is a guess, and so are the 256.
    /// Certain is only: at least 102 passes for these 8 links (101 is 0.009 off). As well fit 256 for every limit below 0.1 rad, whatever the number of links, and twice links times passes for more than 5.
    /// </para>
    /// </summary>
    public static int IkPasses(int ofTheFile, int links) => links > 5 ? 256 : ofTheFile < 4 ? 25 : Math.Min(ofTheFile, 256);

    /// <summary>
    /// Whether IK is at its end, all links included, because the target lies in the direction of the goal as one link sees them. Confirmed by all
    /// recordings: it goes on with 9.99972e-8 (physics_0, 左足, frame 312) and ends with 9.99832e-8 (sample3).
    /// </summary>
    /// <param name="across">The cross product of the two directions, which are of length 1.</param>
    public static bool IkIsDone(Vector3 across) => !(MmdMath.Dot(across, across) > 9.999e-8f);

    /// <summary>
    /// The largest turn of a link in one step of IK: the limit of the file for the first link, twice that for the second, and so on. Confirmed by
    /// move_rig, IK制限なし根 (0.5 radians), frames 158 to 161, and by all IK, exact.
    /// </summary>
    /// <param name="link">From 0, as in the file.</param>
    public static float IkStep(float limit, int link) => limit * (link + 1);

    /// <summary>
    /// Whether a pass of IK still looks for the right side to bend to: in the first half of the passes a link that may turn about one
    /// axis only turns about just that axis, by the whole angle, and an angle beyond a limit is mirrored at it (<see cref="IkAngle"/>). Confirmed by
    /// move_pmx, the legs, and move_rig, IKのZ, IKのY, IK三軸 and 広いIK, exact.
    /// </summary>
    /// <param name="pass">From 0.</param>
    public static bool IkSeeksBend(int pass, int passes) => pass < passes / 2;

    /// <summary>One angle of a link, held within its limits. Confirmed by the same bones as <see cref="IkSeeksBend"/>.</summary>
    public static float IkAngle(float angle, float min, float max, bool seeksBend)
    {
        if (angle < min)
        {
            var mirrored = (2 * min) - angle;
            return seeksBend && mirrored <= max ? mirrored : min;
        }

        if (angle > max)
        {
            var mirrored = (2 * max) - angle;
            return seeksBend && mirrored >= min ? mirrored : max;
        }

        return angle;
    }

    /// <summary>
    /// In which order the turn of a link is taken apart into the three angles that have limits: so that the one in the middle, which is told
    /// apart only up to 90 degrees, is one that stays below. Confirmed by move_rig, IK三軸, IKのY and 広いIK, exact.
    /// </summary>
    internal static IkChain.AngleOrder OrderOfAngles(Vector3 min, Vector3 max)
    {
        const float quarter = MathF.PI / 2;
        return min.X > -quarter && max.X < quarter ? IkChain.AngleOrder.Zxy
            : min.Y > -quarter && max.Y < quarter ? IkChain.AngleOrder.Xyz
            : IkChain.AngleOrder.Yzx;
    }

    /// <summary>
    /// The largest angle in the middle of the three, in radians; that is 88 degrees. At 90 the other two could not be told apart. Confirmed by
    /// move_rig, bone 広いIK中.
    /// </summary>
    public const float IkSteepest = 1.535889f;

    /// <summary>
    /// Whether a link is the knee of a PMD, whose file has no limits: by its name. Such a link turns about X only, in all passes, and always to
    /// the back (<see cref="BendKnee"/>). Confirmed by the legs of all PMDs, exact.
    /// </summary>
    public static bool IsPmdKnee(ModelFormat format, string bone) => format == ModelFormat.Pmd && bone.Contains("ひざ", StringComparison.Ordinal);

    /// <summary>
    /// For each bone, whether MMD takes its moves when it loads a motion (VMD) into a model; of the others it takes only the turns. When it opens a project it takes all, and FacetStage takes all in both cases.
    /// MMD gives each bone a kind and takes the moves of the kinds 0, 1 and 2. In a PMD the kind is that of the file. For a PMX it is found in these steps, of which a later one replaces what was before:
    /// 0 at first, 1 when the bone can be moved, 8 when it turns about one axis alone, 7 when it is not visible; then for each IK, in the order of the bones, 2 for the bone of the IK itself, 6 for its
    /// target and 4 for the links of its chain.
    /// <para>
    /// Confirmed by bake_vmd (v4x_hair): the bones of the skirt, kind 0, are moved, and ﾈｸﾀｲ１ and ﾈｸﾀｲ２, kind 4, are only turned. Undecided: the kinds 6, 7 and 8, and all of a PMD. For these there is
    /// only the condition with which MMD 9.32 loads a motion, and no recording. Also undecided: an IK whose target is no bone. It is gone since the file was read (PmxReferences.Repair), so it does not count here.
    /// </para>
    /// </summary>
    public static bool[] TakesMoveFromMotion(ModelData model)
    {
        const byte turns = 0, moves = 1, ik = 2, link = 4, target = 6, hidden = 7, oneAxis = 8;
        var kinds = Array.ConvertAll(model.Bones, bone => model.Format == ModelFormat.Pmd ? bone.PmdKind
            : !bone.Flags.HasFlag(BoneFlags.Visible) ? hidden : bone.Flags.HasFlag(BoneFlags.FixedAxis) ? oneAxis : bone.Flags.HasFlag(BoneFlags.Movable) ? moves : turns);
        if (model.Format != ModelFormat.Pmd)
        {
            foreach (var (i, bone) in model.Bones.Index())
            {
                if (bone.Ik is { } its)
                {
                    kinds[i] = ik;
                    kinds[its.Target] = target;
                    foreach (var part in its.Links)
                    {
                        kinds[part.Bone] = link;
                    }
                }
            }
        }

        return Array.ConvertAll(kinds, kind => kind is turns or moves or ik);
    }

    /// <summary>What a step of IK leaves of the turn of such a knee: when it bends to the front, the same bend to the back.</summary>
    public static Quaternion BendKnee(Quaternion turn) => turn.X > 0 ? new Quaternion(-turn.X, turn.Y, turn.Z, turn.W) : turn;
}
