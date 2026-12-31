using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>
/// Changes what the panels of the camera mode show: camera, light, self shadow, gravity and accessories, and the settings of the whole project. No key is set: what is changed is lost when the frame changes, unless
/// <see cref="KeyEdits.Register"/> makes keys of it.
/// </summary>
public static class SceneEdits
{
    /// <summary>Degrees, as on MMD's panel.</summary>
    public const int LeastViewAngle = 1, MostViewAngle = 125;

    /// <summary>The largest number on the panel of the self shadow. ASSUMED: MMD's box shows four digits.</summary>
    public const int MostShadowRange = 9999;

    /// <summary>
    /// For the angles of the camera and of accessories, in both directions. It is MMD's: 10, 20 and 30 degrees that were typed there are in its file to the last bit as with this pi
    /// (camera_register), and not as with the exact one.
    /// The window 数値入力(カメラ) of MMD has another, 3.141595 (enter_values_camera), which does not give the numbers of camera_register. Here there is one for both, so that a number means the same
    /// wherever it is typed; that is about a millionth of the angle.
    /// </summary>
    public const float Degree = 3.141592f / 180;

    /// <summary>What <see cref="PmmSelfShadowKey.Distance"/> is counted in: 1 of the panel is a hundred thousandth of it.</summary>
    private const double ShadowUnits = 100_000, ShadowFrom = 10_000;

    /// <summary>What MMD puts there when the camera follows nothing any more: recording camera_follow, after_3.</summary>
    private static readonly Vector3 EyeAfterFollowing = new(0, 0, -20);

    /// <summary>
    /// The camera of now. While it follows a bone its place is one beside that bone, and Z of it is the distance at the same time: MMD has the same numbers in the eye then (orders), so the eye
    /// that is given does not count. When it follows nothing any more and no other eye is given, that would be a place and no distance, and MMD's 20 takes its place.
    /// </summary>
    /// <param name="viewAngle">In whole degrees. One that lies between two keys stays as it is when it is this one, rounded.</param>
    /// <exception cref="EditException">It is no number, or no angle that MMD has.</exception>
    public static PmmDocument SetCamera(PmmDocument document, PmmCameraNow now, int viewAngle)
    {
        if (viewAngle is < LeastViewAngle or > MostViewAngle && viewAngle != Rounded(document.View.ViewAngle))
        {
            throw new EditException(Speech.Say($"視野角は{LeastViewAngle}から{MostViewAngle}までです。変えませんでした。", $"The view angle must be from {LeastViewAngle} to {MostViewAngle}. Nothing was changed."));
        }

        Check(Speech.Say("カメラの位置、角度、距離", "The position, the angle or the distance of the camera"), now.Position, now.Eye, now.Angle);
        var old = document.CameraNow;
        now = now.Follow.IsBone ? now with { Eye = now.Position } : old.Follow.IsBone && now.Eye == old.Eye ? now with { Eye = EyeAfterFollowing } : now;
        return now == old && viewAngle == Rounded(document.View.ViewAngle) ? document : document with
        {
            CameraNow = now == old ? old : now,
            View = viewAngle == Rounded(document.View.ViewAngle) ? document.View : document.View with { ViewAngle = viewAngle },
        };
    }

    /// <summary>The same for the camera alone, with the view angle as it is.</summary>
    public static PmmDocument ChangeCamera(PmmDocument document, Func<PmmCameraNow, PmmCameraNow> change) => SetCamera(document, change(document.CameraNow), Rounded(document.View.ViewAngle));

    /// <summary>
    /// Another bone to follow, or none, as the panel does it. Confirmed by the recording camera_follow: with a model its place, angle and distance all become 0, and with none it stands where
    /// the bone was, 20 away, with the angle that it had. ASSUMED: that another bone of the same model leaves the numbers as they are.
    /// </summary>
    /// <param name="place">Where the bone is in the scene that it has followed. Counts only for none.</param>
    public static PmmDocument Follow(PmmDocument document, PmmBoneRef followed, Vector3 place)
    {
        var now = document.CameraNow;
        if (now.Follow == followed || (!followed.IsBone && !now.Follow.IsBone))
        {
            return document;
        }

        now = !followed.IsBone ? now with { Position = place, Eye = EyeAfterFollowing, Follow = PmmBoneRef.None }
            : now.Follow.IsBone && now.Follow.Model == followed.Model ? now with { Follow = followed }
            : now with { Position = default, Eye = default, Angle = default, Follow = followed };
        return ChangeCamera(document, _ => now);
    }

