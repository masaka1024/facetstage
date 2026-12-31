using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>
/// The changes of models in a file beside a copy of the <see cref="AutoSave"/>: the .pmm has no place for them. It says for which file each was made, so that they never come to another model. The first line is a
/// sum over the rest: what is damaged is left out as a whole.
/// </summary>
public static class ModelDrafts
{
    internal const string Ending = ".models";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { IncludeFields = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <summary>What else an earlier program has put into it is not read.</summary>
    /// <param name="Number">Of the model in the project.</param>
    /// <param name="Stamp">See <see cref="ModelData.SourceStamp"/>.</param>
    private sealed record Entry(int Number, string Name, string? Stamp, EnglishNames? Names, ImmutableArray<string>? Toons);

    internal static byte[] Bytes(PmmDocument document, ImmutableDictionary<int, ModelDraft> drafts)
    {
        var entries = document.Models.Where(m => drafts.ContainsKey(m.Number)).Select(m => (Model: m, Draft: drafts[m.Number]))
            .Select(m => new Entry(m.Model.Number, m.Model.ShownName, m.Model.Data?.SourceStamp, m.Draft.Names, m.Draft.Toons)).ToArray();
        var text = JsonSerializer.SerializeToUtf8Bytes(entries, Options);
        return [.. Encoding.ASCII.GetBytes(Convert.ToHexString(SHA256.HashData(text))), (byte)'\n', .. text];
    }

    /// <summary>What was changed of the models when a copy was written, put into the project that was read from it.</summary>
    /// <param name="content">With its models as their files have them.</param>
    /// <param name="notes">Gets for the user what could not come back, and why.</param>
    /// <param name="waiting">Gets those of the notes that tell of what can still come back: a file of a model is not there or is another now, or the changes cannot be read just now.</param>
    /// <returns>The same project when there is nothing: the copy is of a program that knew no such file, or nothing was changed.</returns>
    public static ProjectContent Restored(ProjectContent content, LostWork work, ICollection<string> notes, ICollection<string>? waiting = null)
    {
        var file = Path.ChangeExtension(work.SavedAs, Ending);
        if (!File.Exists(file))
        {
            if (work.HadDrafts)
            {
                notes.Add(DraftTexts.CopyMissing);
            }

            return content;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(file);
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            // That says nothing of what is in it.
            Wait(DraftTexts.CopyNotRead);
            return content;
        }

        if (Read(bytes) is not { } entries)
        {
            notes.Add(DraftTexts.CopyDamaged);
            return content;
        }

        foreach (var entry in entries)
        {
            var place = content.Document.Models.Select(m => m.Number).ToList().IndexOf(entry.Number);
            if (place >= 0 && content.Document.Models[place].Data?.SourceStamp != entry.Stamp)
            {
                // The disk with it can be away, or another program has just changed it.
                Wait(DraftTexts.NotFitting(entry.Name));
                continue;
            }

            try
            {
                content = place >= 0 ? ModelDraftEdits.With(content, place, new ModelDraft(entry.Names, entry.Toons)) : throw new EditException("");
            }
            catch (EditException)
            {
                notes.Add(DraftTexts.NeverFitting(entry.Name));
            }
        }

        return content;

        void Wait(string note)
        {
            notes.Add(note);
            waiting?.Add(note);
        }
    }

    /// <returns>Null when it is damaged.</returns>
    private static Entry[]? Read(byte[] bytes)
    {
        var end = Array.IndexOf(bytes, (byte)'\n');
        if (end < 0 || Encoding.ASCII.GetString(bytes, 0, end) != Convert.ToHexString(SHA256.HashData(bytes.AsSpan(end + 1))))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Entry[]>(bytes.AsSpan(end + 1), Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <exception cref="IOException">What came to the disk is not what was meant.</exception>
    internal static void Check(Stream file, byte[] bytes)
    {
        var read = new MemoryStream();
        file.CopyTo(read);
        if (!read.GetBuffer().AsSpan(0, (int)read.Length).SequenceEqual(bytes) || Read(bytes) is null)
        {
            throw Speech.Ours(new IOException(SaveTexts.Differs));
        }
    }
}
