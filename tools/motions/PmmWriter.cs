using System.Numerics;
using System.Text;

namespace FacetStage.Motions;

/// <summary>
/// Writes a project as MMD 9 saves it ("Polygon Movie maker 0002"); PMMの形式.md describes the layout. Not known from a file that
/// MMD saved, and therefore only the most likely: which part is which among the curves of the camera (written as X, Y, Z,
/// rotation, distance, view angle), its flag for perspective, the transparency of accessories, and what the numbers of the
/// physics settings mean.
/// </summary>
public static class PmmWriter
{
    private static readonly Encoding Cp932 = CreateCp932();

    public static byte[] Write(Project project) => Write(project, 0);

    /// <param name="padding">What stands behind the end of a text of fixed size. MMD leaves old memory there.</param>
    internal static byte[] Write(Project project, byte padding)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        var camera = WithFirst(project.Camera, Project.FirstCamera);
        Fixed(w, padding, "Polygon Movie maker 0002", 30);
        Ints(w, project.Width, project.Height, 250);
        w.Write((float)camera[0].ViewAngle);
        w.Write([1, 1, 1, 1, 1, 1, 1]);    // editing the camera, all panels open
        var numbers = project.Models.Select((m, i) => m.Number ?? i).ToArray();
        w.Write((byte)Math.Max(0, project.Models.Count - 1));    // the last one is selected
        w.Write((byte)project.Models.Count);
        for (var i = 0; i < project.Models.Count; i++)
        {
            WriteModel(w, padding, project.Models[i], numbers[i], i + 1);
        }

