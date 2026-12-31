using System.Numerics;
using System.Text;
using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>Writes a small model of our own. Each bone carries a little block to be seen.</summary>
internal static class SmallPmx
{
    // PMX 2.0 with UTF-16 texts; indices of vertices take 2 bytes, all others 1.
    /// <param name="model">Its names, bones, group and bone morphs, display frames, bodies and joints count.</param>
    public static byte[] Write(ModelData model)
    {
        var bones = model.Bones;
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("PMX "u8);
        w.Write(2f);
        w.Write([8, 0, 0, 2, 1, 1, 1, 1, 1]);
        foreach (var text in new[] { model.Name, model.NameEnglish, model.Comment, "" })
        {
            Text(text);
        }

        w.Write(bones.Length * 8);
        for (var bone = 0; bone < bones.Length; bone++)
        {
            for (var corner = 0; corner < 8; corner++)
            {
                var side = new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                // Longer along Y, so that a turn shows.
                Vector(bones[bone].Position + (side * new Vector3(0.3f, 0.8f, 0.2f)));
                Vector(Vector3.Normalize(side));
                w.Write(0f);
                w.Write(0f);
                w.Write((byte)WeightType.Bdef1);
                w.Write((byte)bone);
                w.Write(1f);
            }
        }

        // Clockwise seen from outside, which is the front in left-handed coordinates.
        int[] block = [0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5];
        w.Write(bones.Length * block.Length);
        for (var bone = 0; bone < bones.Length; bone++)
        {
            foreach (var corner in block)
            {
                w.Write((ushort)((bone * 8) + corner));
            }
        }

        w.Write(0);    // textures
        w.Write(1);
        Text("材質");
        Text("");
        Color(new Vector4(0.8f, 0.7f, 0.4f, 1));
        Vector(Vector3.Zero);
        w.Write(5f);
        Vector(new Vector3(0.4f, 0.35f, 0.2f));
        w.Write((byte)(MaterialFlags.GroundShadow | MaterialFlags.SelfShadowMap | MaterialFlags.SelfShadow | MaterialFlags.Edge));
        Color(RigModel.EdgeColor);
        w.Write(2f);
        w.Write([255, 255, 0, 1, 0]);    // no texture, no sphere, the first shared toon
        Text("");
        w.Write(bones.Length * block.Length);

        w.Write(bones.Length);
        foreach (var bone in bones)
        {
            WriteBone(bone);
        }

        w.Write(model.Morphs.Length);
        foreach (var morph in model.Morphs)
        {
            Text(morph.Name);
            Text(morph.NameEnglish);
            w.Write([morph.Panel, (byte)morph.Type]);
            w.Write(morph.Bones.Length + morph.Groups.Length);
            foreach (var part in morph.Bones)
            {
                w.Write((byte)part.Bone);
                Vector(part.Translation);
                Turn(part.Rotation);
            }

            foreach (var part in morph.Groups)
            {
                w.Write((byte)part.Morph);
                w.Write(part.Rate);
            }
        }

        w.Write(model.DisplayFrames.Length);
        foreach (var frame in model.DisplayFrames)
        {
            Text(frame.Name);
            Text(frame.NameEnglish);
            w.Write(frame.Special);
            w.Write(frame.Elements.Length);
            foreach (var element in frame.Elements)
            {
                w.Write([(byte)(element.IsMorph ? 1 : 0), (byte)element.Index]);
            }
        }

        w.Write(model.RigidBodies.Length);
        foreach (var body in model.RigidBodies)
        {
            Text(body.Name);
            Text(body.NameEnglish);
            w.Write((sbyte)body.Bone);
            w.Write(body.Group);
            w.Write(body.Mask);
            w.Write(body.Shape);
            Vector(body.Size);
            Vector(body.Position);
            Vector(body.Rotation);
            foreach (var value in new[] { body.Mass, body.LinearDamping, body.AngularDamping, body.Restitution, body.Friction })
            {
                w.Write(value);
            }

            w.Write(body.Mode);
        }

        w.Write(model.Joints.Length);
        foreach (var joint in model.Joints)
        {
            Text(joint.Name);
            Text(joint.NameEnglish);
            w.Write(joint.Type);
            w.Write((byte)joint.RigidBodyA);
            w.Write((byte)joint.RigidBodyB);
            foreach (var value in new[]
                     {
                         joint.Position, joint.Rotation, joint.PositionMin, joint.PositionMax, joint.RotationMin, joint.RotationMax, joint.PositionSpring, joint.RotationSpring,
                     })
            {
                Vector(value);
            }
        }

        w.Flush();
        return stream.ToArray();

        void WriteBone(Bone bone)
        {
            Text(bone.Name);
            Text(bone.NameEnglish);
            Vector(bone.Position);
            w.Write((sbyte)bone.Parent);
            w.Write(bone.Layer);
            w.Write((ushort)bone.Flags);
            Vector(bone.TailOffset);
            if ((bone.Flags & (BoneFlags.AppendRotation | BoneFlags.AppendTranslation)) != 0)
            {
                w.Write((byte)bone.AppendParent);
                w.Write(bone.AppendRate);
            }

            if (bone.Flags.HasFlag(BoneFlags.FixedAxis))
            {
                Vector(bone.FixedAxis);
            }

            if (bone.Ik is not { } ik)
            {
                return;
            }

            w.Write((byte)ik.Target);
            w.Write(ik.LoopCount);
            w.Write(ik.LimitAngle);
            w.Write(ik.Links.Length);
            foreach (var link in ik.Links)
            {
                w.Write((byte)link.Bone);
                w.Write(link.HasLimit);
                if (link.HasLimit)
                {
                    Vector(link.Min);
                    Vector(link.Max);
                }
            }
        }

        void Text(string text)
        {
            var bytes = Encoding.Unicode.GetBytes(text);
            w.Write(bytes.Length);
            w.Write(bytes);
        }

        void Vector(Vector3 v)
        {
            w.Write(v.X);
            w.Write(v.Y);
            w.Write(v.Z);
        }

        void Turn(Quaternion q) => Color(new Vector4(q.X, q.Y, q.Z, q.W));

        void Color(Vector4 c)
        {
            Vector(new Vector3(c.X, c.Y, c.Z));
            w.Write(c.W);
        }
    }
}
