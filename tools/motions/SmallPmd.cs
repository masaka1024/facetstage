using System.Numerics;

namespace FacetStage.Motions;

/// <summary>Small PMD models with what no model at hand has.</summary>
internal static class SmallPmd
{
    /// <summary>Kinds of bones in a PMD.</summary>
    private const byte Rotates = 0, Moves = 1, Ik = 2, UnderIk = 4, Target = 6, Hidden = 7;

    private const ushort None = 0xFFFF;

    public const string Shin = "すね", SwingingShin = "揺れすね", Swinging = "揺れ", FootIk = "足IK", SwingingIk = "揺れ足IK";

    /// <summary>These hang on <see cref="Shin"/>, a link of an IK, and are neither link nor target. Number, kind and depth differ.</summary>
    public static readonly string[] OnTheLink = ["見える前", "隠れ前", "見える後", "隠れ後", "型四後", "見える前の子"];

    /// <summary>The same on <see cref="SwingingShin"/>, whose whole leg hangs on a bone that physics moves.</summary>
    public static readonly string[] OnTheSwingingLink = ["揺れ見える", "揺れ隠れ"];

    internal readonly record struct SmallBone(string Name, int Parent, byte Kind, Vector3 Position);

    internal static readonly SmallBone[] Bones =
    [
        new("センター", -1, Moves, new(0, 0, 0)),
        new("もも", 0, UnderIk, new(0, 10, 0)),
        new(Shin, 1, UnderIk, new(0, 5, -0.3f)),
        new("足先", 2, Target, new(0, 1, 0)),
        new("見える前", 2, Rotates, new(-2, 4, 0)),
        new("隠れ前", 2, Hidden, new(2, 4, 0)),
        new(FootIk, 0, Ik, new(0, 1, 0)),
        new("見える後", 2, Rotates, new(-2, 2, 0)),
        new("隠れ後", 2, Hidden, new(2, 2, 0)),
        new("型四後", 2, UnderIk, new(0, 3, 2)),
        new("見える前の子", 4, Rotates, new(-4, 4, 0)),
        new("支え", 0, Moves, new(8, 13, 0)),
        new(Swinging, 11, Rotates, new(8, 12, 0)),
        new("揺れもも", 12, UnderIk, new(8, 10, 0)),
        new(SwingingShin, 13, UnderIk, new(8, 5, -0.3f)),
        new("揺れ足先", 14, Target, new(8, 1, 0)),
        new("揺れ見える", 14, Rotates, new(6, 4, 0)),
        new(SwingingIk, 0, Ik, new(8, 1, 0)),
        new("揺れ隠れ", 14, Hidden, new(10, 4, 0)),
    ];

    /// <summary>Two legs with IK and what hangs on them. The second one hangs on a weight that swings from a joint.</summary>
    public static byte[] WriteBones()
    {
        var parts = Bones.Select((b, i) => new Part(b.Position, new Vector3(0.3f, 0.5f, 0.2f), i)).ToArray();
        return Write("IKの下のボーン", parts, [new PartMaterial(new Vector4(0.8f, 0.7f, 0.4f, 1), true, parts.Length)], Bones,
            [(6, 3, [2, 1]), (17, 15, [14, 13])],
            // A fixed ball, and a weight held by it 3 units beside its bone, so that it falls and swings at once.
            [new Ball("支え", 11, default, 0.3f, false), new Ball("重り", 12, new Vector3(3, 0, 0), 0.5f, true)], new Vector3(8, 13, 0));
    }

    public const string Support = "支え", Pendulum = "振り子";

    /// <summary>How much of its speed the pendulum loses in a second: a second after the last push hardly a third of the swing is left, after ten nothing to be seen.</summary>
    private const float PendulumDamping = 0.9f;

