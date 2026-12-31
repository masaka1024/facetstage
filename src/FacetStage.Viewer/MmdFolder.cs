namespace FacetStage.Viewer;

/// <summary>The user's MikuMikuDance, where the models and songs lie that projects name.</summary>
internal static class MmdFolder
{
    private const string Program = "MikuMikuDance.exe", Data = "Data";

    /// <returns>What is wrong with it, for the user; null when MMD is there.</returns>
    public static string? Problem(string folder)
    {
        folder = folder.Trim();
        return folder.Length == 0 ? Texts.NoFolder
            : !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder) ? Texts.FolderIsMissing
            : !File.Exists(Path.Combine(folder, Program)) ? Texts.NotInFolder(Program)
            : !Directory.Exists(Path.Combine(folder, Data)) ? Texts.NoDataFolder(Data)
            : null;
    }

    /// <summary>The MMD in which a file lies, as many projects do; null when it lies elsewhere.</summary>
    public static string? Around(string file)
    {
        for (var folder = Path.GetDirectoryName(file); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Problem(folder) is null)
            {
                return folder;
            }
        }

        return null;
    }
}
