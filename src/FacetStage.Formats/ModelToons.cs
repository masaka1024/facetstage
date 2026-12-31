using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>
/// The ten toons of a model, as the window of MMD shows them. A PMD has ten names, and each material the number of one. ASSUMED: a PMX has them at its materials: there toon 1 to 10 are the shared ones,
/// and each picture of the model takes, in the order of the materials, the first number whose shared toon no material uses.
/// </summary>
public static class ModelToons
{
    public const int Count = 10;

    /// <summary>The name that stands for a shared toon of MMD, "toon01.bmp" for the first.</summary>
    /// <param name="index">From 0.</param>
    public static string NameOf(int index) => $"toon{index + 1:00}.bmp";

    /// <summary>Which shared toon a name stands for; -1 for none.</summary>
    public static int SharedOf(string name)
    {
        for (var i = 0; i < Count; i++)
        {
            if (name.Equals(NameOf(i), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Their names.</summary>
    public static ImmutableArray<string> Of(ModelData model) =>
        model.Format == ModelFormat.Pmd && model.ToonFiles.Length == Count ? [.. model.ToonFiles] : [.. NumbersOf(model).Names];

    /// <summary>Which of the ten each material has; -1 for none, and for a picture that has no number.</summary>
    public static ImmutableArray<int> NumberOfMaterials(ModelData model) =>
        model.Format == ModelFormat.Pmd ? [.. model.Materials.Select(m => m.PmdToon < Count ? m.PmdToon : -1)] : [.. NumbersOf(model).Numbers];

    /// <summary>What a material has, by name; empty for none. What two files have in common whatever numbers they give.</summary>
    public static string NameAt(ModelData model, Material material) =>
        material.ToonIndex < 0 ? "" : material.SharedToon ? NameOf(material.ToonIndex) : material.ToonIndex < model.Textures.Length ? model.Textures[material.ToonIndex] : "";

    /// <summary>Whether two names mean the same file.</summary>
    public static bool AreSame(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>What can be a toon, by its ending.</summary>
    private static readonly string[] Endings = [".bmp", ".png", ".jpg", ".jpeg", ".tga", ".dds", ".gif"];

    /// <summary>The names of the pictures in the folder of the model, without those that mean the shared toons.</summary>
    public static string[] PicturesBeside(ModelData model)
    {
        try
        {
            return Path.GetDirectoryName(model.SourceFile) is not { } folder ? []
                : [.. Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)).Where(name => IsPicture(name) && SharedOf(name) < 0).Order(StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Why this cannot be a toon of the model, for the user; null when it can.</summary>
    public static string? Refusal(ModelData model, string name)
    {
        if (SharedOf(name) >= 0)
        {
            return null;
        }

        if (name.Length == 0 || !IsPicture(name))
        {
            return $"「{name}」は、トゥーンに使える絵ではありません。絵（{string.Join("、", Endings)}）を選んでください。";
        }

        // Only a name: a model that is given to somebody else has to find it beside itself.
        if (name != Path.GetFileName(name) || Path.GetDirectoryName(model.SourceFile) is not { } folder || TexturePath.Find(folder, name) is null)
        {
            return $"トゥーンの絵「{name}」が、モデルと同じフォルダーにありません。絵をモデルのフォルダーに入れてから選んでください。";
        }

        try
        {
            var length = Cp932.BytesToWrite(name, "トゥーンの絵の名前").Length;
            return model.Format == ModelFormat.Pmd && length >= PmdReader.ToonNameSize ? $"トゥーンの絵の名前「{name}」が長すぎます。半角で{PmdReader.ToonNameSize - 1}文字までです。名前を短くしてください。" : null;
        }
        catch (WriteException refused) when (model.Format == ModelFormat.Pmd)
        {
            return refused.Message;
        }
        catch (WriteException)
        {
            // A PMX can have any letters.
            return null;
        }
    }

    /// <summary>Whether the numbers of the file reach for all pictures that it would have.</summary>
    public static bool HasRoomFor(ModelData model, ImmutableArray<string> toons) => model.Format != ModelFormat.Pmx || PmxPatch.Fits(new ModelDraft(null, toons).Seen(model).Textures.Length - 1, model.PmxTextureSize);

    private static bool IsPicture(string name) => Endings.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    private static (string[] Names, int[] Numbers) NumbersOf(ModelData model)
    {
        var shared = model.Materials.Where(m => m.SharedToon).Select(m => m.ToonIndex).ToHashSet();
        var free = new Queue<int>(Enumerable.Range(0, Count).Where(i => !shared.Contains(i)));
        string[] names = [.. Enumerable.Range(0, Count).Select(NameOf)];
        var own = new Dictionary<int, int>();
        var numbers = new int[model.Materials.Length];
        foreach (var (i, material) in model.Materials.Index())
        {
            if (material.SharedToon || material.ToonIndex < 0)
            {
                numbers[i] = material.ToonIndex is >= 0 and < Count ? material.ToonIndex : -1;
                continue;
            }

            if (!own.TryGetValue(material.ToonIndex, out var number))
            {
                own.Add(material.ToonIndex, number = free.TryDequeue(out var next) ? next : -1);
                if (number >= 0)
                {
                    names[number] = model.Textures[material.ToonIndex];
                }
            }

            numbers[i] = number;
        }

        return (names, numbers);
    }

    internal static void PutInto(ModelData model, ImmutableArray<string> toons)
    {
        Check(toons);
        var (before, numbers, textures) = (Of(model), NumberOfMaterials(model), model.Textures.ToList());
        var folder = Path.GetDirectoryName(model.SourceFile);
        model.ToonFiles = model.Format == ModelFormat.Pmd ? [.. toons] : model.ToonFiles;
        model.Materials = [.. model.Materials.Select((material, i) => numbers[i] is >= 0 and var number && toons[number] != before[number] ? With(material, toons[number]) : material)];
        model.TexturePaths = [.. textures.Select((name, i) => i < model.TexturePaths.Length ? model.TexturePaths[i] : folder is null ? null : TexturePath.Find(folder, name))];
        model.Textures = [.. textures];

        Material With(Material material, string name)
        {
            var copy = material.Copy();
            var shared = SharedOf(name);

            // As the loader does it: a PMD takes a file of that name in its folder in place of the shared toon.
            copy.SharedToon = shared >= 0 && !(model.Format == ModelFormat.Pmd && folder is not null && TexturePath.Find(folder, name) is not null);
            copy.ToonIndex = copy.SharedToon ? shared : name.Length > 0 ? Add(name) : -1;
            return copy;
        }

        int Add(string name)
        {
            var index = textures.FindIndex(t => AreSame(t, name));
            if (index < 0)
            {
                index = textures.Count;
                textures.Add(name);
            }

            return index;
        }
    }

    internal static void Check(ImmutableArray<string> toons)
    {
        if (toons.Length != Count)
        {
            throw new WriteException($"トゥーンの数が{Count}個ではありません。このモデルの変更ではありません。");
        }
    }
}
