namespace FacetStage.Tests;

/// <summary>A test program that is stopped in the middle clears nothing away. The next one does it, and touches nothing that belongs to a program that still runs.</summary>
public sealed class TempFolderTests : IDisposable
{
    /// <summary>No program of Windows has a number like this.</summary>
    private const int Nobody = int.MaxValue;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Leftovers_OfAStoppedRun_AreClearedAway()
    {
        var gone = $"facetstage-読込-{Nobody}-abcdefgh.ijk";
        string[] stay =
        [
            $"facetstage-読込-{Environment.ProcessId}-abcdefgh.ijk", // of this program
            "facetstage-読込-abcdefgh.ijk", "facetstage-読込-12345678.123", // nobody knows whose
            $"facetstage-読込-{Nobody}", $"facetstage-{Nobody}-abcdefgh.ijk", $"other-読込-{Nobody}-abcdefgh.ijk", $"facetstage-読込-{Nobody}-a-b",
            $"facetstage-動画-{Nobody}-最終", $"facetstage-動画-{Nobody}-abcdefgh", $"facetstage-動画-{Nobody}-abcdefg6.ijk", $"facetstage-動画-{Nobody}-ABCDEFGH.IJK", // made by somebody
        ];
        foreach (var name in stay.Append(gone))
        {
            _folder.Write(Path.Combine(name, "MMD", "a.txt"), []);
        }

        TempFolder.ClearAfterOthers(_folder.Path);

        Assert.Equal(stay.Order(StringComparer.Ordinal), Directory.GetDirectories(_folder.Path).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
        Assert.All(stay, name => Assert.True(File.Exists(Path.Combine(_folder.Path, name, "MMD", "a.txt"))));
    }

    /// <summary>A program that the stopped one had started can still have it. It is no error, and the next time it goes.</summary>
    [Fact]
    public void Leftover_InUse_IsLeftToTheNextRun()
    {
        var name = $"facetstage-読込-{Nobody}-abcdefgh.ijk";
        var file = _folder.Write(Path.Combine(name, "a.txt"), []);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            TempFolder.ClearAfterOthers(_folder.Path);
            Assert.True(File.Exists(file));
        }

        TempFolder.ClearAfterOthers(_folder.Path);
        Assert.False(Directory.Exists(Path.Combine(_folder.Path, name)));
    }

    /// <summary>A test that was stopped while it had a file made read-only.</summary>
    [Fact]
    public void Leftover_WithAReadOnlyFile_IsClearedAway()
    {
        var name = $"facetstage-読込-{Nobody}-abcdefgh.ijk";
        File.SetAttributes(_folder.Write(Path.Combine(name, "MMD", "a.txt"), []), FileAttributes.ReadOnly);

        TempFolder.ClearAfterOthers(_folder.Path);

        Assert.False(Directory.Exists(Path.Combine(_folder.Path, name)));
    }

    [Fact]
    public void Folder_SaysWhoseItIs() => Assert.StartsWith($"facetstage-読込-{Environment.ProcessId}-", Path.GetFileName(_folder.Path));
}
