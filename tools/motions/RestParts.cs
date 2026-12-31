using System.Numerics;
using System.Text;
using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>What the recordings of the rest of MMD use, all made by us: songs, models, an accessory and pictures.</summary>
internal static class RestParts
{
    public const string Lips = "lips.pmx", LipsTwo = "lips_two.pmx", Bodies = "bodies.pmx", Box = OutputParts.Box, Pendulum = OutputParts.Pendulum, Pointer = OutputParts.Pointer, RedBoard = OutputParts.RedBoard,
        Floor = "floor.pmd", FloorAccessory = "floor.x", Checker = "checker.bmp", Grid = OutputParts.Bmp;

    /// <summary>A text that names each note of each song with its frames.</summary>
    public const string SongList = "歌の中身.txt";

    /// <summary>The same model under other names, so that the recorded motion tells which project it was.</summary>
    public static string Noise(string level) => $"noise_{level}.pmx";

    /// <summary>The noise of each project of the recording "noise"; "off" has the number 10, but does not use it, and "keys" changes it.</summary>
    public static readonly (string Name, int Noise, bool IsUsed)[] NoiseLevels = [("off", 10, false), ("0", 0, true), ("10", 10, true), ("50", 50, true), ("100", 100, true), ("keys", 0, true)];

    /// <summary>What swings in the model of the noise: a weight below a joint, with the part of the speed that it loses in a second, and one on a spring that goes up and down.</summary>
    public static readonly (string Bone, float Damping)[] Swings = [("揺れ少", 0.1f), ("揺れ中", 0.5f), ("揺れ多", 0.9f)];
    public const string Spring = "上下";

    public static readonly string[] LipMorphs = ["あ", "い", "う", "え", "お", "ん"];

    /// <summary>Further morphs of the model for lips and eyes, with their panels: the eye 2, the mouth 3, the brow 1, others 4.</summary>
    public static readonly (string Name, string English, byte Panel)[] OtherMorphs =
        [("▲", "triangle", 3), ("にやり", "grin", 3), ("まばたき", "blink", 2), ("笑い", "smile", 2), ("ウィンク", "wink", 2), ("真面目", "serious", 1), ("頬", "cheek", 4)];

    private static readonly string[] LipEnglish = ["a", "i", "u", "e", "o", "n"];

    /// <summary>In the model of the bodies: where the bone of a body is. A row for each shape (ball, box, capsule), a column for each kind (0 follows the bone, 1 physics, 2 physics at the place of the bone).</summary>
    public static Vector3 BodyPlace(int shape, int mode) => new(-8 + (5 * mode), 17 - (4 * shape), 0);

    /// <summary>Where the ball of each of the 16 groups is, all following the bone.</summary>
    public static Vector3 GroupPlace(int group) => new(-9 + (1.5f * (group % 8)), 4.5f - (2 * (group / 8)), 0);

    /// <summary>How the bodies are turned in each row, in radians.</summary>
    public static readonly Vector3[] BodyTurns = [Vector3.Zero, new(0.3f, 0.4f, 0.5f), new(0, 0, 0.6f)];

    public static readonly Vector3[] BodySizes = [new(1.2f, 0, 0), new(1.4f, 0.8f, 0.4f), new(0.6f, 1.8f, 0)];

    /// <summary>Of a body from its bone, so that one sees which of them the mark follows.</summary>
    public static readonly Vector3 BodyAside = new(0.5f, 0, 0);

