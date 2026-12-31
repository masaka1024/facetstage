using System.Security.Cryptography;

namespace FacetStage.Formats;

/// <summary>Loads a model file of any supported kind and finds its textures.</summary>
public static class ModelLoader
{
    public static ModelData Load(string path)
    {
        ModelData model;
        try
        {
            using var file = File.OpenRead(path);
            model = Reader(file)(file);
            if (!model.IsAccessory)
            {
                file.Position = 0;
                model.SourceStamp = Convert.ToHexString(SHA256.HashData(file));
            }
        }
        catch (FormatException error)
        {
            throw new FormatException($"「{path}」を読めません。{error.Message}", error);
        }
        catch (OutOfMemoryException error)
        {
            throw new FormatException($"「{path}」は大きすぎて、メモリーに入りません。", error);
        }

        if (model.Format == ModelFormat.X)
        {
            model.Name = Path.GetFileNameWithoutExtension(path);
        }

        model.SourceFile = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(model.SourceFile)!;
        if (model.Format == ModelFormat.Pmd)
        {
            UseLocalToons(model, folder);
        }

        model.TexturePaths = [.. model.Textures.Select(name => TexturePath.Find(folder, name))];
        for (var i = 0; i < model.Textures.Length; i++)
        {
            if (model.TexturePaths[i] is null && !model.IsScreen(i))
            {
                model.Warnings.Add($"テクスチャ「{model.Textures[i]}」が見つかりません。テクスチャなしで描きます。");
            }
        }

        return model;
    }

    /// <summary>Chooses the reader from the file's first bytes, not from its name.</summary>
    private static Func<Stream, ModelData> Reader(Stream file)
    {
        Span<byte> magic = stackalloc byte[4];
        var length = file.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false);
        file.Position = 0;
        magic = magic[..length];

        if (magic.SequenceEqual("PMX "u8)) return PmxReader.Read;
        if (magic.StartsWith("Pmd"u8)) return PmdReader.Read;
        if (magic.SequenceEqual("xof "u8)) return XReader.Read;
        throw new FormatException("PMX、PMD、Xのどれでもありません。");
    }

    /// <summary>MMD uses a toon file in the model's folder in place of its shared toon of the same name.</summary>
    private static void UseLocalToons(ModelData model, string folder)
    {
        var textures = model.Textures.ToList();
        foreach (var material in model.Materials.Where(m => m.SharedToon))
        {
            var name = ModelToons.NameOf(material.ToonIndex);
            if (TexturePath.Find(folder, name) is null)
            {
                continue;
            }

            var index = textures.IndexOf(name);
            if (index < 0)
            {
                index = textures.Count;
                textures.Add(name);
            }

            (material.SharedToon, material.ToonIndex) = (false, index);
        }

        model.Textures = [.. textures];
    }
}
