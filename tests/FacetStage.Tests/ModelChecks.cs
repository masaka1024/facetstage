using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>Structural rules every model read from a real file must satisfy.</summary>
internal static class ModelChecks
{
    public static void Check(ModelData model, string name)
    {
        var vertices = model.Vertices.Length;
        var bones = model.Bones.Length;

        Assert.True(model.Indices.Length % 3 == 0, $"{name}: indices not triangles");
        Assert.True(model.Indices.All(i => (uint)i < (uint)vertices), $"{name}: index out of range");

        var start = 0;
        foreach (var material in model.Materials)
        {
            Assert.True(material.IndexStart == start && material.IndexCount % 3 == 0, $"{name}: material range");
            start += material.IndexCount;
            Assert.InRange(material.TextureIndex, -1, model.Textures.Length - 1);
            Assert.InRange(material.SphereIndex, -1, model.Textures.Length - 1);
            Assert.InRange(material.ToonIndex, -1, material.SharedToon ? 9 : model.Textures.Length - 1);
        }

        Assert.True(start == model.Indices.Length, $"{name}: materials cover {start} of {model.Indices.Length}");

        for (var i = 0; i < bones; i++)
        {
            var bone = model.Bones[i];
            Assert.True(bone.Parent >= -1 && bone.Parent < bones && bone.Parent != i, $"{name}: parent of bone {i}");
            Assert.InRange(bone.TailBone, -1, bones - 1);
            Assert.InRange(bone.AppendParent, -1, bones - 1);
            if (bone.Ik is { } ik)
            {
                Assert.InRange(ik.Target, 0, bones - 1);
                Assert.All(ik.Links, link => Assert.InRange(link.Bone, 0, bones - 1));
            }
        }

        Assert.Equal(model.Bones.Count(b => b.Ik is not null), model.IkOrder.Distinct().Count());
        Assert.All(model.IkOrder, b => Assert.NotNull(model.Bones[b].Ik));

        for (var i = 0; i < vertices; i++)
        {
            var v = model.Vertices[i];
            var sum = v.Weight0 + v.Weight1 + v.Weight2 + v.Weight3;
            Assert.True(bones == 0 || Math.Abs(sum - 1) < 1e-3f, $"{name}: weight sum {sum} at vertex {i}");
            Assert.True(
                Math.Max(Math.Max(v.Bone0, v.Bone1), Math.Max(v.Bone2, v.Bone3)) < Math.Max(bones, 1),
                $"{name}: bone of vertex {i}");
        }

        foreach (var morph in model.Morphs)
        {
            Assert.All(morph.Groups, o => Assert.InRange(o.Morph, 0, model.Morphs.Length - 1));
            Assert.All(morph.Vertices, o => Assert.InRange(o.Vertex, 0, vertices - 1));
            Assert.All(morph.Uvs, o => Assert.InRange(o.Vertex, 0, vertices - 1));
            Assert.All(morph.Bones, o => Assert.InRange(o.Bone, 0, bones - 1));
            Assert.All(morph.Materials, o => Assert.InRange(o.Material, -1, model.Materials.Length - 1));
        }

        foreach (var element in model.DisplayFrames.SelectMany(f => f.Elements))
        {
            Assert.InRange(element.Index, 0, (element.IsMorph ? model.Morphs.Length : bones) - 1);
        }

        Assert.All(model.RigidBodies, r => Assert.InRange(r.Bone, -1, bones - 1));
        Assert.All(model.Joints, j =>
        {
            Assert.InRange(j.RigidBodyA, -1, model.RigidBodies.Length - 1);
            Assert.InRange(j.RigidBodyB, -1, model.RigidBodies.Length - 1);
        });
    }
}
