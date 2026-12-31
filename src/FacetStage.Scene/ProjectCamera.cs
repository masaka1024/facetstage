using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>Where the camera is at a time, for <see cref="Camera"/>.</summary>
/// <param name="Rotation">Radians, as <see cref="Camera.Rotation"/>.</param>
/// <param name="FieldOfView">Vertical, in radians.</param>
public readonly record struct CameraValues(Vector3 Target, float Distance, Vector3 Rotation, float FieldOfView, bool IsPerspective)
{
    /// <summary>One object, for a <see cref="FrameState"/>.</summary>
    public Camera ToCamera(float aspect) => new(Target, Distance, Rotation, FieldOfView, aspect, IsPerspective);
}

/// <summary>The motion of the camera.</summary>
public sealed class ProjectCamera
{
    /// <summary>MMD's panel goes from 1 to 125 degrees; what lies outside can only come from a damaged file.</summary>
    private const float SmallestAngle = 1, LargestAngle = 179;

    private const double Unit = MmdAssumptions.CameraCurveUnit;

    private readonly record struct Key(
        int Frame, float Distance, Vector3 Position, Vector3 Angle, OutsideParent Follow, bool IsPerspective, float ViewAngle,
        KeyCurve X, KeyCurve Y, KeyCurve Z, KeyCurve Rotation, KeyCurve ToDistance, KeyCurve ToViewAngle);

    /// <summary>The camera of a new project.</summary>
    private static readonly Key Start = new() { Distance = -45, Position = new Vector3(0, 10, 0), IsPerspective = true, ViewAngle = 30 };

    private readonly IReadOnlyList<PmmCameraKey> _keys;
    private readonly Func<PmmBoneRef, OutsideParent> _findParent;
    private readonly KeyTrack<Key> _track;

    /// <summary>What the panel shows, and the bone in it. Null for a camera that was made of keys alone.</summary>
    private readonly (PmmCameraNow Values, float ViewAngle, OutsideParent Follow)? _now;

    /// <param name="findParent">What the bone that the camera follows means, or none when it is missing.</param>
    public ProjectCamera(IReadOnlyList<PmmCameraKey> keys, Func<PmmBoneRef, OutsideParent> findParent)
    {
        (_keys, _findParent) = (keys, findParent);
        _track = new KeyTrack<Key>([.. keys.Select(k => Convert(k, findParent(k.Follow)))], k => k.Frame, Start);
    }

    private ProjectCamera(ProjectCamera before, PmmCameraNow now, float viewAngle)
    {
        (_keys, _findParent, _track) = (before._keys, before._findParent, before._track);
        _now = (now, viewAngle, _findParent(now.Follow));
    }

    /// <summary>The same camera after an edit, in a project with the same models.</summary>
    /// <param name="viewAngle">What the panel shows now, in degrees.</param>
    internal ProjectCamera With(ImmutableArray<PmmCameraKey> keys, PmmCameraNow now, float viewAngle)
    {
        var isSame = _keys is ImmutableArray<PmmCameraKey> old && old == keys;
        return isSame && _now is { } its && ReferenceEquals(its.Values, now) && its.ViewAngle == viewAngle ? this
            : new ProjectCamera(isSame ? this : new ProjectCamera(keys, _findParent), now, viewAngle);
    }

    private static Key Convert(PmmCameraKey key, OutsideParent follow)
    {
        KeyCurve Curve(CameraCurve curve) => KeyCurves.Of(key, curve);
        return new Key(
            key.Frame, key.Distance, key.Position, key.Angle, follow, MmdAssumptions.IsPerspective(key.IsPerspectiveOff), key.ViewAngle,
            Curve(CameraCurve.X), Curve(CameraCurve.Y), Curve(CameraCurve.Z), Curve(CameraCurve.Rotation), Curve(CameraCurve.Distance), Curve(CameraCurve.ViewAngle));
    }

    /// <summary>The frame of the last key.</summary>
    public int LastFrame => _track.LastFrame;

