using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>
/// A small PMX for the question what MMD makes of names: with characters that Shift_JIS lacks, and too long for the fields of a VMD (15
/// bytes for bones and morphs, 20 for IK and the model). A character of Japanese takes two bytes.
/// </summary>
internal static class NamesModel
{
    public const string File = "名前の試験.pmx";

    public const string Centre = "センター", LongIk = "aとても長い名前のＩＫ右";

    /// <summary>Longer than 20 bytes, also without what Shift_JIS lacks.</summary>
    private const string ModelName = "名前の試験모델简体とても長い";

    public static readonly (string Name, string What)[] BoneNames =
    [
        (Centre, "普通の名前"),
        ("가나다", "cp932にない文字だけ。「???」になるなら次と同じ名前"),
        ("라마바", "同じく"),
        ("左腕简体", "cp932にない文字が1つ（简）"),
        ("é腕", "「é」は、変換のしかたによっては「e」になる"),
        ("波\u301C線", "U+301Cの波線。変換のしかたによってはcp932の「～」になる"),
        ("十五バイトちょa", "ちょうど15バイト"),
        ("十六バイトちょう", "16バイト。15で切ると「う」の途中"),
        ("十六バイトちょこ", "15で切ると、前のボーンと同じバイト"),
        ("a半角一つ全角八つ", "17バイト。15で切ると文字の切れ目"),
        ("ascii_name_longer_A", "半角だけで19バイト"),
        ("ascii_name_longer_B", "15で切ると、前のボーンと同じ"),
        ("足根", "IKの元"),
        ("足中", "IKの中"),
        ("足先", "IKの先"),
        (LongIk, "IKのボーン。23バイト。VMDのIKの欄（20）でも、文字の途中で切れる"),
    ];

    public static readonly (string Name, string What)[] MorphNames =
    [
        ("笑い", "普通の名前"),
        ("웃음", "cp932にない文字だけ"),
        ("울음", "「??」になるなら前と同じ名前"),
        ("とても長い表情の名", "18バイト"),
        ("とても長い表情の色", "15で切ると、前のモーフと同じ"),
    ];

    public static byte[] Write()
    {
        const BoneFlags usual = BoneFlags.Rotatable | BoneFlags.Movable | BoneFlags.Visible | BoneFlags.Operable;
        var bones = BoneNames.Select((b, i) => new Bone
        {
            Name = b.Name, Parent = i == 0 ? -1 : 0, Flags = usual, TailOffset = new Vector3(0, -1, 0),
            Position = i == 0 ? new Vector3(0, 8, 0) : new Vector3(((i - 1) % 6 * 2) - 5, 16 - ((i - 1) / 6 * 4), 0),
        }).ToArray();
        var (root, middle, end) = (bones.Length - 4, bones.Length - 3, bones.Length - 2);
        (bones[root].Position, bones[middle].Position, bones[end].Position) = (new Vector3(4, 7, 0), new Vector3(4, 4, -0.3f), new Vector3(4, 1, 0));
        (bones[middle].Parent, bones[end].Parent) = (root, middle);
        var ik = bones[^1];
        ik.Position = bones[end].Position;
        ik.Flags |= BoneFlags.Ik;
        ik.Ik = new IkData { Target = end, LoopCount = 20, LimitAngle = 1, Links = [new IkLink(middle, false, default, default), new IkLink(root, false, default, default)] };

        return SmallPmx.Write(new ModelData
        {
            Name = ModelName, NameEnglish = "names", Comment = "FacetStage tools/motions",
            Bones = bones,
            Morphs = [.. MorphNames.Select((m, i) => new Morph
            {
                Name = m.Name, Panel = (byte)((i % 4) + 1), Type = MorphType.Bone, Bones = [new BoneOffset(i + 1, new Vector3(0, 1 + i, 0), Quaternion.Identity)],
            })],
            DisplayFrames =
            [
                new DisplayFrame("Root", "Root", true, [new DisplayElement(false, 0)]),
                new DisplayFrame("表情", "Exp", true, [.. MorphNames.Index().Select(m => new DisplayElement(true, m.Index))]),
                new DisplayFrame("뼈 骨", "", false, [.. Enumerable.Range(1, bones.Length - 1).Select(i => new DisplayElement(false, i))]),
            ],
        });
    }
}
