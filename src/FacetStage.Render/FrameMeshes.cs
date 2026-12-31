using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>
/// The vertices of all models of the scene on the graphics card. Each model is deformed once in a frame, before anything is drawn, and
/// all passes draw the result.
/// </summary>
internal sealed class FrameMeshes(Gpu gpu) : IDisposable
{
    private readonly Dictionary<SceneModel, MeshDeformer> _deformers = new(ReferenceEqualityComparer.Instance);

    /// <summary>Those that this frame draws.</summary>
    private readonly HashSet<MeshDeformer> _used = [];

    /// <summary>The draw that is looked at, only here to be used again.</summary>
    private readonly DrawState _draw = new();

    /// <summary>For tests.</summary>
    public int Count => _deformers.Count;

    /// <summary>For tests: what belongs to a model, null when nothing of it was drawn yet.</summary>
    public MeshDeformer? Find(SceneModel model) => _deformers.GetValueOrDefault(model);

    /// <summary>
    /// To be called at the start of each recording. Records what moves the vertices of everything that the frame draws, also those of outlines
    /// and ground shadows. If the recording is dropped, <see cref="NotSent"/> has to be called.
    /// </summary>
    public void Update(CommandContext context, FrameState state, FrameWork work)
    {
        _used.Clear();
        RemoveOthers(state.Objects);
        Update(context, state, work.ShadowMap);
        foreach (var offscreen in work.Offscreens)
        {
            Update(context, state, offscreen.Items);
        }

        Update(context, state, work.PreEffects);
        Update(context, state, work.PostEffects);
        Update(context, state, work.Items);
        _draw.Clear();
        foreach (var deformer in _used)
        {
            deformer.MakeOutlines(context);
        }
    }

    /// <summary>The graphics card has nothing of what the last <see cref="Update"/> recorded.</summary>
    public void NotSent()
    {
        foreach (var deformer in _used)
        {
            deformer.NotSent();
        }
    }

    /// <summary>Sets what a material is drawn with; gives what the vertices contain.</summary>
    /// <param name="draw">Of an item of the frame that <see cref="Update"/> was given.</param>
    public VertexLayout Set(CommandContext context, DrawState draw) => _deformers[draw.State.Pose].Set(context, ObjectMesh.KeyOf(draw));

    public void Dispose()
    {
        foreach (var deformer in _deformers.Values)
        {
            deformer.Dispose();
        }

        _deformers.Clear();
        _used.Clear();
    }

    private void Update(CommandContext context, FrameState state, DrawItem[] items)
    {
        foreach (var item in items)
        {
            var model = state.Objects[item.Object].Pose;
            if (model.Data.Vertices.Length == 0 || model.Data.Indices.Length == 0)
            {
                continue;
            }

            if (!_deformers.TryGetValue(model, out var deformer))
            {
                _deformers.Add(model, deformer = new MeshDeformer(gpu, model.Data));
            }

            if (_used.Add(deformer))
            {
                deformer.Update(context, model);
            }

            _draw.Set(state, item.Object, item.Material, item.Pass, -1, default, null!);
            if (ObjectMesh.KeyOf(_draw) is { IsColored: true } key)
            {
                deformer.WantOutline(key.Color, key.Width);
            }
        }
    }

    /// <summary>Lets go of models that are no longer in the scene. A hidden one stays, as it can be shown again at any time.</summary>
    private void RemoveOthers(ObjectState[] objects)
    {
        foreach (var (model, deformer) in _deformers)
        {
            var isThere = false;
            foreach (var item in objects)
            {
                isThere |= item.Pose == model;
            }

            if (!isThere)
            {
                deformer.Dispose();
                _deformers.Remove(model);
            }
        }
    }
}
