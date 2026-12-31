namespace FacetStage.Formats;

/// <summary>
/// Replaces references that point outside their list with "none" (or drops the entry), so that
/// later stages can index without checking. MMD tolerates such files, so they are warnings.
/// </summary>
internal static class PmxReferences
{
    public static void Repair(ModelData model)
    {
        var bad = 0;
        var bones = model.Bones.Length;
        var textures = model.Textures.Length;

        int Fix(int index, int count)
        {
            if (index >= -1 && index < count)
            {
                return index;
            }

            bad++;
            return -1;
        }

        T[] Keep<T>(T[] items, Func<T, bool> valid)
        {
            var kept = items.Where(valid).ToArray();
            bad += items.Length - kept.Length;
            return kept;
        }

        static bool In(int index, int count) => (uint)index < (uint)count;

        for (var i = 0; i < model.Vertices.Length; i++)
        {
            ref var v = ref model.Vertices[i];
            v.Bone0 = Fix(v.Bone0, bones);
            v.Bone1 = Fix(v.Bone1, bones);
            v.Bone2 = Fix(v.Bone2, bones);
            v.Bone3 = Fix(v.Bone3, bones);
        }

        foreach (var m in model.Materials)
        {
            m.TextureIndex = Fix(m.TextureIndex, textures);
            m.SphereIndex = Fix(m.SphereIndex, textures);
            m.ToonIndex = m.SharedToon
                ? m.ToonIndex is >= 0 and <= 9 ? m.ToonIndex : Fix(m.ToonIndex, 0)
                : Fix(m.ToonIndex, textures);
        }

        for (var i = 0; i < bones; i++)
        {
            var b = model.Bones[i];
            b.Parent = Fix(b.Parent == i ? int.MinValue : b.Parent, bones);
            b.TailBone = Fix(b.TailBone, bones);
            b.AppendParent = Fix(b.AppendParent, bones);
            if (b.Ik is { } ik)
            {
                ik.Target = Fix(ik.Target, bones);
                ik.Links = Keep(ik.Links, l => In(l.Bone, bones));
                if (ik.Target < 0)
                {
                    b.Ik = null;
                    b.Flags &= ~BoneFlags.Ik;
                }
            }
        }

        model.IkOrder = [.. model.IkOrder.Where(i => In(i, bones) && model.Bones[i].Ik is not null)];

        foreach (var morph in model.Morphs)
        {
            morph.Groups = Keep(morph.Groups, o => In(o.Morph, model.Morphs.Length));
            morph.Vertices = Keep(morph.Vertices, o => In(o.Vertex, model.Vertices.Length));
            morph.Uvs = Keep(morph.Uvs, o => In(o.Vertex, model.Vertices.Length));
            morph.Bones = Keep(morph.Bones, o => In(o.Bone, bones));
            morph.Materials = Keep(morph.Materials, o => o.Material == -1 || In(o.Material, model.Materials.Length));
            morph.Impulses = Keep(morph.Impulses, o => In(o.RigidBody, model.RigidBodies.Length));
        }

        for (var i = 0; i < model.DisplayFrames.Length; i++)
        {
            var frame = model.DisplayFrames[i];
            var elements = Keep(frame.Elements, e => In(e.Index, e.IsMorph ? model.Morphs.Length : bones));
            model.DisplayFrames[i] = frame with { Elements = elements };
        }

        for (var i = 0; i < model.RigidBodies.Length; i++)
        {
            model.RigidBodies[i] = model.RigidBodies[i] with { Bone = Fix(model.RigidBodies[i].Bone, bones) };
        }

        for (var i = 0; i < model.Joints.Length; i++)
        {
            var joint = model.Joints[i];
            model.Joints[i] = joint with
            {
                RigidBodyA = Fix(joint.RigidBodyA, model.RigidBodies.Length),
                RigidBodyB = Fix(joint.RigidBodyB, model.RigidBodies.Length),
            };
        }

        ReferenceLoops.Break(model);

        if (bad > 0)
        {
            model.Warnings.Add($"範囲外を指す参照が {bad} 件あり、無視しました。");
        }
    }
}