    /// <param name="bones">Of the same frame; asked only when the camera follows one.</param>
    public CameraValues At(float frame, BoneWorldSource bones)
    {
        ref readonly var from = ref _track.Before(frame, out var to, out var t);
        var (position, away, angle, view) = Between(from, to, t, from.Follow == to.Follow);
        return Values(position, away, angle, view, from.Follow, from.IsPerspective, bones);
    }

    /// <summary>
    /// What the panel shows now. Unlike the keys it can have the eye beside the line to the middle, and MMD shows that while it stands: recorded with sample2, whose view then is moved by
    /// just that. That sample was saved in camera mode; of a file that was saved while a model was edited <see cref="CameraInFile.Read"/> has made the same. ASSUMED: that the place counts
    /// while it follows a bone, where the eye has the same numbers.
    /// </summary>
    /// <param name="frame">The one of now. Counts only when the bone that the camera follows is missing: then the distance stands in the key alone.</param>
    /// <param name="bones">As for <see cref="At"/>.</param>
    public CameraValues Now(float frame, BoneWorldSource bones)
    {
        var (now, viewAngle, follow) = _now ?? throw new InvalidOperationException("The camera was made of keys alone.");
        if (!now.Follow.IsBone)
        {
            var view = CameraInFile.ViewOf(now, viewAngle);
            return view with { FieldOfView = InRange(viewAngle) };
        }

        var away = now.Eye.Z;
        if (follow.IsNone)
        {
            ref readonly var from = ref _track.Before(frame, out var to, out var t);
            away = Between(from, to, t, from.Follow == to.Follow).Distance;
        }

        return Values(now.Position, away, now.Angle, viewAngle, follow, MmdAssumptions.IsPerspective(now.IsPerspectiveOff), bones);
    }

    /// <param name="away">Negative in front.</param>
    /// <param name="view">Degrees.</param>
    private static CameraValues Values(Vector3 position, float away, Vector3 angle, float view, OutsideParent followed, bool isPerspective, BoneWorldSource bones)
    {
        var rotation = CameraInFile.RotationOf(angle);
        var distance = -away;
        if (followed is { Model: { } model } follow)
        {
            (position, distance, rotation) = MmdAssumptions.Followed(position, rotation, bones(model, follow.Bone));
        }

        return new CameraValues(
            position,
            distance,
            rotation,
            InRange(view),
            isPerspective);
    }

    /// <summary>Of degrees, in radians.</summary>
    private static float InRange(float view) => Math.Clamp(view, SmallestAngle, LargestAngle) * MathF.PI / 180;

    /// <summary>What the panel of the camera shows between two keys: all as in the file, whatever the camera follows.</summary>
    internal static (Vector3 Position, float Distance, Vector3 Angle, float ViewAngle) Between(PmmCameraKey from, PmmCameraKey to, float t) =>
        Between(Convert(from, OutsideParent.None), Convert(to, OutsideParent.None), t, from.Follow == to.Follow);

    private static (Vector3 Position, float Distance, Vector3 Angle, float ViewAngle) Between(in Key from, in Key to, float t, bool isSameFollow)
    {
        t = MmdAssumptions.IsCameraCut(from.Frame, to.Frame) ? 0 : t;
        var place = isSameFollow ? t : MmdAssumptions.RateToOtherFollow(t);
        return (
            new Vector3(
                Interpolation.Mix(from.Position.X, to.Position.X, Interpolation.Along(to.X, place, Unit)),
                Interpolation.Mix(from.Position.Y, to.Position.Y, Interpolation.Along(to.Y, place, Unit)),
                Interpolation.Mix(from.Position.Z, to.Position.Z, Interpolation.Along(to.Z, place, Unit))),
            Interpolation.Mix(from.Distance, to.Distance, Interpolation.Along(to.ToDistance, t, Unit)),
            Interpolation.Mix(from.Angle, to.Angle, Interpolation.Along(to.Rotation, t, Unit)),
            MmdAssumptions.ViewAngle(Interpolation.Mix(from.ViewAngle, to.ViewAngle, Interpolation.Along(to.ToViewAngle, t, Unit))));
    }
}