    /// <summary>
    /// A weight that hangs straight below its support, so that it is at rest from the first moment on and however long MMD waits, and swings only by the keys of the support.
    /// </summary>
    public static byte[] WritePendulum()
    {
        SmallBone[] bones = [new("センター", -1, Moves, default), new(Support, 0, Moves, new(8, 13, 0)), new(Pendulum, 1, Rotates, new(8, 13, 0)), new("振り子先", 2, Rotates, new(8, 8, 0))];
        Part[] parts = [new(new(8, 13, 0), new(0.8f, 0.3f, 0.3f), 1), new(new(8, 10.5f, 0), new(0.1f, 2.2f, 0.1f), 2), new(new(8, 8, 0), new(0.6f, 0.6f, 0.6f), 2)];
        return Write("振り子", parts, [new PartMaterial(new Vector4(0.8f, 0.7f, 0.4f, 1), true, parts.Length)], bones, [],
            [new Ball("支え", 1, default, 0.3f, false), new Ball("重り", 2, new Vector3(0, -5, 0), 0.5f, true, PendulumDamping)], new Vector3(8, 13, 0));
    }

    /// <summary>The blocks of <see cref="WriteMaterials"/> from left to right: opacity, and the byte for the outline.</summary>
    public static readonly (float Opacity, bool Edge)[] Blocks = [(1, true), (1, false), (0.98f, true), (0.98f, false), (0.97f, true), (0.99f, false)];

    /// <summary>
    /// Six blocks in a row whose materials differ in opacity and outline. A beam above them throws its shadow on the upper half of each, a wall behind them receives theirs, and they
    /// stand in the air so that the shadow on the ground lies free.
    /// </summary>
    public static byte[] WriteMaterials()
    {
        Part[] parts =
        [
            .. Blocks.Select((_, i) => new Part(new Vector3(-10 + (4 * i), 4, 0), new Vector3(1.2f, 2, 1), 0)),
            new Part(new Vector3(1, 9.2f, -3), new Vector3(14, 0.2f, 0.5f), 0),
            new Part(new Vector3(0, 5, 2.2f), new Vector3(14, 5, 0.2f), 0),
        ];
        return Write("不透明度と輪郭線", parts,
            [.. Blocks.Select(b => new PartMaterial(new Vector4(0.8f, 0.5f, 0.3f, b.Opacity), b.Edge, 1)), new PartMaterial(new Vector4(0.5f, 0.5f, 0.8f, 1), false, 1), new PartMaterial(new Vector4(0.5f, 0.8f, 0.5f, 1), false, 1)],
            [new SmallBone("センター", -1, Moves, default)], [], [], default);
    }

    /// <summary>One small block for each material.</summary>
    public static byte[] WriteMany(int materials) => Write("材質がたくさん", [.. Enumerable.Range(0, materials).Select(i => new Part(new Vector3(i * 0.2f, 4, 0), new Vector3(0.05f), 0))],
        [.. Enumerable.Repeat(new PartMaterial(new Vector4(0.8f, 0.5f, 0.3f, 1), false, 1), materials)], [new SmallBone("センター", -1, Moves, default)], [], [], default);

    public const string Edited = "編集の試験", EditedBone = "頭", EditedBody = "重り", EditedMorph = "まばたき";

    /// <summary>With one of everything that the menu モデル拡張 changes, and no English: bones, morphs of three panels, two materials with toons of their own number, bodies and a joint.</summary>
    public static byte[] WriteEdited()
    {
        SmallBone[] bones = [new("センター", -1, Moves, default), new(EditedBone, 0, Moves, new(0, 13, 0)), new("髪", 1, Rotates, new(4, 13, 0)), new("髪先", 2, Rotates, new(4, 9, 0))];
        Part[] parts = [new(new(0, 10, 0), new(2, 3, 1), 1), new(new(4, 10.5f, 0), new(0.4f, 2.5f, 0.4f), 2)];
        return Write(Edited, parts, [new PartMaterial(new Vector4(0.8f, 0.7f, 0.4f, 1), true, 1) { Toon = 0 }, new PartMaterial(new Vector4(0.4f, 0.6f, 0.9f, 1), true, 1) { Toon = 2 }], bones, [],
            [new Ball("支え", 1, default, 0.8f, false), new Ball(EditedBody, 2, new Vector3(0, -3, 0), 0.5f, true, 0.5f)], new Vector3(4, 13, 0),
            // The upper corners of the body go down, or its lower ones aside.
            [new PartMorph(EditedMorph, 2, 0, v => v.Y > 10, new Vector3(0, -1, 0)), new PartMorph("あ", 3, 0, v => v.Y < 10, new Vector3(1, 0, 0)), new PartMorph("困る", 1, 0, v => v.Y > 10, new Vector3(0, 1, 0))]);
    }

