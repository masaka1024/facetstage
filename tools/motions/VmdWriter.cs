using System.Numerics;

namespace FacetStage.Motions;

/// <summary>Writes one model's motion, or camera and light, as a VMD, for the reader of VMD files and to be loaded in MMD.</summary>
public static class VmdWriter
{
    private const string CameraName = "カメラ・照明";

    public static byte[] Write(ProjectModel model) => Write(model.Info.Name, w =>
    {
        var bones = model.Bones.SelectMany(b => b.Value.Select(k => (Name: b.Key, Key: k))).OrderBy(b => b.Key.Frame).ToList();
        w.Write(bones.Count);
        foreach (var (name, key) in bones)
        {
            Text(w, name, 15);
            w.Write(key.Frame);
            Vector(w, key.Move);
            Vector(w, new Vector3(key.Turn.X, key.Turn.Y, key.Turn.Z));
            w.Write(key.Turn.W);
            Curves(w, key);
        }

        var morphs = model.Morphs.SelectMany(m => m.Value.Select(k => (Name: m.Key, Key: k))).OrderBy(m => m.Key.Frame).ToList();
        w.Write(morphs.Count);
        foreach (var (name, key) in morphs)
        {
            Text(w, name, 15);
            w.Write(key.Frame);
            w.Write(key.Value);
        }

        w.Write(0);    // camera
        w.Write(0);    // light
        w.Write(0);    // self shadow
        w.Write(model.Displays.Count);
        foreach (var key in model.Displays.OrderBy(k => k.Frame))
        {
            w.Write(key.Frame);
            w.Write(key.Visible);
            w.Write(key.Ik.Length);
            for (var i = 0; i < key.Ik.Length; i++)
            {
                Text(w, model.Info.Bones[model.Info.IkBones[i]], 20);
                w.Write(key.Ik[i]);
            }
        }
    });

    public static byte[] WriteCamera(Project project) => Write(CameraName, w =>
    {
        w.Write(0);    // bones
        w.Write(0);    // morphs
        w.Write(project.Camera.Count);
        foreach (var key in project.Camera.OrderBy(k => k.Frame))
        {
            w.Write(key.Frame);
            w.Write(key.Distance);
            Vector(w, key.Position);
            Vector(w, key.Angle);
            foreach (var curve in new[] { key.X, key.Y, key.Z, key.R, key.L, key.V })
            {
                w.Write([curve.X1, curve.X2, curve.Y1, curve.Y2]);
            }

            w.Write(key.ViewAngle);
            w.Write(!key.Perspective);
        }

        w.Write(project.Light.Count);
        foreach (var key in project.Light.OrderBy(k => k.Frame))
        {
            w.Write(key.Frame);
            Vector(w, key.Color);
            Vector(w, key.Direction);
        }

        w.Write(0);    // self shadow
        w.Write(0);    // display
    });

    /// <summary>
    /// 16 bytes, all four x1, then y1, x2, y2, followed by the same three times more, each a byte shorter at the front. MMD reads
    /// every fourth byte of a row, one row for each axis; it stores "physics off" in the third and fourth byte of the first row.
    /// </summary>
    private static void Curves(BinaryWriter w, BoneKey key)
    {
        Curve[] c = [key.X, key.Y, key.Z, key.R];
        byte[] row = [.. c.Select(k => k.X1), .. c.Select(k => k.Y1), .. c.Select(k => k.X2), .. c.Select(k => k.Y2)];
        for (var i = 0; i < 4; i++)
        {
            byte[] shifted = [.. row[i..], .. new byte[i]];
            if (i == 0)
            {
                (shifted[2], shifted[3]) = key.PhysicsOff ? ((byte)0x63, (byte)0x0F) : ((byte)0, (byte)0);
            }

            w.Write(shifted);
        }
    }

    private static byte[] Write(string name, Action<BinaryWriter> body)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        Text(w, "Vocaloid Motion Data 0002", 30);
        Text(w, name, 20);
        body(w);
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>Longer texts are cut, as MMD does.</summary>
    private static void Text(BinaryWriter w, string text, int size)
    {
        var bytes = PmmWriter.Bytes(text);
        w.Write(bytes.AsSpan(0, Math.Min(bytes.Length, size)));
        w.Write(new byte[Math.Max(0, size - bytes.Length)]);
    }

    private static void Vector(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }
}
