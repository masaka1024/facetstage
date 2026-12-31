#nullable enable
using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Physics;

/// <summary>What the models of a project were told for a picture, to see whether an edit tells them anything else. The memory is used again.</summary>
internal sealed class RememberedInputs
{
    private sealed class Inputs(SceneModel model)
    {
        public Vector3[] Moves { get; } = new Vector3[model.Moves.Length];
        public Quaternion[] Rotations { get; } = new Quaternion[model.Rotations.Length];
        public bool[] IkOn { get; } = new bool[model.IkOn.Length];
        public bool[] PhysicsOff { get; } = new bool[model.PhysicsOff.Length];
        public OutsideParent[] Parents { get; } = new OutsideParent[model.OutsideParents.Length];
        public float[] Morphs { get; } = new float[model.Morphs.Length];
        public OutsideParent RootParent { get; set; }
        public bool Visible { get; set; }
    }

    private Inputs[] _models = [];

    /// <param name="models">Always the same ones.</param>
    public void Keep(ReadOnlySpan<SceneModel> models)
    {
        if (_models.Length != models.Length)
        {
            _models = [.. models.ToArray().Select(m => new Inputs(m))];
        }

        for (var i = 0; i < models.Length; i++)
        {
            var (model, its) = (models[i], _models[i]);
            model.Moves.CopyTo(its.Moves);
            model.Rotations.CopyTo(its.Rotations);
            model.IkOn.CopyTo(its.IkOn);
            model.PhysicsOff.CopyTo(its.PhysicsOff);
            model.OutsideParents.CopyTo(its.Parents);
            model.Morphs.CopyTo(its.Morphs);
            (its.RootParent, its.Visible) = (model.RootParent, model.Visible);
        }
    }

    public bool AreThoseOf(ReadOnlySpan<SceneModel> models)
    {
        for (var i = 0; i < models.Length; i++)
        {
            var (model, its) = (models[i], _models[i]);
            if (model.Visible != its.Visible || model.RootParent != its.RootParent || !model.Moves.SequenceEqual(its.Moves) || !model.Rotations.SequenceEqual(its.Rotations)
                || !model.IkOn.SequenceEqual(its.IkOn) || !model.PhysicsOff.SequenceEqual(its.PhysicsOff) || !model.OutsideParents.SequenceEqual(its.Parents)
                || !model.Morphs.SequenceEqual(its.Morphs))
            {
                return false;
            }
        }

        return true;
    }
}
