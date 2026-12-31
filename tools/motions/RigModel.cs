using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>A small PMX with the bones that the models at hand do not have. Each bone carries a little block to be seen.</summary>
internal static class RigModel
{
    public const string Fixed = "軸固定", Source = "付与元", SourceParent = "付与元の親", Late = "後の階層", EarlyFollower = "先の階層", ParentLater = "後の親";
    public const string BoneMorph = "ボーンモーフ", GroupMorph = "グループ";

    // Moved from frame 300 on only.
    public const string ChainSource = "多重元", ChainMiddle = "多重中", ChainEnd = "多重先", MorphAndKey = "モーフとキー";
    public const string AfterParent = "物理後の親", AfterSource = "物理後の元", AfterMiddle = "物理後の途中", After = "物理後付与", AfterLocal = "物理後ローカル",
        AfterChild = "物理後の子", OfAfter = "物理後への付与";
    public const string TwistIk = "捩IK", WideIk = "広いIK", AppendIk = "付与IK", AppendIkSource = "付与IKの元", AfterIk = "物理後IK";
    public const string BeforeIk = "IK前の付与", BesideAfterIk = "物理後IKの付与";
    public static readonly Vector3 Axis = Vector3.Normalize(new Vector3(1, 1, 0));
    public static readonly Vector4 EdgeColor = new(0.1f, 0.6f, 0.9f, 1);

    public sealed record Leg(string Ik, int Loops, float Step, Vector3? Min, Vector3? Max);

    public static readonly Leg[] Legs =
    [
        new("IK制限なし", 3, 0.5f, null, null),
        new("IK三軸", 40, 2, new Vector3(-90, -45, -30), new Vector3(30, 45, 30)),
        new("IKのY", 20, 1, new Vector3(0, -120, 0), new Vector3(0, 120, 0)),
        new("IKのZ", 20, 1, new Vector3(0, 0, -150), new Vector3(0, 0, 0)),
    ];

    /// <summary>The IKs that move from frame 300 on.</summary>
    public static readonly string[] LaterIks = [TwistIk, WideIk, AppendIk, AfterIk];

    public static readonly Vector3 TwistAxis = Vector3.Normalize(new Vector3(1, 0, 1));

    private const BoneFlags Usual = BoneFlags.Rotatable | BoneFlags.Movable | BoneFlags.Visible | BoneFlags.Operable;