    /// <summary>初期化: the camera of a new project. ASSUMED, as nobody recorded it: with perspective, and following nothing.</summary>
    public static PmmDocument ResetCamera(PmmDocument document)
    {
        var (now, angle) = (new PmmCameraNow(new Vector3(0, 10, 0), new Vector3(0, 0, -45), default, false, PmmBoneRef.None), 30);
        return now == document.CameraNow && document.View.ViewAngle == angle ? document : document with { CameraNow = now, View = document.View with { ViewAngle = angle } };
    }

    /// <exception cref="EditException">It is no number.</exception>
    public static PmmDocument SetLight(PmmDocument document, PmmLightNow now)
    {
        Check(Speech.Say("照明の色か向き", "The color or the direction of the light"), now.Color, now.Direction);
        return now == document.LightNow ? document : document with { LightNow = now };
    }

    /// <summary>初期化: the light of a new project. ASSUMED, as nobody recorded it.</summary>
    public static PmmDocument ResetLight(PmmDocument document) => SetLight(document, new PmmLightNow(new Vector3(0.602f), new Vector3(-0.5f, -1, 0.5f)));

    /// <param name="mode">See <see cref="PmmSelfShadowKey.Mode"/>.</param>
    /// <param name="distance">As stored, see <see cref="ShadowDistance"/>.</param>
    /// <exception cref="EditException">There is no such mode, or it is no number.</exception>
    public static PmmDocument SetSelfShadow(PmmDocument document, int mode, float distance)
    {
        if (mode is < 0 or > 2)
        {
            throw new EditException(Speech.Say("セルフ影の種類が違います。変えませんでした。", "There is no such kind of self shadow. Nothing was changed."));
        }

        Check(Speech.Say("セルフ影の範囲", "The range of the self shadow"), new Vector3(distance));
        var settings = document.Settings;

        // The one of the motion is not the user's own.
        int? own = mode == new Scene.NowValues(document).SelfShadow(settings.CurrentFrame).Mode ? null : mode;
        return own == settings.SelfShadowMode && distance == settings.SelfShadowDistance ? document
            : document with { Settings = settings with { SelfShadowMode = own, SelfShadowDistance = distance } };
    }

    /// <summary>The mode that the panel shows.</summary>
    public static int ShadowMode(PmmDocument document) => document.Settings.SelfShadowMode ?? new Scene.NowValues(document).SelfShadow(document.Settings.CurrentFrame).Mode;

    /// <exception cref="EditException">It is no number.</exception>
    public static PmmDocument SetGravity(PmmDocument document, PmmGravityNow now)
    {
        Check(Speech.Say("重力の強さか向き", "The strength or the direction of gravity"), now.Direction, new Vector3(now.Strength));
        return now == document.GravityNow ? document : document with { GravityNow = now };
    }

    /// <summary>What the panel of an accessory shows. Another parent leaves the numbers as they are, and with that the accessory goes elsewhere: accessory_register, after_2.</summary>
    /// <param name="accessory">Position in <see cref="PmmDocument.Accessories"/>.</param>
    /// <param name="now">Its frame and whether it is selected do not count.</param>
    /// <exception cref="EditException">It is no number, or it is more than transparent.</exception>
    public static PmmDocument SetAccessory(PmmDocument document, int accessory, PmmAccessoryKey now)
    {
        var source = document.Accessories[accessory];
        Check(Speech.Say($"アクセサリ「{source.Name.Text}」の位置、角度、大きさ", $"The position, the angle or the size of the accessory \"{source.Name.Text}\""), now.Position, now.Turn, new Vector3(now.Size));
        if (now.Transparency is < 0 or > 100 && now.Transparency != source.Now.Transparency)
        {
            throw new EditException(Speech.Say("アクセサリの濃さは0から1までです。変えませんでした。", "The opacity of an accessory must be from 0 to 1. Nothing was changed."));
        }

        now = now with { Frame = source.Now.Frame, IsSelected = source.Now.IsSelected, Place = source.Now.Place };
        return now == source.Now ? document : document with { Accessories = document.Accessories.SetItem(accessory, source with { Now = now }) };
    }

    /// <summary>加算, which is the same at all frames.</summary>
    /// <param name="accessory">Position in <see cref="PmmDocument.Accessories"/>.</param>
    public static PmmDocument SetAdditive(PmmDocument document, int accessory, bool isAdditive) => document.Accessories[accessory] is var source && source.IsAdditive == isAdditive ? document
        : document with { Accessories = document.Accessories.SetItem(accessory, source with { IsAdditive = isAdditive }) };

