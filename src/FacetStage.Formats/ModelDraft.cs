using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>What a user has changed of a model and what no project keeps (モデル拡張): only the model saved as a new one has it. Null for what is as in the file.</summary>
/// <param name="Toons">Ten names, see <see cref="ModelToons"/>.</param>
public sealed record ModelDraft(EnglishNames? Names, ImmutableArray<string>? Toons)
{
    /// <summary>Nothing is changed.</summary>
    public static ModelDraft Empty { get; } = new(null, null);

    public bool IsEmpty => Names is null && Toons is null;

    /// <summary>By what is in them, not by which array it is.</summary>
    public bool Equals(ModelDraft? other) =>
        ReferenceEquals(this, other) || other is not null && Equals(Names, other.Names) && AreSame(Toons, other.Toons);

    public override int GetHashCode() => HashCode.Combine(Names, Toons?.Length);

    private static bool AreSame(ImmutableArray<string>? a, ImmutableArray<string>? b) => a is { } x ? b is { } y && x.AsSpan().SequenceEqual(y.AsSpan()) : b is null;

    /// <summary>
    /// The model as it is with this, for the picture. The other one stays as it is. It is always made from the model of the file, <see cref="ModelData.Original"/>, whatever was changed before.
    /// </summary>
    /// <exception cref="WriteException">It belongs to another model.</exception>
    public ModelData Seen(ModelData model)
    {
        model = model.Original;
        if (IsEmpty)
        {
            return model;
        }

        var seen = model.Copy();
        Names?.PutInto(seen);
        if (Toons is { } toons)
        {
            ModelToons.PutInto(seen, toons);
        }

        return seen;
    }
}

/// <summary>The names of a model for people who read no Japanese.</summary>
/// <param name="Bones">One for each bone.</param>
/// <param name="Morphs">One for each morph. That of the "base" of a PMD counts for nothing: the file has no place for it.</param>
/// <param name="Frames">One for each display frame that is not a special one: those have their names from the format.</param>
public sealed record EnglishNames(string Model, string Comment, ImmutableArray<string> Bones, ImmutableArray<string> Morphs, ImmutableArray<string> Frames)
{
    public bool Equals(EnglishNames? other) =>
        other is not null && Model == other.Model && Comment == other.Comment && Bones.AsSpan().SequenceEqual(other.Bones.AsSpan()) && Morphs.AsSpan().SequenceEqual(other.Morphs.AsSpan())
        && Frames.AsSpan().SequenceEqual(other.Frames.AsSpan());

    public override int GetHashCode() => HashCode.Combine(Model, Comment, Bones.Length, Morphs.Length, Frames.Length);

    /// <summary>What a model has. An old PMD that has none begins with the Japanese ones, as in the window of MMD (extend), as far as there is room for them.</summary>
    public static EnglishNames Of(ModelData model) => model.Format == ModelFormat.Pmd && !model.HasEnglish
        ? new(Cut(EnglishNameKind.Model, model.Name), Cut(EnglishNameKind.Comment, model.Comment), [.. model.Bones.Select(b => Cut(EnglishNameKind.Bone, b.Name))],
            [.. model.Morphs.Select(m => IsBase(model, m) ? "" : Cut(EnglishNameKind.Morph, m.Name))], [.. FramesOf(model).Select(f => Cut(EnglishNameKind.Frame, f.Name))])
        : new(model.NameEnglish, model.CommentEnglish, [.. model.Bones.Select(b => b.NameEnglish)], [.. model.Morphs.Select(m => IsBase(model, m) ? "" : m.NameEnglish)],
            [.. FramesOf(model).Select(f => f.NameEnglish)]);

    private static string Cut(EnglishNameKind kind, string text) => Cp932.Cut(text, EnglishNameRules.Room(ModelFormat.Pmd, kind)!.Value);

    /// <summary>Whether it is the one that a PMD has only for the others, and that no window shows.</summary>
    public static bool IsBase(ModelData model, Morph morph) => model.Format == ModelFormat.Pmd && morph.Panel == 0;

    /// <summary>The display frames that <see cref="Frames"/> names.</summary>
    public static IEnumerable<DisplayFrame> FramesOf(ModelData model) => model.DisplayFrames.Where(f => !f.Special);

    /// <summary>Whether there is one name for each thing of the model.</summary>
    internal void Check(ModelData model)
    {
        if (Bones.Length != model.Bones.Length || Morphs.Length != model.Morphs.Length || Frames.Length != FramesOf(model).Count())
        {
            throw new WriteException("英語名の数が、モデルのボーン、表情、表示枠の数と違います。このモデルの変更ではありません。");
        }
    }

    internal void PutInto(ModelData model)
    {
        Check(model);
        (model.HasEnglish, model.NameEnglish, model.CommentEnglish) = (true, Model, Comment);
        model.Bones = [.. model.Bones.Select((bone, i) => bone.WithEnglish(Bones[i]))];
        model.Morphs = [.. model.Morphs.Select((morph, i) => IsBase(model, morph) ? morph : morph.WithEnglish(Morphs[i]))];
        var next = 0;
        model.DisplayFrames = [.. model.DisplayFrames.Select(frame => frame.Special ? frame : frame with { NameEnglish = Frames[next++] })];
    }
}

/// <summary>Which name of a model it is.</summary>
public enum EnglishNameKind { Model, Comment, Bone, Morph, Frame }

/// <summary>What the files have room for.</summary>
public static class EnglishNameRules
{
    /// <summary>
    /// How many bytes a PMD has for it, without the zero behind it; null for a PMX, where names can be as long as one likes. No PMD was found in which a text fills its field to the end, so nobody knows whether
    /// MMD reads that; such a one is never made, and stays only where a file has it.
    /// </summary>
    public static int? Room(ModelFormat format, EnglishNameKind kind) => format != ModelFormat.Pmd ? null : kind switch
    {
        EnglishNameKind.Comment => PmdReader.CommentSize - 1,
        EnglishNameKind.Frame => PmdReader.FrameNameSize - 1,
        _ => PmdReader.NameSize - 1,
    };

    /// <summary>Why this cannot be such a name, for the user; null when it can.</summary>
    /// <param name="what">What it is the name of.</param>
    public static string? Refusal(ModelFormat format, EnglishNameKind kind, string text, string what) => Refusal(text, what, Room(format, kind), kind == EnglishNameKind.Comment);

    /// <param name="most">So many bytes in a PMD; null for a PMX.</param>
    internal static string? Refusal(string text, string what, int? most, bool hasLines = false)
    {
        if (text.Contains('\0') || (!hasLines && text.AsSpan().ContainsAny('\r', '\n')))
        {
            return $"{what}に、改行や書けない文字があります。1行で書いてください。";
        }

        if (text.EnumerateRunes().Any(r => r == System.Text.Rune.ReplacementChar))
        {
            return $"{what}「{text}」に、書けない文字があります。書き直してください。";
        }

        if (most is not { } room)
        {
            return null;
        }

        try
        {
            var length = Cp932.BytesToWrite(text, what).Length;
            return length <= room ? null : $"{what}「{Shortened(text)}」は長すぎます。PMDでは半角で{room}文字（全角で{room / 2}文字）までです。今は半角で{length}文字分あります。";
        }
        catch (WriteException refused)
        {
            return refused.Message;
        }
    }

    private static string Shortened(string text) => text.Length > 40 ? text[..40] + "…" : text;
}