    /// <summary>A floor from the camera far away, with a picture that lies on it many times.</summary>
    /// <param name="aside">Of its middle, along X.</param>
    public static byte[] WriteFloor(string picture, float aside) => Write("床", [new Part(new Vector3(aside, 0.1f, 80), new Vector3(9, 0.1f, 100), 0)],
        [new PartMaterial(new Vector4(1, 1, 1, 1), false, 1) { Picture = picture, Times = new Vector2(4, 44) }], [new SmallBone("センター", -1, Moves, default)], [], [], default);

    private readonly record struct Part(Vector3 Middle, Vector3 Half, int Bone);

    /// <param name="Moved">Which corners of the part it moves, and by how much.</param>
    private sealed record PartMorph(string Name, byte Panel, int Part, Func<Vector3, bool> Moved, Vector3 By);

    private readonly record struct PartMaterial(Vector4 Color, bool Edge, int Parts)
    {
        public byte Toon { get; init; }

        public string? Picture { get; init; }

        /// <summary>How often the picture lies on each side.</summary>
        public Vector2 Times { get; init; }
    }

    /// <param name="Aside">From its bone.</param>
    private readonly record struct Ball(string Name, int Bone, Vector3 Aside, float Radius, bool Swings, float Damping = 0.1f);

    private static byte[] Write(
        string name, Part[] parts, PartMaterial[] materials, SmallBone[] bones, (int Bone, int Target, int[] Links)[] iks, Ball[] balls, Vector3 joint, params PartMorph[] morphs)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("Pmd"u8);
        w.Write(1f);
        Text(name, 20);
        Text("FacetStage tools/motions", 256);

        // Each side has corners of its own, with the normal of the side.
        Vector3[] sides = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
        var corners = new List<Vector3>();
        var materialOf = materials.SelectMany(m => Enumerable.Repeat(m, m.Parts)).ToArray();
        w.Write(parts.Length * 24);
        foreach (var (number, part) in parts.Index())
        {
            foreach (var side in sides)
            {
                var (right, up) = Across(side);
                foreach (var (x, y) in new[] { (-1, -1), (-1, 1), (1, 1), (1, -1) })
                {
                    corners.Add(part.Middle + (part.Half * (side + (right * x) + (up * y))));
                    Vector(corners[^1]);
                    Vector(side);
                    w.Write((x + 1) / 2 * materialOf[number].Times.X);
                    w.Write((y + 1) / 2 * materialOf[number].Times.Y);
                    w.Write((ushort)part.Bone);
                    w.Write((ushort)part.Bone);
                    w.Write((byte)100);
                    w.Write((byte)0);
                }
            }
        }

        w.Write(parts.Length * 36);
        for (var side = 0; side < parts.Length * 6; side++)
        {
            foreach (var corner in new[] { 0, 1, 2, 0, 2, 3 })
            {
                w.Write((ushort)((side * 4) + corner));
            }
        }

        w.Write(materials.Length);
        foreach (var material in materials)
        {
            Vector(new Vector3(material.Color.X, material.Color.Y, material.Color.Z));
            w.Write(material.Color.W);
            w.Write(5f);
            Vector(Vector3.Zero);
            Vector(new Vector3(material.Color.X, material.Color.Y, material.Color.Z) / 2);
            w.Write(material.Toon);
            w.Write(material.Edge);
            w.Write(material.Parts * 36);
            Text(material.Picture ?? "", 20);
        }

        w.Write((ushort)bones.Length);
        foreach (var bone in bones)
        {
            Text(bone.Name, 20);
            w.Write(Number(bone.Parent));
            w.Write((ushort)0);
            w.Write(bone.Kind);
            // Of a link or target the IK it belongs to.
            var ik = Array.FindIndex(iks, k => k.Target == Array.IndexOf(bones, bone) || k.Links.Contains(Array.IndexOf(bones, bone)));
            w.Write((ushort)(ik < 0 ? 0 : iks[ik].Bone));
            Vector(bone.Position);
        }

