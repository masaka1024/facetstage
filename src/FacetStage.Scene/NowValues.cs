using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// What MMD's panels show at a frame when nothing was changed by hand: the motion of a project, with the numbers and units of the project. Models whose
/// files are missing have theirs too.
/// </summary>
public sealed class NowValues
{
    private readonly PmmDocument _document;
    private readonly Func<PmmBoneRef, bool> _isThere;

    public NowValues(PmmDocument document)
    {
        var bones = new ProjectBones(document);
        (_document, _isThere) = (document, bone => bones.Find(bone) is not null);
    }

    /// <summary>The project at a frame. What is selected and what does not follow the motion stays; parts in which nothing changes are the same objects.</summary>
    public PmmDocument At(int frame) => StageAt(frame) with { Models = [.. _document.Models.Select((_, i) => ModelAt(i, frame))] };

    /// <summary>
    /// The project as MMD has it when it was just opened: light and range of the self shadow are those of the keys at the current frame, whatever was saved as their values of now, while
    /// camera, accessories, gravity and models keep what was saved. Confirmed by the recording control_stage. To be done once with what was read, before it is edited and drawn.
    /// </summary>
    public PmmDocument WhenOpened()
    {
        var (settings, light) = (_document.Settings, Light(_document.Settings.CurrentFrame));
        var distance = SelfShadow(settings.CurrentFrame).Distance;
        return light == _document.LightNow && distance == settings.SelfShadowDistance ? _document
            : _document with { LightNow = light, Settings = settings with { SelfShadowDistance = distance } };
    }

    /// <summary>The same for all but the models: what camera mode shows.</summary>
    public PmmDocument StageAt(int frame)
    {
        var (camera, _, viewAngle) = Camera(frame);
        return _document with
        {
            CameraNow = camera,
            View = _document.View with { ViewAngle = viewAngle },
            LightNow = Light(frame),
            GravityNow = Gravity(frame),
            Accessories = [.. _document.Accessories.Select((a, i) => Accessory(i, frame) is var now && now == a.Now ? a : a with { Now = now })],
            Settings = _document.Settings with { CurrentFrame = frame, SelfShadowDistance = SelfShadow(frame).Distance, SelfShadowMode = null },
        };
    }

    /// <summary>The same for one model.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public PmmModel ModelAt(int place, int frame)
    {
        var model = _document.Models[place];
        var (now, old, isVisible) = (ModelMotion.ValuesAt(model, frame, _isThere), model.Now, ModelMotion.DisplayAt(model, frame, out _).IsVisible);
        var isSame = isVisible == model.IsVisible && now.Bones.SequenceEqual(old.Bones) && now.Morphs.SequenceEqual(old.Morphs) && now.Ik.SequenceEqual(old.Ik)
            && now.Parents.SequenceEqual(old.Parents);
        return isSame ? model : model with { Now = now, IsVisible = isVisible };
    }

    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="bone">Position in <see cref="PmmModel.BoneNames"/>.</param>
    public PmmBoneNow Bone(int model, int bone, int frame) => ModelMotion.BoneAt(_document.Models[model], bone, frame, _isThere);

    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="morph">Position in <see cref="PmmModel.MorphNames"/>.</param>
    public float Morph(int model, int morph, int frame) => ModelMotion.MorphAt(_document.Models[model], morph, frame);

    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    public (bool IsVisible, ImmutableArray<bool> Ik, ImmutableArray<PmmParentNow> Parents) Display(int model, int frame)
    {
        var key = ModelMotion.DisplayAt(_document.Models[model], frame, out var parents);
        return (key.IsVisible, key.Ik, parents);
    }

    /// <summary>
    /// The view angle, in degrees, stands in <see cref="PmmView"/>. When the camera follows a bone MMD has the position in the eye too, as the recording
    /// orders shows, and so nowhere the distance of the key. Else X and Y of the eye are in no key; they stay, as in a sample that MMD saved.
    /// </summary>
    public (PmmCameraNow Now, float Distance, float ViewAngle) Camera(int frame)
    {
        var from = _document.Camera.Before(frame, out var to, out var t);
        var (position, distance, angle, viewAngle) = ProjectCamera.Between(from, to, t);
        var eye = from.Follow.IsBone ? position : _document.CameraNow.Eye with { Z = distance };
        return (new PmmCameraNow(position, eye, angle, from.IsPerspectiveOff, from.Follow), distance, viewAngle);
    }

    public PmmLightNow Light(int frame)
    {
        var from = _document.Light.Before(frame, out var to, out _);
        var light = new ProjectLight([from, to]).At(frame);
        return new PmmLightNow(light.Color, light.Direction);
    }

    /// <summary>
    /// ASSUMED: that MMD's panel shows the number of the noise on its way between two keys, as it shows the strength; what it writes there nobody recorded. A project that another program, or an earlier version of this one,
    /// saved between such keys with the number of the key before is then taken for one with a value that is not registered.
    /// </summary>
    public PmmGravityNow Gravity(int frame)
    {
        var from = _document.Gravity.Before(frame, out var to, out _);
        var gravity = new ProjectGravity([from, to]).At(frame);
        return new PmmGravityNow(gravity.Strength, gravity.Noise ?? from.Noise, gravity.Direction, from.UsesNoise);
    }

    /// <summary>The mode as in <see cref="PmmSelfShadowKey.Mode"/>. That of now can be another, see <see cref="PmmSettings.SelfShadowMode"/>.</summary>
    public (int Mode, float Distance) SelfShadow(int frame)
    {
        var from = _document.SelfShadow.Before(frame, out var to, out _);
        return (from.Mode, new ProjectSelfShadow([from, to]).At(frame).Distance);
    }

    /// <param name="accessory">Position in <see cref="PmmDocument.Accessories"/>.</param>
    public PmmAccessoryKey Accessory(int accessory, int frame)
    {
        var (keys, old) = (_document.Accessories[accessory].Keys, _document.Accessories[accessory].Now);
        var key = keys.Before(frame, out var to, out var t);
        var place = MmdAssumptions.AccessoryPlaceRate(t);
        return key with
        {
            Frame = old.Frame,
            IsSelected = old.IsSelected,
            Place = old.Place,
            Transparency = (int)MathF.Round(Interpolation.Mix(key.Transparency, to.Transparency, t), MidpointRounding.AwayFromZero),
            Position = Interpolation.Mix(key.Position, to.Position, place),
            Turn = Interpolation.Mix(key.Turn, to.Turn, place),
            Size = Interpolation.Mix(key.Size, to.Size, t),
        };
    }
}
