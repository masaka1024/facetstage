using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>A picture that a model uses.</summary>
/// <param name="Name">As the model names it.</param>
/// <param name="File">Full path of where it is.</param>
public sealed record ModelPicture(string Name, string File);

/// <summary>
/// 拡張モデル保存: a model with its changes as a new file, see <see cref="PmdPatch"/>. The file from which it comes is only read. A file is put into its place when it is whole and was read again (<see cref="SafeFile"/>);
/// whatever goes wrong, what stood there and the changes stay.
/// </summary>
public static partial class ModelSaver
{
    /// <summary>Why nothing is written over a file that the project uses, or can have again by undo; for the user.</summary>
    public static string UsedRefusal(string file) => DraftTexts.IsUsed(file);

    /// <summary>Why nothing is written over a file that has the changes of another model since a moment; for the user.</summary>
    public static string SavedRefusal(string file, string model) => DraftTexts.HasAnotherModel(file, model);

    /// <summary>With its dot.</summary>
    public static string EndingOf(ModelData model) => model.Format == ModelFormat.Pmd ? ".pmd" : ".pmx";

    /// <summary>What is proposed: "name_ex.pmd", and "name_ex2.pmd" when there is one already or it is the one that is worked on.</summary>
    public static string ProposedName(ModelData model)
    {
        var (folder, name) = (Path.GetDirectoryName(model.SourceFile) ?? "", Path.GetFileNameWithoutExtension(model.SourceFile) ?? model.Name);
        var (first, ending) = (1, ProposedEnding().Match(name));
        if (ending.Success)
        {
            (name, first) = (name[..ending.Index], ending.Groups["number"] is { Success: true } number ? int.Parse(number.Value, CultureInfo.InvariantCulture) + 1 : 2);
        }

        for (var i = first; ; i++)
        {
            var proposed = $"{name}_ex{(i == 1 ? "" : i)}{EndingOf(model)}";
            if (!File.Exists(Path.Combine(folder, proposed)))
            {
                return proposed;
            }
        }
    }