        w.Write((ushort)iks.Length);
        foreach (var (bone, target, links) in iks)
        {
            w.Write((ushort)bone);
            w.Write((ushort)target);
            w.Write((byte)links.Length);
            w.Write((ushort)40);
            w.Write(0.5f);
            foreach (var link in links)
            {
                w.Write((ushort)link);
            }
        }

        WriteMorphs();
        w.Write((byte)1);      // frames of the panel, besides the one of the first bone
        Text("ボーン\n", 50);
        w.Write(bones.Length - 1);
        for (var i = 1; i < bones.Length; i++)
        {
            w.Write((ushort)i);
            w.Write((byte)1);
        }

        w.Write((byte)0);      // no English
        for (var i = 1; i <= 10; i++)
        {
            Text($"toon{i:D2}.bmp", 100);
        }

        w.Write(balls.Length);
        foreach (var ball in balls)
        {
            Text(ball.Name, 20);
            w.Write(Number(ball.Bone));
            w.Write((byte)0);
            w.Write((ushort)0);    // touches nothing
            w.Write((byte)0);      // a ball
            Vector(new Vector3(ball.Radius, 0, 0));
            Vector(ball.Aside);
            Vector(Vector3.Zero);
            foreach (var value in new[] { 1, ball.Damping, ball.Damping, 0, 0.5f })
            {
                w.Write(value);
            }

            w.Write((byte)(ball.Swings ? 1 : 0));
        }

        w.Write(balls.Length == 0 ? 0 : 1);
        if (balls.Length > 0)
        {
            Text("つなぎ", 20);
            w.Write(0);
            w.Write(1);
            Vector(joint);
            Vector(Vector3.Zero);
            Vector(Vector3.Zero);
            Vector(Vector3.Zero);
            Vector(new Vector3(-1.5f));
            Vector(new Vector3(1.5f));
            Vector(Vector3.Zero);
            Vector(Vector3.Zero);
        }

        w.Flush();
        return stream.ToArray();

        void WriteMorphs()
        {
            if (morphs.Length == 0)
            {
                w.Write((ushort)0);
                w.Write((byte)0);    // those of the panel
                return;
            }

            // The first one has all corners that any other moves; the others count within it.
            var moved = morphs.Select(m => Enumerable.Range(m.Part * 24, 24).Where(c => m.Moved(corners[c])).ToArray()).ToArray();
            var all = moved.SelectMany(m => m).Distinct().Order().ToList();
            w.Write((ushort)(morphs.Length + 1));
            Text("base", 20);
            w.Write(all.Count);
            w.Write((byte)0);
            foreach (var corner in all)
            {
                w.Write(corner);
                Vector(corners[corner]);
            }

            foreach (var (morph, own) in morphs.Zip(moved))
            {
                Text(morph.Name, 20);
                w.Write(own.Length);
                w.Write(morph.Panel);
                foreach (var corner in own)
                {
                    w.Write(all.IndexOf(corner));
                    Vector(morph.By);
                }
            }

            w.Write((byte)morphs.Length);
            for (var i = 1; i <= morphs.Length; i++)
            {
                w.Write((ushort)i);
            }
        }

        static ushort Number(int index) => index < 0 ? None : (ushort)index;

        // So that the corners go clockwise seen from outside, which is the front in left-handed coordinates.
        static (Vector3 Right, Vector3 Up) Across(Vector3 side)
        {
            var up = Math.Abs(side.Y) > 0.5f ? Vector3.UnitZ : Vector3.UnitY;
            return (Vector3.Cross(side, up), up);
        }

        void Text(string text, int size)
        {
            var bytes = PmmWriter.Bytes(text);
            if (bytes.Length > size)
            {
                throw new ArgumentException($"「{text}」は長すぎます（{size} バイトまで）。");
            }

            w.Write(bytes);
            w.Write(new byte[size - bytes.Length]);
        }

        void Vector(Vector3 v)
        {
            w.Write(v.X);
            w.Write(v.Y);
            w.Write(v.Z);
        }
    }
}