    public static List<Bone> Bones()
    {
        var bones = new List<Bone>();
        Add("全ての親", new Vector3(0, 0, 0), -1);
        Add(Fixed, new Vector3(-6, 12, 0), 0).FixedAxis = Axis;
        bones[^1].Flags |= BoneFlags.FixedAxis;
        Add("軸固定の先", new Vector3(-6, 9, 0), bones.Count - 1);
        Add(SourceParent, new Vector3(0, 17, 0), 0);
        var source = bones.Count;
        Add(Source, new Vector3(0, 14, 0), source - 1);
        Follow("回転半分", new Vector3(-4, 14, 0), source, 0.5f, BoneFlags.AppendRotation);
        var half = bones.Count - 1;
        Follow("回転逆", new Vector3(-2, 14, 0), source, -1, BoneFlags.AppendRotation);
        Follow("回転二倍", new Vector3(2, 14, 0), source, 2, BoneFlags.AppendRotation);
        Follow("移動半分", new Vector3(4, 14, 0), source, 0.5f, BoneFlags.AppendTranslation);
        Follow("回転移動", new Vector3(6, 14, 0), source, 1, BoneFlags.AppendRotation | BoneFlags.AppendTranslation);
        Follow("ローカル", new Vector3(8, 14, 0), source, 1, BoneFlags.AppendRotation | BoneFlags.AppendTranslation | BoneFlags.AppendLocal);
        Follow("付与の付与", new Vector3(-6, 16, 0), half, 1, BoneFlags.AppendRotation);
        Follow(EarlyFollower, new Vector3(-8, 14, 0), bones.Count + 1, 1, BoneFlags.AppendRotation | BoneFlags.AppendTranslation);
        Add(Late, new Vector3(-8, 11, 0), 0).Layer = 1;
        Add("先の子", new Vector3(8, 11, 0), bones.Count + 1);
        Add(ParentLater, new Vector3(8, 9, 0), 0);
        for (var i = 0; i < Legs.Length; i++)
        {
            var leg = Legs[i];
            var (x, first) = ((i * 3) - 4.5f, bones.Count);
            Add(leg.Ik + "根", new Vector3(x, 8, 0), 0);
            Add(leg.Ik + "中", new Vector3(x, 4.5f, -0.3f), first);
            Add(leg.Ik + "先", new Vector3(x, 1, 0), first + 1);
            Add(leg.Ik, new Vector3(x, 1, 0), 0).Flags |= BoneFlags.Ik;
            var limited = leg.Min is not null;
            bones[^1].Ik = new IkData
            {
                Target = first + 2, LoopCount = leg.Loops, LimitAngle = leg.Step,
                Links = [new IkLink(first + 1, limited, Radians(leg.Min), Radians(leg.Max)), new IkLink(first, false, default, default)],
            };
        }

        Follow("IKの付与", new Vector3(8, 6, 0), bones.FindIndex(b => b.Name == Legs[1].Ik + "中"), 1, BoneFlags.AppendRotation);
        bones[^1].Layer = 1;
        AddLater();
        return bones;

        // At the end, so that the numbers of the others stay. To the left, where nothing stands in effects_misc.
        void AddLater()
        {
            const BoneFlags both = BoneFlags.AppendRotation | BoneFlags.AppendTranslation;
            Add(ChainSource, new Vector3(-10, 14, 0), 0);
            Follow(ChainMiddle, new Vector3(-10, 11, 0), bones.Count - 1, 0.5f, both);
            Follow(ChainEnd, new Vector3(-10, 8, 0), bones.Count - 1, 1, both);
            Add(MorphAndKey, new Vector3(-10, 5, 0), 0);

            Add(AfterParent, new Vector3(-11.5f, 17, 0), 0);
            Add(AfterSource, new Vector3(-11.5f, 14, 0), 0);
            Follow(AfterMiddle, new Vector3(-11.5f, 11, 0), bones.Count - 1, 1, both);
            (bones[^1].Layer, bones[^1].Parent) = (1, bones.Count - 3);
            var middle = bones.Count - 1;
            Follow(After, new Vector3(-11.5f, 8, 0), middle, 1, both | BoneFlags.AfterPhysics);
            var after = bones.Count - 1;
            Follow(AfterLocal, new Vector3(-11.5f, 5, 0), middle, 1, both | BoneFlags.AppendLocal | BoneFlags.AfterPhysics);
            Add(AfterChild, new Vector3(-11.5f, 2, 0), after);
            Follow(OfAfter, new Vector3(-10, 2, 0), after, 1, both);
            bones[^1].Layer = 2;

            var twist = bones.Count;
            Add(TwistIk + "根", new Vector3(-13, 8, 0), 0);
            Add(TwistIk + "軸", new Vector3(-13, 6, 0.4f), twist).FixedAxis = TwistAxis;
            bones[^1].Flags |= BoneFlags.FixedAxis;
            Add(TwistIk + "中", new Vector3(-13, 4, -0.3f), twist + 1);
            Add(TwistIk + "先", new Vector3(-13, 1, 0), twist + 2);
            Reach(TwistIk, -13, 12, 1, new IkLink(twist + 2, false, default, default), new IkLink(twist + 1, false, default, default), new IkLink(twist, false, default, default));

            var wide = Limb(WideIk, -14.5f);
            Reach(WideIk, -14.5f, 40, 2, Limited(wide + 1, new Vector3(-80, -120, -110), new Vector3(80, 120, 100)), new IkLink(wide, false, default, default));

            Add(AppendIkSource, new Vector3(-16, 12, 0), 0);
            var limb = Limb(AppendIk, -16);
            (bones[limb + 1].AppendParent, bones[limb + 1].AppendRate) = (limb - 1, 1);
            bones[limb + 1].Flags |= BoneFlags.AppendRotation;
            Follow(BeforeIk, new Vector3(-16, 14, 0), limb + 1, 1, BoneFlags.AppendRotation);
            Reach(AppendIk, -16, 20, 1, Limited(limb + 1, new Vector3(-120, 0, 0), new Vector3(-0.5f, 0, 0)), new IkLink(limb, false, default, default));

            limb = Limb(AfterIk, -17.5f);
            Follow(BesideAfterIk, new Vector3(-17.5f, 12, 0), limb + 1, 1, BoneFlags.AppendRotation);
            bones[^1].Layer = 1;
            Reach(AfterIk, -17.5f, 40, 2, new IkLink(limb + 1, false, default, default), new IkLink(limb, false, default, default));
            bones[^1].Flags |= BoneFlags.AfterPhysics;
        }

        int Limb(string name, float x)
        {
            var first = bones.Count;
            Add(name + "根", new Vector3(x, 8, 0), 0);
            Add(name + "中", new Vector3(x, 4.5f, -0.3f), first);
            Add(name + "先", new Vector3(x, 1, 0), first + 1);
            return first;
        }

        // Its target is the last bone with the name of the IK and 先.
        void Reach(string name, float x, int loops, float step, params IkLink[] links)
        {
            Add(name, new Vector3(x, 1, 0), 0).Flags |= BoneFlags.Ik;
            bones[^1].Ik = new IkData { Target = bones.FindIndex(b => b.Name == name + "先"), LoopCount = loops, LimitAngle = step, Links = links };
        }

        static IkLink Limited(int bone, Vector3 min, Vector3 max) => new(bone, true, Radians(min), Radians(max));

        Bone Add(string name, Vector3 position, int parent)
        {
            bones.Add(new Bone { Name = name, Position = position, Parent = parent, Flags = Usual, TailOffset = new Vector3(0, -1, 0) });
            return bones[^1];
        }

        void Follow(string name, Vector3 position, int of, float rate, BoneFlags what)
        {
            var bone = Add(name, position, 0);
            (bone.AppendParent, bone.AppendRate) = (of, rate);
            bone.Flags |= what;
        }

        static Vector3 Radians(Vector3? degrees) => (degrees ?? default) * (MathF.PI / 180);
    }