    /// <summary>What was put behind a name before, also more than once.</summary>
    [GeneratedRegex(@"(?<=.)(_ex(?<number>[2-9]|[1-9][0-9]{1,2})?)+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProposedEnding();

    /// <summary>The pictures that a model would not find any more from another folder: they are there now, and either nothing is there or something else.</summary>
    /// <param name="model">With its changes.</param>
    /// <param name="folder">Where it is to be saved.</param>
    /// <returns>Those that are missing, which can be copied, and the names of those that nobody can put there: something else has the name, or it leads elsewhere.</returns>
    public static (ImmutableArray<ModelPicture> Missing, ImmutableArray<string> Others) PicturesElsewhere(ModelData model, string folder)
    {
        var (missing, others) = (ImmutableArray.CreateBuilder<ModelPicture>(), ImmutableArray.CreateBuilder<string>());
        foreach (var picture in ModelPictures.Of(model))
        {
            switch (ModelPictures.Find(folder, picture.Name))
            {
                case null when ModelPictures.PlaceIn(folder, picture.Name) is null:
                    // It leads out of the folder of the model, where nothing is to be written.
                    others.Add(picture.Name);
                    break;
                case null:
                    missing.Add(new ModelPicture(picture.Name, picture.File));
                    break;
                case var there when !there.Equals(picture.File, StringComparison.OrdinalIgnoreCase) && !AreSame(there, picture.File):
                    others.Add(picture.Name);
                    break;
            }
        }

        others.AddRange(ModelPictures.SharedToonsReplacedIn(model, folder));
        return (missing.ToImmutable(), others.ToImmutable());
    }

    /// <param name="model">As it is in the project, with or without the changes.</param>
    /// <param name="path">Full path that the user has chosen, and has said yes to when there is a file.</param>
    /// <param name="pictures">Those that are to be copied beside it. None ever takes the place of another file.</param>
    /// <param name="refusal">Why nothing may be written over this file, for the user, whatever way there is written; null when it may. Asked again just before the file gets its place.</param>
    /// <param name="mayReplace">Whether there was a file when the user has chosen the name, and he has said that it may go. One that comes later is somebody else's.</param>
    /// <exception cref="EditException">It could not be saved; why, for the user. All is as before.</exception>
    public static void Save(ModelData model, ModelDraft draft, string path, IReadOnlyList<ModelPicture> pictures, Func<string, string?> refusal, bool mayReplace) =>
        Save(model, draft, path, pictures, refusal, mayReplace, new FileSteps());

    internal static void Save(ModelData model, ModelDraft draft, string path, IReadOnlyList<ModelPicture> pictures, Func<string, string?> refusal, bool mayReplace, FileSteps files)
    {
        model = model.Original;
        path = Path.GetFullPath(path);
        if (!Path.GetExtension(path).Equals(EndingOf(model), StringComparison.OrdinalIgnoreCase))
        {
            throw new EditException(DraftTexts.WrongEnding(EndingOf(model)));
        }

        CheckUse();
        var original = ReadOriginal(model);
        var isThere = File.Exists(path);
        var copied = new List<string>();
        try
        {
            var bytes = model.Format == ModelFormat.Pmd ? PmdPatch.Write(original, draft) : PmxPatch.Write(original, draft);
            CheckContent(bytes, model, draft);
            SafeFile.CheckPlace(path, keepsBackup: false);
            foreach (var picture in pictures)
            {
                Copy(picture, Path.GetDirectoryName(path)!, copied, files);
            }

            SafeFile.Replace(path, stream => stream.Write(bytes, 0, bytes.Length), stream =>
            {
                var read = new MemoryStream();
                stream.CopyTo(read);
                if (!read.GetBuffer().AsSpan(0, (int)read.Length).SequenceEqual(bytes))
                {
                    throw Speech.Ours(new IOException(SaveTexts.FileDiffers));
                }

                CheckContent(read.ToArray(), model, draft);
                CheckUse();
            }, keepsBackup: false, files, mayReplace);
        }
        catch (Exception error)
        {
            // A model that is not there needs none of them.
            copied.ForEach(file => SafeFile.Discard(file, files));
            if (SafeFile.IsOfDisk(error) || error is WriteException or ArgumentException or NotSupportedException or FormatException)
            {
                throw new EditException(SaveTexts.NotSaved(path, error, isThere));
            }

            throw;
        }

        void CheckUse()
        {
            if ((path.Equals(model.SourceFile, StringComparison.OrdinalIgnoreCase) ? DraftTexts.IsUsed(path) : refusal(path)) is { } why)
            {
                throw new EditException(why);
            }
        }
    }

    /// <summary>The bytes for which the changes were made, and no others.</summary>
    private static byte[] ReadOriginal(ModelData model)
    {
        if (model.SourceFile is not { } file || model.SourceStamp is not { } stamp)
        {
            throw new EditException(DraftTexts.NoOriginal);
        }

        byte[] bytes;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            var memory = new MemoryStream();
            stream.CopyTo(memory);
            bytes = memory.ToArray();
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            throw new EditException(DraftTexts.OriginalNotRead(file));
        }

        return Convert.ToHexString(SHA256.HashData(bytes)) == stamp ? bytes : throw new EditException(DraftTexts.OriginalChanged);
    }

    /// <summary>What a reader makes of the new file must be what the user has seen.</summary>
    private static void CheckContent(byte[] bytes, ModelData model, ModelDraft draft)
    {
        var written = model.Format == ModelFormat.Pmd ? PmdReader.Read(new MemoryStream(bytes)) : PmxReader.Read(new MemoryStream(bytes));
        var seen = draft.Seen(model);
        var isRight = (draft.Names is null || EnglishNames.Of(written).Equals(draft.Names))
            && written.Materials.Length == seen.Materials.Length && (draft.Toons is null || written.Materials.Zip(seen.Materials).All(m => HasToon(written, m.First, seen, m.Second)))
            && (draft.Toons is null || model.Format != ModelFormat.Pmd || written.ToonFiles.SequenceEqual(draft.Toons.Value))
            && written.RigidBodies.SequenceEqual(seen.RigidBodies) && written.Joints.SequenceEqual(seen.Joints)
            && written.Name == model.Name && written.Comment == model.Comment && written.Bones.Length == model.Bones.Length && written.Morphs.Length == model.Morphs.Length
            && written.Vertices.Length == model.Vertices.Length && written.Indices.AsSpan().SequenceEqual(model.Indices);
        if (!isRight)
        {
            throw Speech.Ours(new IOException(SaveTexts.FileDiffers));
        }

        static bool HasToon(ModelData a, Material x, ModelData b, Material y) => ModelToons.NameAt(a, x).Equals(ModelToons.NameAt(b, y), StringComparison.OrdinalIgnoreCase);
    }

    private static void Copy(ModelPicture picture, string folder, List<string> copied, FileSteps files)
    {
        var target = ModelPictures.PlaceIn(folder, picture.Name) ?? throw Speech.Ours(new IOException(DraftTexts.PictureNotCopied(picture.Name)));
        if (File.Exists(target))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var bytes = File.ReadAllBytes(picture.File);
            SafeFile.Replace(target, stream => stream.Write(bytes, 0, bytes.Length), stream =>
            {
                if (stream.Length != bytes.Length)
                {
                    throw Speech.Ours(new IOException(SaveTexts.FileDiffers));
                }
            }, keepsBackup: false, files, mayReplace: false);
            copied.Add(target);
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            throw Speech.Ours(new IOException(DraftTexts.PictureNotCopied(picture.Name) + (Speech.IsOurs(error) ? Speech.Details(error.Message) : ""), error));
        }
    }

    private static bool AreSame(string a, string b)
    {
        try
        {
            return new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch (Exception error) when (SafeFile.IsOfDisk(error))
        {
            return false;
        }
    }
}