        WriteCamera(w, camera);
        WriteLight(w, WithFirst(project.Light, Project.FirstLight));
        WriteAccessories(w, padding, project.Accessories);
        WriteSettings(w, padding, project);
        WriteGravity(w, WithFirst(project.Gravity, Project.FirstGravity));
        WriteSelfShadow(w, WithFirst(project.SelfShadow, Project.FirstSelfShadow));
        WriteEnd(w, project, camera[0], numbers);
        w.Flush();
        return stream.ToArray();
    }

    private static void WriteModel(BinaryWriter w, byte padding, ProjectModel model, int number, int order)
    {
        var info = model.Info;
        w.Write((byte)number);
        Text(w, info.Name);
        Text(w, info.NameEnglish);
        Fixed(w, padding, model.Path, 256);
        w.Write((byte)info.FrameRows);
        Texts(w, info.Bones);
        Texts(w, info.Morphs);
        Counted(w, info.IkBones);
        Counted(w, info.ParentableBones);
        w.Write((byte)order);
        var displays = WithFirst(model.Displays, new DisplayKey(
            0, true, [.. info.IkBones.Select(_ => true)], [.. info.ParentableBones.Select(_ => Parent.None)]));
        w.Write(displays[0].Visible);
        w.Write(0);    // selected bone
        Ints(w, info.SelectedMorphs);
        w.Write((byte)info.FrameRows);
        w.Write(new byte[info.FrameRows]);
        Ints(w, 0, model.LastFrame);

        var bones = info.Bones.Select(name => WithFirst(model.Bones.GetValueOrDefault(name), new BoneKey(0, Vector3.Zero, Quaternion.Identity))).ToArray();
        WriteKeys(w, bones, (key, _) =>
        {
            foreach (var curve in new[] { key.X, key.Y, key.Z, key.R })
            {
                Write(w, curve);
            }

            Write(w, key.Move);
            Write(w, key.Turn);
            w.Write(key.Selected);
            w.Write(key.PhysicsOff);
        });

        var morphs = info.Morphs.Select(name => WithFirst(model.Morphs.GetValueOrDefault(name), new MorphKey(0, 0))).ToArray();
        WriteKeys(w, morphs, (key, selected) =>
        {
            w.Write(key.Value);
            w.Write(selected);
        });

        WriteKeys(w, [displays], (key, selected) =>
        {
            w.Write(key.Visible);
            foreach (var works in key.Ik)
            {
                w.Write(works);
            }

            foreach (var parent in key.Parents)
            {
                Write(w, parent);
            }

            w.Write(selected);
        });

        // The pose of frame 0.
        for (var i = 0; i < bones.Length; i++)
        {
            Write(w, bones[i][0].Move);
            Write(w, bones[i][0].Turn);
            w.Write([0, 0, (byte)(i == 0 ? 1 : 0)]);    // physics works, not edited, the first row is selected
        }

        foreach (var keys in morphs)
        {
            w.Write(keys[0].Value);
        }

        foreach (var works in displays[0].Ik)
        {
            w.Write(works);
        }

        foreach (var parent in displays[0].Parents)
        {
            Ints(w, 0, 0);
            Write(w, parent);
        }

        w.Write((byte)(model.IsAdditive ? 1 : 0));
        w.Write(model.EdgeSize);
        w.Write(model.HasSelfShadow);
        w.Write((byte)(model.CalculationOrder ?? order));
    }

    private static void WriteCamera(BinaryWriter w, List<CameraKey> keys)
    {
        WriteKeys(w, [keys], (key, _) =>
        {
            w.Write(key.Distance);
            Write(w, key.Position);
            Write(w, key.Angle);
            Write(w, key.Follow);
            foreach (var curve in new[] { key.X, key.Y, key.Z, key.R, key.L, key.V })
            {
                Write(w, curve);
            }

            w.Write(!key.Perspective);
            w.Write(key.ViewAngle);
            w.Write(key.Selected);
        });
        Write(w, keys[0].Position);
        Write(w, new Vector3(0, 0, keys[0].Distance));
        Write(w, keys[0].Angle);
        w.Write(!keys[0].Perspective);
    }

    private static void WriteLight(BinaryWriter w, List<LightKey> keys)
    {
        WriteKeys(w, [keys], (key, _) =>
        {
            Write(w, key.Color);
            Write(w, key.Direction);
            w.Write(key.Selected);
        });
        Write(w, keys[0].Color);
        Write(w, keys[0].Direction);
    }

    private static void WriteAccessories(BinaryWriter w, byte padding, List<ProjectAccessory> accessories)
    {
        w.Write((byte)0);
        w.Write(0);
        w.Write((byte)accessories.Count);
        foreach (var accessory in accessories)
        {
            Fixed(w, padding, Path.GetFileName(accessory.Path), 100);
        }

        for (var i = 0; i < accessories.Count; i++)
        {
            w.Write((byte)i);
            Fixed(w, padding, Path.GetFileName(accessories[i].Path), 100);
            Fixed(w, padding, accessories[i].Path, 256);
            w.Write((byte)i);
            var keys = WithFirst(accessories[i].Keys, Project.FirstAccessory);
            WriteKeys(w, [keys], (key, selected) =>
            {
                Values(key, now: false);
                w.Write(selected);
            });
            Values(keys[0], now: true);
            w.Write(accessories[i].IsAdditive);
        }

        // Keys: position, turn, size. Values of the current frame: turn, size, position (seen in MMD's frame 0 of effects_misc).
        void Values(AccessoryKey key, bool now)
        {
            w.Write((byte)((key.Transparency << 1) | (key.Visible ? 1 : 0)));
            Write(w, key.Parent);
            Write(w, now ? key.Turn : key.Position);
            if (now)
            {
                w.Write(key.Size);
                Write(w, key.Position);
            }
            else
            {
                Write(w, key.Turn);
                w.Write(key.Size);
            }

            w.Write(key.Shadow);
        }
    }

    private static void WriteSettings(BinaryWriter w, byte padding, Project project)
    {
        Ints(w, 0, 0, 0, 2);
        w.Write([0, 0, 0, 0]);    // looking direction, and three marks of the panel for playing
        Ints(w, 0, 0);
        w.Write(project.Sound is not null);
        Fixed(w, padding, project.Sound ?? "", 256);
        Ints(w, 0, 0, 0);         // background film
        Fixed(w, padding, "", 256);
        w.Write(0);
        Ints(w, 0, 0, 0);         // background picture
        Fixed(w, padding, "", 256);
        w.Write((byte)0);
        w.Write([0, 0]);          // information, axes
        w.Write(project.GroundShadow);
        w.Write(60f);
        Ints(w, 0, 1);            // no screen capture, the first accessory comes before the models
        w.Write(project.GroundShadowStrength);
        w.Write(project.GroundShadowTransparent);
        w.Write((byte)project.Physics);
    }

    private static void WriteGravity(BinaryWriter w, List<GravityKey> keys)
    {
        const int noise = 10;
        w.Write(keys[0].Strength);
        w.Write(noise);
        Write(w, keys[0].Direction);
        w.Write(false);
        WriteKeys(w, [keys], (key, selected) =>
        {
            w.Write(false);
            w.Write(noise);
            w.Write(key.Strength);
            Write(w, key.Direction);
            w.Write(selected);
        });
    }

    private static void WriteSelfShadow(BinaryWriter w, List<SelfShadowKey> keys)
    {
        w.Write(keys[0].Mode != 0);
        w.Write(keys[0].Distance);
        WriteKeys(w, [keys], (key, selected) =>
        {
            w.Write(key.Mode);
            w.Write(key.Distance);
            w.Write(selected);
        });
    }

    private static void WriteEnd(BinaryWriter w, Project project, CameraKey camera, int[] numbers)
    {
        Ints(w, project.EdgeColor.Red, project.EdgeColor.Green, project.EdgeColor.Blue);
        w.Write(false);    // black background
        Write(w, camera.Follow);
        for (var i = 0; i < 16; i++)
        {
            w.Write(i % 5 == 0 ? 1f : 0f);
        }

        w.Write([0, 0]);
        w.Write(project.Floor);
        w.Write(0);
        w.Write(true);
        foreach (var number in numbers)
        {
            w.Write((byte)number);
            w.Write(3);
        }
    }

    /// <summary>
    /// The first key of each track without a number, then all others with one. The numbers go on from the count of tracks, and
    /// each key names the one before and after it in its track.
    /// </summary>
    private static void WriteKeys<T>(BinaryWriter w, IReadOnlyList<List<T>> tracks, Action<T, bool> write) where T : Key
    {
        var firsts = new int[tracks.Count];
        var next = tracks.Count;
        for (var i = 0; i < tracks.Count; i++)
        {
            firsts[i] = next;
            next += tracks[i].Count - 1;
            Ints(w, 0, 0, tracks[i].Count > 1 ? firsts[i] : 0);
            write(tracks[i][0], false);
        }

        w.Write(next - tracks.Count);
        for (var i = 0; i < tracks.Count; i++)
        {
            for (var k = 1; k < tracks[i].Count; k++)
            {
                var number = firsts[i] + k - 1;
                Ints(w, number, tracks[i][k].Frame, k == 1 ? i : number - 1, k == tracks[i].Count - 1 ? 0 : number + 1);
                write(tracks[i][k], false);
            }
        }
    }

    /// <summary>In the order of time, with first in front unless frame 0 has a key.</summary>
    private static List<T> WithFirst<T>(List<T>? keys, T first) where T : Key
    {
        var sorted = (keys ?? []).OrderBy(k => k.Frame).ToList();
        if (sorted.GroupBy(k => k.Frame).FirstOrDefault(g => g.Key < 0 || g.Count() > 1) is { } wrong)
        {
            throw new ArgumentException($"フレーム {wrong.Key} のキーが正しくないか、重なっています。");
        }

        if (sorted.Count == 0 || sorted[0].Frame > 0)
        {
            sorted.Insert(0, first);
        }

        return sorted;
    }

    private static void Write(BinaryWriter w, Curve curve) => w.Write([curve.X1, curve.Y1, curve.X2, curve.Y2]);

    private static void Write(BinaryWriter w, Parent parent) => Ints(w, parent.Model, parent.Bone);

    private static void Write(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }

    private static void Write(BinaryWriter w, Quaternion q)
    {
        Write(w, new Vector3(q.X, q.Y, q.Z));
        w.Write(q.W);
    }

    private static void Ints(BinaryWriter w, params int[] values)
    {
        foreach (var value in values)
        {
            w.Write(value);
        }
    }

    private static void Counted(BinaryWriter w, int[] values)
    {
        w.Write(values.Length);
        Ints(w, values);
    }

    private static void Text(BinaryWriter w, string text)
    {
        var bytes = Bytes(text);
        w.Write(checked((byte)bytes.Length));
        w.Write(bytes);
    }

    private static void Texts(BinaryWriter w, string[] texts)
    {
        w.Write(texts.Length);
        foreach (var text in texts)
        {
            Text(w, text);
        }
    }

    /// <summary>Text in a field of fixed size.</summary>
    private static void Fixed(BinaryWriter w, byte padding, string text, int size)
    {
        var bytes = Bytes(text);
        if (bytes.Length >= size)
        {
            throw new ArgumentException($"「{text}」は長すぎます（{size - 1} バイトまで）。");
        }

        w.Write(bytes);
        w.Write((byte)0);
        for (var i = bytes.Length + 1; i < size; i++)
        {
            w.Write(padding);
        }
    }

    internal static byte[] Bytes(string text) => Cp932.GetBytes(text);

    private static Encoding CreateCp932()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }
}
