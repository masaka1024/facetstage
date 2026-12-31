using System.Buffers;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>What the effects of a picture have asked for that goes on while the scene stands still.</summary>
internal sealed class PictureWishes
{
    /// <summary>The time of a clock: the next picture is another one.</summary>
    public bool Clock { get; set; }

    /// <summary>The mouse.</summary>
    public bool Mouse { get; set; }

    /// <summary>What an effect has kept from the picture before: nobody knows when that no longer changes.</summary>
    public bool Past { get; set; }

    public void Clear() => (Clock, Mouse, Past) = (false, false, false);
}

/// <summary>
/// Whether a picture would show the same as the one before. It has a copy of everything that a <see cref="FrameState"/> says, with the bones, morphs and materials of the models, as these are changed in
/// place. Used again for each picture, so that nothing new is needed for it.
/// </summary>
internal sealed class StillPicture
{
    private ArrayBufferWriter<byte> _numbers = new(), _lastNumbers = new();
    private List<object?> _objects = [], _lastObjects = [];

    /// <summary>Takes what is to be drawn now.</summary>
    /// <param name="wishes">Of the last picture: only what its effects have asked for counts. The same scene asks for the same again.</param>
    /// <returns>Whether it is what was taken the last time.</returns>
    public bool Take(FrameState state, OverlayState? overlay, PictureWishes wishes)
    {
        (_numbers, _lastNumbers, _objects, _lastObjects) = (_lastNumbers, _numbers, _lastObjects, _objects);
        _numbers.ResetWrittenCount();
        _objects.Clear();
        AddAll(overlay?.Shapes);
        Add(overlay?.Bodies.Length ?? 0);
        if (overlay is not null)
        {
            // One by one, as there are gaps between them in the memory.
            foreach (ref readonly var body in overlay.Bodies.AsSpan())
            {
                Add(body.Shape);
                Add(body.Size);
                Add(body.World);
                Add(body.IsMoved);
            }
        }

        Add(state, wishes);
        return _numbers.WrittenSpan.SequenceEqual(_lastNumbers.WrittenSpan) && CollectionsMarshal.AsSpan(_objects).SequenceEqual(CollectionsMarshal.AsSpan(_lastObjects));
    }

    /// <summary>Nothing is known of what was drawn last.</summary>
    public void Forget()
    {
        foreach (var numbers in (ReadOnlySpan<ArrayBufferWriter<byte>>)[_numbers, _lastNumbers])
        {
            numbers.ResetWrittenCount();
        }

        _objects.Clear();
        _lastObjects.Clear();
    }

    private void Add(FrameState state, PictureWishes wishes)
    {
        var (camera, light) = (state.Camera, state.Light);
        Add(camera.Target);
        Add(camera.Distance);
        Add(camera.Rotation);
        Add(camera.FieldOfView);
        Add(camera.View);
        Add(camera.Projection);
        Add(camera.IsPerspective);
        _objects.Add(light);
        Add(state.Time);
        Add(state.Elapsed);
        if (wishes.Clock)
        {
            Add(state.Clock?.Time ?? float.NaN);
            Add(state.Clock?.Elapsed ?? float.NaN);
        }

        // Whether there is one also says which of the two times counts.
        Add(state.Clock is not null);
        if (wishes.Mouse)
        {
            Add(state.Mouse.Place);
            Add(state.Mouse.Left);
            Add(state.Mouse.Middle);
            Add(state.Mouse.Right);
        }

        Add(state.Width);
        Add(state.Height);
        Add(state.Antialias);
        Add(state.IsWireframe);
        Add(state.HasMipmaps);
        Add(state.ModelOpacity);
        Add((int)state.ShadowMode);
        Add(state.HasFineShadows);
        Add(state.UsesEffects);
        Add(state.ShadowDistance);
        Add(state.GroundShadow);
        Add(state.GroundShadowStrength);
        Add(state.IsGroundShadowTransparent);
        Add(state.PmdEdgeColor);
        Add(state.Background);
        Add(state.HasAxes);
        Add((int)state.ScreenCapture);
        _objects.Add(state.CapturedFilm);
        _objects.Add(state.Film);
        AddAll(state.EffectTabs);
        AddAll<BackdropState>(state.Backdrops);
        Add(state.Objects.Length);
        foreach (var item in state.Objects)
        {
            Add(item);
        }
    }

    private void Add(ObjectState item)
    {
        var pose = item.Pose;
        _objects.Add(pose);
        _objects.Add(item.File);
        _objects.Add(item.EffectId);
        _objects.Add(item.OwnEffects);
        _objects.Add(item.DefaultEffect);
        _objects.Add(item.SameNameEffect);
        _objects.Add(item.Panel);
        Add(item.Effects.Length);
        foreach (var effect in item.Effects)
        {
            // Without the materials, which can be another list with the same numbers.
            _objects.Add(effect with { Materials = null });
            Add(effect.Materials?.Count ?? -1);
            for (var i = 0; i < effect.Materials?.Count; i++)
            {
                Add(effect.Materials[i]);
            }
        }

        Add(item.World);
        Add(item.Visible);
        Add(item.IsAdditive);
        Add(item.HasModelSelfShadow);
        Add(item.EdgeSize);
        AddAll(pose.Worlds);
        AddAll(pose.Skin);
        AddAll<float>(pose.Morphs);
        AddAll(pose.Weights);
        foreach (var material in pose.Materials)
        {
            Add(material.Diffuse);
            Add(material.Specular);
            Add(material.SpecularPower);
            Add(material.Ambient);
            Add(material.EdgeColor);
            Add(material.EdgeSize);
            Add(material.TextureMultiply);
            Add(material.TextureAdd);
            Add(material.SphereMultiply);
            Add(material.SphereAdd);
            Add(material.ToonMultiply);
            Add(material.ToonAdd);
        }
    }

    /// <summary>One after the other: what lies between them in memory says nothing.</summary>
    private void Add(MouseButton button)
    {
        Add(button.Place);
        Add(button.IsDown);
        Add(button.Time);
    }

    private void Add<T>(T value) where T : unmanaged => AddAll(new ReadOnlySpan<T>(in value));

    private void AddAll<T>(ReadOnlySpan<T> values) where T : unmanaged => _numbers.Write(MemoryMarshal.AsBytes(values));

    private void AddAll<T>(ImmutableArray<T>? values)
    {
        Add(values?.Length ?? -1);
        foreach (var value in values ?? [])
        {
            _objects.Add(value);
        }
    }
}