    public static void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var (file, song) in LipSongs.All)
        {
            Save(file, song.Write());
        }

        Save(SongList, new UTF8Encoding(false).GetBytes(
            "自作の歌の中身。数はフレーム（毎秒30）で、前の小節が終わった所を0とする。MMDがファイルの始まりから数えるなら、前の小節の分だけ後ろになる。\n"
            + string.Concat(LipSongs.All.Select(s => $"\n■ {s.File}\n{s.Song.Describe()}"))));
        Save(Lips, WriteLips([.. LipMorphs.Zip(LipEnglish, (n, e) => (n, e, (byte)3)), .. OtherMorphs]));
        Save(LipsTwo, WriteLips([("あ", "a", 3), ("い", "i", 3), ("にやり", "grin", 3)]));
        Save(Bodies, WriteBodies());
        foreach (var (name, _, _) in NoiseLevels)
        {
            Save(Noise(name), WriteNoise());
        }

        Save(Box, SmallPmd.WriteMaterials());
        Save(Pendulum, SmallPmd.WritePendulum());
        Save(Pointer, OutputParts.WritePointer());
        Save(RedBoard, OutputParts.Board("0.9;0.1;0.1;1.0"));
        Save(Floor, SmallPmd.WriteFloor(Checker, -10));
        Save(FloorAccessory, WriteFloorAccessory());
        Save(Checker, GridPicture.Bmp(DrawChecker(512)));
        Save(Grid, GridPicture.Bmp(GridPicture.Draw(OutputParts.BmpWidth, OutputParts.BmpHeight, OutputParts.BmpNumber)));
        OutputParts.WriteHashes(folder);

        void Save(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(folder, name), bytes);
    }

    private const BoneFlags Usual = BoneFlags.Rotatable | BoneFlags.Movable | BoneFlags.Visible | BoneFlags.Operable;

    private static Bone BoneAt(string name, string english, int parent, Vector3 position) =>
        new() { Name = name, NameEnglish = english, Parent = parent, Flags = Usual, TailOffset = new Vector3(0, 1, 0), Position = position };

    /// <summary>A row of blocks, one for each morph, that goes up with it: the window shows the weights as well.</summary>
    private static byte[] WriteLips((string Name, string English, byte Panel)[] morphs)
    {
        Bone[] bones = [BoneAt("センター", "center", -1, new(0, 4, 0)), .. morphs.Select((m, i) => BoneAt($"印 {m.Name}", $"mark {m.English}", 0, new(-9 + (1.5f * i), 10, 0)))];
        return SmallPmx.Write(new ModelData
        {
            Name = "口と目", NameEnglish = "Lips and eyes", Comment = "FacetStage tools/motions", Bones = bones,
            Morphs = [.. morphs.Select((m, i) => new Morph { Name = m.Name, NameEnglish = m.English, Panel = m.Panel, Type = MorphType.Bone, Bones = [new BoneOffset(i + 1, new Vector3(0, 4, 0), Quaternion.Identity)] })],
            DisplayFrames =
            [
                new DisplayFrame("Root", "Root", true, [new DisplayElement(false, 0)]),
                new DisplayFrame("表情", "Exp", true, [.. morphs.Select((_, i) => new DisplayElement(true, i))]),
                new DisplayFrame("印", "marks", false, [.. morphs.Select((_, i) => new DisplayElement(false, i + 1))]),
            ],
        });
    }

    private static RigidBody Body(string name, int bone, byte group, byte shape, Vector3 size, Vector3 position, Vector3 turn, byte mode, float damping = 0.5f) =>
        new(name, "", bone, group, 0, shape, size, position, turn, 1, damping, damping, 0, 0.5f, mode);    // the mask 0: it touches nothing

    private static Joint Fixed(string name, int a, int b, Vector3 position) => new(name, "", 0, a, b, position, default, default, default, default, default, default, default);

    private static byte[] WriteBodies()
    {
        var bones = new List<Bone> { BoneAt("センター", "center", -1, new(0, 1, 0)) };
        var bodies = new List<RigidBody> { Body("土台", 0, 0, 0, new(0.3f, 0, 0), new(0, 1, 0), default, 0) };
        var joints = new List<Joint>();
        foreach (var (shape, shapeName) in new[] { "球", "箱", "カプセル" }.Index())
        {
            foreach (var (mode, modeName) in new[] { "追従", "物理", "位置合せ" }.Index())
            {
                bones.Add(BoneAt($"{shapeName}{modeName}", "", 0, BodyPlace(shape, mode)));
                bodies.Add(Body($"{shapeName}{modeName}", bones.Count - 1, 0, (byte)shape, BodySizes[shape], BodyPlace(shape, mode) + BodyAside, BodyTurns[shape], (byte)mode));
                if (mode > 0)
                {
                    joints.Add(Fixed($"{shapeName}{modeName}", 0, bodies.Count - 1, bodies[^1].Position));
                }
            }
        }

        for (var group = 0; group < 16; group++)
        {
            bones.Add(BoneAt($"グループ{group + 1}", "", 0, GroupPlace(group)));
            bodies.Add(Body($"グループ{group + 1}", bones.Count - 1, (byte)group, 0, new(0.55f, 0, 0), GroupPlace(group), default, 0));
        }

        return SmallPmx.Write(Model("剛体の見本", "Bodies", bones, bodies, joints));
    }

    private static ModelData Model(string name, string english, List<Bone> bones, List<RigidBody> bodies, List<Joint> joints) => new()
    {
        Name = name, NameEnglish = english, Comment = "FacetStage tools/motions", Bones = [.. bones], RigidBodies = [.. bodies], Joints = [.. joints],
        DisplayFrames =
        [
            new DisplayFrame("Root", "Root", true, [new DisplayElement(false, 0)]),
            new DisplayFrame("表情", "Exp", true, []),
            new DisplayFrame("ボーン", "bones", false, [.. Enumerable.Range(1, bones.Count - 1).Select(i => new DisplayElement(false, i))]),
        ],
    };

    /// <summary>Nothing in it is moved by keys: whatever swings, swings by gravity. Each weight hangs straight below its joint, so that it stays there without noise.</summary>
    public static byte[] WriteNoise()
    {
        var bones = new List<Bone> { BoneAt("センター", "center", -1, new(0, 16, 0)) };
        var bodies = new List<RigidBody> { Body("支え", 0, 0, 0, new(0.3f, 0, 0), new(0, 16, 0), default, 0) };
        var joints = new List<Joint>();
        foreach (var (i, (bone, damping)) in Swings.Index())
        {
            var top = new Vector3(-6 + (4 * i), 16, 0);
            bones.Add(BoneAt(bone, "", 0, top));
            bodies.Add(Body(bone, bones.Count - 1, 0, 0, new(0.5f, 0, 0), top - new Vector3(0, 6, 0), default, 1, damping));
            joints.Add(Fixed(bone, 0, bodies.Count - 1, top) with { RotationMin = new(-1.5f), RotationMax = new(1.5f) });
        }

        // The spring carries the weight (98 for a mass of 1) about 3 below its place.
        var place = new Vector3(6, 14, 0);
        bones.Add(BoneAt(Spring, "", 0, place));
        bodies.Add(Body(Spring, bones.Count - 1, 0, 0, new(0.5f, 0, 0), place, default, 1, 0.9f));
        joints.Add(Fixed(Spring, 0, bodies.Count - 1, place) with { PositionMin = new(0, -12, 0), PositionMax = new(0, 12, 0), PositionSpring = new(0, 30, 0) });
        return SmallPmx.Write(Model("重力の揺れ", "Noise", bones, bodies, joints));
    }

    /// <summary>Squares of 1, 2, 4 ... pixels in four bands: which of them turn grey tells how the picture is made smaller. Red and blue lines tell the directions apart.</summary>
    private static Image DrawChecker(int size)
    {
        var rgba = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var square = 1 << (x * 4 / size * 2);
                var value = (byte)(((x / square) + (y / square)) % 2 == 0 ? 255 : 0);
                var (red, green, blue) = x < 4 ? ((byte)255, (byte)0, (byte)0) : y < 4 ? ((byte)0, (byte)0, (byte)255) : (value, value, value);
                (rgba[((y * size) + x) * 4], rgba[(((y * size) + x) * 4) + 1], rgba[(((y * size) + x) * 4) + 2], rgba[(((y * size) + x) * 4) + 3]) = (red, green, blue, 255);
            }
        }

        return new Image(size, size, rgba);
    }

    /// <summary>The floor of <see cref="SmallPmd.WriteFloor"/> as an accessory, beside it. MMD takes ten units for each of it.</summary>
    private static byte[] WriteFloorAccessory() => Encoding.ASCII.GetBytes($$"""
        xof 0303txt 0032
        Mesh {
          4;
          0.1;0.02;-2.0;, 0.1;0.02;18.0;, 1.9;0.02;18.0;, 1.9;0.02;-2.0;;
          2;
          3;0,1,2;, 3;0,2,3;;
          MeshNormals {
            1; 0.0;1.0;0.0;;
            2; 3;0,0,0;, 3;0,0,0;;
          }
          MeshTextureCoords {
            4; 0.0;44.0;, 0.0;0.0;, 4.0;0.0;, 4.0;44.0;;
          }
          MeshMaterialList {
            1; 2; 0, 0;;
            Material { 1.0;1.0;1.0;1.0;; 5.0; 0.0;0.0;0.0;; 0.5;0.5;0.5;; TextureFilename { "{{Checker}}"; } }
          }
        }
        """.ReplaceLineEndings("\r\n"));
}