    /// <summary>Which accessory the panel shows. MMD's file can name one that is not there.</summary>
    /// <returns>A position in <see cref="PmmDocument.Accessories"/>, or null when there is none.</returns>
    public static int? ShownAccessory(PmmDocument document) => document.Accessories.IsEmpty ? null : Math.Clamp(document.AccessoryPanel.Selected, 0, document.Accessories.Length - 1);

    /// <summary>Where an accessory stands in another state of the same project, by its number and file. A damaged file can have several with the same: then the first is the first, and so on.</summary>
    /// <returns>Null when it is not there.</returns>
    internal static int? PlaceIn(PmmDocument document, PmmDocument from, int place)
    {
        if ((uint)place >= (uint)from.Accessories.Length)
        {
            return null;
        }

        var its = from.Accessories[place];
        var before = from.Accessories.Take(place).Count(IsSame);
        return document.Accessories.Index().Where(a => IsSame(a.Item)).Skip(before).Select(a => (int?)a.Index).FirstOrDefault();

        bool IsSame(PmmAccessory other) => other.Number == its.Number && other.File == its.File;
    }

    /// <summary>MMD's Tr is how much is to be seen, from 0 to 1; the file has the rest, in percent.</summary>
    public static int TransparencyOf(float opacity) => (int)MathF.Round(100 * (1 - opacity), MidpointRounding.AwayFromZero);

    /// <summary>The number on MMD's panel for what the file has: the larger, the further the shadow reaches.</summary>
    public static int ShadowRange(float distance) => (int)Math.Round(Math.Clamp(ShadowFrom - (distance * ShadowUnits), 0, MostShadowRange));

    /// <inheritdoc cref="ShadowRange"/>
    public static float ShadowDistance(int range) => (float)((ShadowFrom - range) / ShadowUnits);

    /// <summary>What the menus 表示, 背景 and 物理演算 set for the whole project. A frame is not among them: to go there is no change.</summary>
    /// <exception cref="EditException">It is a value that MMD does not have. What the project had before can stay, whatever it is.</exception>
    public static PmmDocument SetSettings(PmmDocument document, Func<PmmSettings, PmmSettings> change)
    {
        var (old, now) = (document.Settings, change(document.Settings));
        if (now == old)
        {
            return document;
        }

        // Equals and not ==: a damaged file can have what is no number, and that is the same as before then.
        if ((!now.GroundShadowStrength.Equals(old.GroundShadowStrength) && !(float.IsFinite(now.GroundShadowStrength) && now.GroundShadowStrength >= 0))
            || (!now.FrameRate.Equals(old.FrameRate) && !float.IsFinite(now.FrameRate)) || (now.EdgeColor != old.EdgeColor && !IsColor(now.EdgeColor))
            || (now.PhysicsMode is < 0 or > 3 && now.PhysicsMode != old.PhysicsMode) || (now.ScreenCapture is < 0 or > 3 && now.ScreenCapture != old.ScreenCapture))
        {
            throw new EditException(Speech.Say("MMDに無い設定です。変えませんでした。", "MMD has no such setting. Nothing was changed."));
        }

        return document with { Settings = now };

        static bool IsColor((int Red, int Green, int Blue) color) => (color.Red | color.Green | color.Blue) is >= 0 and <= 255;
    }

    /// <summary>出力サイズ, which is also the shape of the picture in the window.</summary>
    /// <exception cref="EditException">No picture can be so small or so large.</exception>
    public static PmmDocument SetOutputSize(PmmDocument document, int width, int height)
    {
        if ((width, height) == (document.View.Width, document.View.Height))
        {
            return document;
        }

        var view = document.View with { Width = width, Height = height };
        return Scene.Project.SizeOf(view) is not null ? document with { View = view }
            : throw new EditException(Speech.Say($"出力サイズは、幅も高さも1から{Scene.Project.LargestSize}までです。変えませんでした。", $"The width and the height of the screen size must be from 1 to {Scene.Project.LargestSize}. Nothing was changed."));
    }

    /// <summary>As a key of the camera has it.</summary>
    internal static int Rounded(float viewAngle) => (int)MathF.Round(viewAngle, MidpointRounding.AwayFromZero);

    private static void Check(string what, params ReadOnlySpan<Vector3> numbers)
    {
        foreach (var number in numbers)
        {
            if (!float.IsFinite(number.X) || !float.IsFinite(number.Y) || !float.IsFinite(number.Z))
            {
                throw new EditException(Speech.Say($"{what}が、正しい数ではありません。変えませんでした。", $"{what} is not a correct number. Nothing was changed."));
            }
        }
    }
}
