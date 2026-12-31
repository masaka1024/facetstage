using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>An accessory at a time: the numbers of its panel, and where that puts it.</summary>
/// <param name="Turn">Radians.</param>
/// <param name="Size">As on the panel; 1 is ten times the file's units.</param>
/// <param name="Opacity">1 is opaque.</param>
/// <param name="World">With the bone that it hangs on.</param>
public readonly record struct AccessoryValues(
    bool IsVisible, Vector3 Position, Vector3 Turn, float Size, float Opacity, bool HasShadow, OutsideParent Parent, Matrix4x4 World);

/// <summary>An accessory that a project plays.</summary>
public sealed class ProjectAccessory
{
    /// <summary>MMD's scale of an accessory of size 1.</summary>
    public const float Scale = 10;

    private readonly record struct Key(
        int Frame, bool IsVisible, float Transparency, OutsideParent Parent, Vector3 Position, Vector3 Turn, float Size, bool HasShadow);

    private readonly Func<PmmBoneRef, OutsideParent> _findParent;
    private readonly KeyTrack<Key> _track;
    private readonly Key _now;

    /// <param name="index">Position in <see cref="PmmDocument.Accessories"/>.</param>
    /// <param name="file">The .x file, and the one that the project names.</param>
    /// <param name="findParent">What the bone it hangs on means, or none when it is missing.</param>
    public ProjectAccessory(int index, LocatedAccessory file, ModelData data, PmmAccessory source, Func<PmmBoneRef, OutsideParent> findParent)
    {
        (Index, File, NamedFile, Data, Source, _findParent) = (index, file.File, file.NamedFile, data, source, findParent);
        _track = new KeyTrack<Key>([.. source.Keys.Select(Convert)], k => k.Frame, new Key { IsVisible = true, Size = 1 });
        _now = Convert(source.Now);
    }

    private ProjectAccessory(ProjectAccessory before, PmmAccessory source)
        : this(before.Index, new LocatedAccessory(before.File, null, before.NamedFile), before.Data, source, before._findParent)
    {
    }

    /// <summary>The same accessory after an edit.</summary>
    /// <param name="source">With the same file, and in a project with the same models.</param>
    internal ProjectAccessory With(PmmAccessory source) => ReferenceEquals(source, Source) ? this : new ProjectAccessory(this, source);

    private Key Convert(PmmAccessoryKey key) => new(key.Frame, key.IsVisible, key.Transparency, _findParent(key.Parent), key.Position, key.Turn, key.Size, key.HasShadow);

    /// <summary>Position in <see cref="PmmDocument.Accessories"/>, which <see cref="EmmObjects"/> uses too.</summary>
    public int Index { get; }

    /// <summary>Full path of the .x file.</summary>
    public string File { get; }

    /// <summary>What the project names, which is what MMD calls the accessory: the same, or a .vac that names the .x file.</summary>
    public string NamedFile { get; }

    public ModelData Data { get; }
    public PmmAccessory Source { get; }

    /// <summary>The frame of the last key.</summary>
    public int LastFrame => _track.LastFrame;

    /// <param name="bones">Of the same frame; asked only when the accessory hangs on one.</param>
    public AccessoryValues At(float frame, BoneWorldSource bones)
    {
        ref readonly var from = ref _track.Before(frame, out var to, out var t);
        var place = MmdAssumptions.AccessoryPlaceRate(t);
        var position = Interpolation.Mix(from.Position, to.Position, place);
        var turn = Interpolation.Mix(from.Turn, to.Turn, place);
        return Values(from, position, turn, Interpolation.Mix(from.Size, to.Size, t), Interpolation.Mix(from.Transparency, to.Transparency, t), bones);
    }

    /// <summary>What the panel shows now. ASSUMED: that MMD draws its whole percents of transparency, where the motion between two keys has parts of them.</summary>
    /// <inheritdoc cref="At"/>
    public AccessoryValues Now(BoneWorldSource bones) => Values(_now, _now.Position, _now.Turn, _now.Size, _now.Transparency, bones);

    private static AccessoryValues Values(in Key key, Vector3 position, Vector3 turn, float size, float transparency, BoneWorldSource bones)
    {
        var world = Matrix4x4.CreateScale(size * Scale) * MmdAssumptions.AccessoryTurn(turn) * Matrix4x4.CreateTranslation(position);
        return new AccessoryValues(
            key.IsVisible, position, turn, size, MmdAssumptions.Opacity(transparency), key.HasShadow,
            key.Parent, key.Parent is { Model: { } model } parent ? world * bones(model, parent.Bone) : world);
    }
}
