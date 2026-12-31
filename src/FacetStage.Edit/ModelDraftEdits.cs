using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>
/// The edits of what a model is itself: モデル拡張 of MMD. No project keeps them, only the model saved as a new one (<see cref="ModelSaver"/>). Until then the project has them beside it,
/// <see cref="ProjectContent.Drafts"/>, and its model as it is with them, <see cref="PmmModel.Data"/>; both come and go in one step.
/// </summary>
public static class ModelDraftEdits
{
    /// <summary>The model as it is with the changes, for the picture and the windows. The other one stays as it is.</summary>
    /// <param name="model">As its file has it, or with other changes: these go.</param>
    /// <exception cref="WriteException">The changes belong to another model.</exception>
    public static ModelData Seen(ModelData model, ModelDraft draft) => draft.Seen(model);

    /// <summary>What is changed of a model.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>; so in all of these.</param>
    public static ModelDraft Of(ProjectContent content, int place) => content.Drafts.GetValueOrDefault(content.Document.Models[place].Number, ModelDraft.Empty);

    /// <summary>Why nothing of this model can be changed, for the user; null when it can.</summary>
    public static string? Refusal(ProjectContent content, int place) => content.Document.Models[place] is var model && model.Data is null ? DraftTexts.IsMissing
        : content.Document.Models.Count(other => other.Number == model.Number) > 1 ? DraftTexts.NumberTwice : null; // Changes are known by the number, and would come to both.

    /// <summary>Why a text cannot be an English name of a model, for the user; null when it can.</summary>
    /// <param name="index">Which bone, expression or group, as in <see cref="EnglishNames"/>.</param>
    public static string? NameRefusal(ModelData model, EnglishNameKind kind, int index, string text)
    {
        var what = kind switch
        {
            EnglishNameKind.Model => DraftTexts.ModelName,
            EnglishNameKind.Comment => DraftTexts.Comment,
            EnglishNameKind.Bone => DraftTexts.BoneName(model.Bones[index].Name),
            EnglishNameKind.Morph => DraftTexts.MorphName(model.Morphs[index].Name),
            _ => DraftTexts.FrameName(EnglishNames.FramesOf(model).ElementAt(index).Name),
        };
        return EnglishNameRules.Refusal(model.Format, kind, text, what) is not { } refusal ? null : Speech.IsEnglish ? DraftTexts.NameRefused(what, text, EnglishNameRules.Room(model.Format, kind)) : refusal;
    }

    /// <summary>英語名編集: all English names at once. Those that the file has already are no change.</summary>
    /// <exception cref="EditException">One is too long, or cannot be written. Nothing was changed.</exception>
    public static ProjectContent SetNames(ProjectContent content, int place, EnglishNames names)
    {
        var model = ModelAt(content, place);
        Guard(() => new ModelDraft(names, null).Seen(model));
        var (own, now) = (EnglishNames.Of(model), EnglishNames.Of(content.Document.Models[place].Data!));
        Check(EnglishNameKind.Model, n => [n.Model]);
        Check(EnglishNameKind.Comment, n => [n.Comment]);
        Check(EnglishNameKind.Bone, n => n.Bones);
        Check(EnglishNameKind.Morph, n => n.Morphs);
        Check(EnglishNameKind.Frame, n => n.Frames);

        return With(content, place, Of(content, place) with { Names = names.Equals(own) ? null : names });

        // A name that is there already can be odd, and nobody has asked for another one.
        void Check(EnglishNameKind kind, Func<EnglishNames, ImmutableArray<string>> of)
        {
            var (before, present) = (of(own), of(now));
            foreach (var (i, text) in of(names).Index())
            {
                if (text != before[i] && text != present[i] && NameRefusal(model, kind, i, text) is { } refusal)
                {
                    throw new EditException(refusal + DraftTexts.Unchanged);
                }
            }
        }
    }

    /// <summary>ﾄｩｰﾝﾃｸｽﾁｬ変更: the ten names, see <see cref="ModelToons"/>. A new one is a shared toon or a picture in the folder of the model.</summary>
    /// <exception cref="EditException">There is no such picture there. Nothing was changed.</exception>
    public static ProjectContent SetToons(ProjectContent content, int place, ImmutableArray<string> toons)
    {
        var model = ModelAt(content, place);
        var (own, now) = (ModelToons.Of(model), Of(content, place).Toons ?? ModelToons.Of(model));
        if (toons.Length != ModelToons.Count)
        {
            throw new ArgumentException("There are ten toons.", nameof(toons));
        }

        // The lists show a name as the folder has it. The same one in other letters is no change, and the file keeps its own.
        toons = [.. toons.Select((name, i) => ModelToons.AreSame(name, own[i]) ? own[i] : name)];

        var used = ModelToons.NumberOfMaterials(model);
        foreach (var (i, name) in toons.Index().Where(t => t.Item != own[t.Index] && t.Item != now[t.Index]))
        {
            if (model.Format != ModelFormat.Pmd && !used.Contains(i))
            {
                throw new EditException(DraftTexts.ToonNotUsed(i) + DraftTexts.Unchanged);
            }

            if (ModelToons.Refusal(model, name) is { } refusal)
            {
                throw new EditException(refusal + DraftTexts.Unchanged);
            }
        }

        if (!ModelToons.HasRoomFor(model, toons))
        {
            throw new EditException(DraftTexts.TooManyPictures + DraftTexts.Unchanged);
        }

        return With(content, place, Of(content, place) with { Toons = toons.AsSpan().SequenceEqual(own.AsSpan()) ? null : toons });
    }