    /// <summary>The model as a file.</summary>
    public static byte[] Write()
    {
        var bones = Bones();
        return SmallPmx.Write(new ModelData
        {
            Name = "確認用の骨組み", NameEnglish = "rig", Comment = "FacetStage tools/motions",
            Bones = [.. bones],
            Morphs =
            [
                Moves(BoneMorph, Source, new Vector3(1, 2, 3), Shared.Around(Vector3.UnitZ, 80)),
                new Morph { Name = GroupMorph, Panel = 4, Type = MorphType.Group, Groups = [new GroupOffset(0, 0.5f)] },
                Moves(MorphAndKey, MorphAndKey, new Vector3(1, 0, -1), Shared.Around(Vector3.UnitZ, 90)),
            ],
            DisplayFrames =
            [
                new DisplayFrame("Root", "Root", true, [new DisplayElement(false, 0)]),
                new DisplayFrame("表情", "表情", true, [new DisplayElement(true, 0), new DisplayElement(true, 1), new DisplayElement(true, 2)]),
                new DisplayFrame("ボーン", "", false, [.. Enumerable.Range(1, bones.Count - 1).Select(i => new DisplayElement(false, i))]),
            ],
        });

        Morph Moves(string name, string bone, Vector3 move, Quaternion turn) => new()
        {
            Name = name, Panel = 4, Type = MorphType.Bone, Bones = [new BoneOffset(bones.FindIndex(b => b.Name == bone), move, turn)],
        };
    }
}
