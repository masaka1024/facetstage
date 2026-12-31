using System.Text.RegularExpressions;
using FacetStage.MenuCheck;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The table of all menu items (tools\menu_check): nothing in the menus is unfinished, and nothing of MMD's is missing.</summary>
[Collection(GpuCollection.Name)]
public sealed class MenuCheckTests(GpuFixture gpu) : IDisposable
{
    private readonly TempFolder _folder = new();

    private MenuEntry[]? _entries;

    public void Dispose() => _folder.Dispose();

    /// <summary>Of the window itself.</summary>
    private MenuEntry[] Entries
    {
        get
        {
            if (_entries is null)
            {
                using var window = new PlayerWindow(gpu.Gpu, Path.Combine(_folder.Path, "settings.json"));
                _entries = window.Get(MenuTable.Of);
            }

            return _entries;
        }
    }

    [Fact]
    public void EveryItem_Works_OrSaysWhyNot()
    {
        Assert.NotEmpty(Entries);
        Assert.All(Entries, entry => Assert.True(entry.Works || entry.Reason.Length > 0, $"{entry.Path} {entry.Name} is grey for good and does not say why."));
        Assert.All(Entries.SelectMany(entry => new[] { entry.Name, entry.English, entry.Reason }), text => Assert.DoesNotContain(MenuTable.Unfinished, unfinished => text.Contains(unfinished)));

        // What was decided not to be made, and nothing else.
        Assert.Equal(
            [Command.Kinect, Command.KinectCapture, Command.KinectMirror, Command.KinectLostBones, Command.KinectDepth, Command.KinectFile, Command.EditPhysics],
            Entries.Where(entry => !entry.Works).Select(entry => entry.Command).OfType<Command>());
    }

    [Fact]
    public void Table_IsThatOfTheProgram()
    {
        var file = Path.Combine(TestPaths.Scenes, "..", "tools", "menu_check", MenuTable.File);
        Assert.Equal(MenuTable.Write(Entries), File.ReadAllText(file).ReplaceLineEndings("\n"));
    }

    /// <summary>The menus of MMD and MME as they were read from their window. Ours has them in the same order, and only the last menu besides.</summary>
    [Fact]
    public void Menus_AreThoseOfMmd()
    {
        Assert.SkipWhen(TestPaths.Rest is null, "testdata.json does not say where the recordings are.");
        var file = Path.Combine(TestPaths.Rest!, "english", "日本語", "メニュー.txt");
        Assert.SkipUnless(File.Exists(file), "The menus of MMD were not recorded.");

        // "  *221 地面影表示(&S)": a mark when it is on, the number, the name, a key, and whether it is grey. Lines, and an item twice in the file without a number, have the number 0.
        var recorded = File.ReadLines(file).Select(line => Regex.Match(line, @"^\s+\*?(\d+) ([^\t]+?)(\t.*)?( 灰色)?$")).Where(match => match.Success && match.Groups[1].Value != "0").Select(match => match.Groups[2].Value);
        Assert.Equal(recorded, Entries.Where(entry => entry.Command is not null && entry.IsOfMmd).Select(entry => entry.Name));
    }

    /// <summary>The same of the window for effects, with the two items that are not made.</summary>
    [Fact]
    public void EffectMenus_AreThoseOfMme()
    {
        Assert.SkipWhen(TestPaths.Output is null, "testdata.json does not say where the recordings are.");
        var file = Path.Combine(TestPaths.Output!, "assign_look", "窓_行.txt");
        Assert.SkipUnless(File.Exists(file), "The menus of MME were not recorded.");
        var recorded = File.ReadLines(file).Select(line => Regex.Match(line, @"^item \d+\t.*\t([^\t]+?)\(&.\) > (.+)$")).Where(match => match.Success).Select(match => $"{match.Groups[1].Value}: {match.Groups[2].Value}").ToArray();
        Assert.Equal(12, recorded.Length);
        Assert.Equal(recorded, Entries.Where(entry => entry.Command is null).Select(entry => $"{entry.Path.Split(" ＞ ")[1]}: {entry.Name}"));
    }
}