    /// <summary>
    /// The project goes on with the file into which a model with its changes was saved. The changes are in it now, so they are no draft any more; keys, places, the order and which effects it is drawn
    /// with stay. One step like any other: taken back, the project has the old file again and the changes beside it.
    /// </summary>
    /// <param name="file">Full path of the new one.</param>
    /// <param name="data">What was read of it.</param>
    /// <param name="automatic">What the objects get by themselves now, null when that is not known.</param>
    /// <param name="hasEffectsBeside">Whether there is an .emd or .fx beside the new file: it is not to change the picture either.</param>
    /// <param name="notes">Gets what the user should know.</param>
    /// <exception cref="EditException">The project cannot name this file, or it is another model. Nothing was changed.</exception>
    public static ProjectContent Use(ProjectContent content, int place, string file, ModelData data, AutomaticEffects? automatic = null, bool hasEffectsBeside = false, ICollection<string>? notes = null)
    {
        ModelEdits.CheckFile(file);
        var (old, before) = (content.Document.Models[place], ModelAt(content, place));
        if (data.Bones.Length != before.Bones.Length || data.Morphs.Length != before.Morphs.Length || data.Materials.Length != before.Materials.Length || data.Name != before.Name)
        {
            throw new EditException(DraftTexts.AnotherModel(file));
        }

        // What it had from the files beside the old one is written into the list, as nothing would be beside the new one.
        var id = EffectEdits.IdOf(content.Document, new ProjectObject(false, place));
        var isAutomatic = automatic is not null && automatic.Tabs.Any(t => t.Entries.Any(e => e.Id == id && e.Effect != EmmEffect.NotMentioned));
        content = isAutomatic || hasEffectsBeside ? content with { Effects = EffectEdits.Complete(content, automatic) } : content;
        var after = ModelEdits.Do(content, document => document with
        {
            Models = document.Models.SetItem(place, old with { File = file, Data = data, NameEnglish = ModelInProject.NameEnglish(data) }),
        }, automatic?.MmdFolder, notes);
        return after with { Drafts = after.Drafts.Remove(old.Number) };
    }

    /// <summary>The project with these changes in place of all that a model had.</summary>
    /// <exception cref="EditException">They do not belong to it.</exception>
    internal static ProjectContent With(ProjectContent content, int place, ModelDraft draft)
    {
        var (model, own) = (content.Document.Models[place], ModelAt(content, place));
        if (draft.Equals(Of(content, place)))
        {
            return content;
        }

        return content with
        {
            Document = content.Document with { Models = content.Document.Models.SetItem(place, model with { Data = Guard(() => draft.Seen(own)) }) },
            Drafts = draft.IsEmpty ? content.Drafts.Remove(model.Number) : content.Drafts.SetItem(model.Number, draft),
        };
    }

    /// <summary>Whether two states of a project differ in nothing but such changes, which no .pmm can have.</summary>
    internal static bool AreAllThatDiffers(ProjectContent a, ProjectContent b)
    {
        if (ReferenceEquals(a.Drafts, b.Drafts) || !ReferenceEquals(a.Effects, b.Effects) || a.Document.Models.Length != b.Document.Models.Length || !(a.Document with { Models = b.Document.Models }).Equals(b.Document))
        {
            return false;
        }

        return a.Document.Models.Zip(b.Document.Models).All(m => ReferenceEquals(m.First, m.Second) || (m.First with { Data = m.Second.Data }).Equals(m.Second));
    }

    /// <summary>As its file has it.</summary>
    private static ModelData ModelAt(ProjectContent content, int place) => Refusal(content, place) is { } refusal ? throw new EditException(refusal) : content.Document.Models[place].Data!.Original;

    private static T Guard<T>(Func<T> make)
    {
        try
        {
            return make();
        }
        catch (WriteException error)
        {
            throw new EditException(Speech.Details(error.Message) + DraftTexts.Unchanged);
        }
    }
}
