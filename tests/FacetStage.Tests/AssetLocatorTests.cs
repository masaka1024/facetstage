using System.Collections.Concurrent;
using System.Diagnostics;
using FacetStage.Motions;
using FacetStage.Scene;

namespace FacetStage.Tests;

public sealed class AssetLocatorTests : IDisposable
{
    private readonly TempFolder _folder = new("locator");

    public void Dispose() => _folder.Dispose();

    private string Mmd => Path.Combine(_folder.Path, "MMD");

    private string Pmm => Path.Combine(_folder.Path, "songs", "x.pmm");

    private string Put(string path, string text = "")
    {
        var full = Path.Combine(_folder.Path, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, PmmWriter.Bytes(text));
        return full;
    }

    [Fact]
    public void Locator_FindsBundledFiles()
    {
        var mmd = TestPaths.Require("mmd:");
        var locator = new AssetLocator(mmd, Path.Combine(mmd, "UserFile", "x.pmm"));

        Assert.Equal(Path.Combine(mmd, @"UserFile\Model\初音ミク.pmd"), locator.Find(@"G:\MikuMikuDance_v811x64\UserFile\Model\初音ミク.pmd"));
        // This is how the oldest sample names it.
        Assert.Equal(Path.Combine(mmd, @"UserFile\Model\初音ミクmetal.pmd"), locator.Find(@"HB\DownLoad\MikuMikuDance_v610\UserFile\Model\初音ミクmetal.pmd"));
        Assert.Empty(locator.Missing);
    }

    [Fact]
    public void Locator_Vac()
    {
        var mmd = TestPaths.Require("mmd:");
        var locator = new AssetLocator(mmd, Path.Combine(mmd, "UserFile", "x.pmm"));

        var found = locator.FindAccessory(@"G:\MikuMikuDance_v740\UserFile\Accessory\ネギ(右手).vac")!;

        Assert.Equal(Path.Combine(mmd, @"UserFile\Accessory\negi.x"), found.File);
        Assert.Equal("右手首", found.Vac!.Bone);
        Assert.Null(locator.FindAccessory(@"G:\MMD\UserFile\Accessory\stage01.x")!.Vac);
    }

    [Fact]
    public void Locator_Order()
    {
        // From the last place to the first: each new file wins.
        var written = Path.Combine(_folder.Path, @"old\UserFile\Model\a.pmx");
        var locator = new AssetLocator(Mmd, Pmm);
        Assert.Null(locator.Find(written));
        var missing = Assert.Single(locator.Missing);
        foreach (var place in new[] { @"songs\Wave\a.pmx", @"songs\Accessory\a.pmx", @"songs\Model\a.pmx", @"songs\a.pmx", @"MMD\UserFile\Model\a.pmx", @"old\UserFile\Model\a.pmx" })
        {
            Assert.Equal(Put(place), locator.Find(written));
        }

        Assert.Empty(locator.Missing);    // found in the end
        Assert.Equal((written, (string?)null), (missing.Written, missing.Refusal));
        Assert.Equal([
            @"old\UserFile\Model\a.pmx", @"MMD\UserFile\Model\a.pmx", @"songs\a.pmx", @"songs\Model\a.pmx", @"songs\Accessory\a.pmx", @"songs\Wave\a.pmx",
        ], missing.LookedAt.Select(p => Path.GetRelativePath(_folder.Path, p)));
    }

    [Fact]
    public void Locator_RelativeNames_StartAtMmd()
    {
        var file = Put(@"MMD\ray-mmd\ray.x");
        var sibling = Put(@"ray\ray.fx");
        var locator = new AssetLocator(Mmd, Pmm);

        Assert.Equal(file, locator.Find(@"ray-mmd\ray.x"));
        Assert.Equal(file, locator.Find("RAY-MMD/./ray.x"), ignoreCase: true);
        Assert.Equal(sibling, locator.Find(@"..\ray\ray.fx"));
        Assert.Null(locator.Find(""));
        Assert.Null(locator.Find("ray-mmd"));    // a folder
        Assert.Equal(["ray-mmd"], locator.Missing.Select(m => m.Written));    // an empty name means that there is nothing
    }

    [Fact]
    public void Locator_RestAfterUserFile_StaysInMmd()
    {
        Put(@"secret\a.pmx");
        var locator = new AssetLocator(Mmd, Pmm);

        Assert.Null(locator.Find(@"G:\UserFile\..\..\secret\a.pmx"));
        Assert.DoesNotContain(locator.Missing[0].LookedAt, p => p.StartsWith(_folder.Path) && p.Contains("secret"));
    }

    [Theory]
    [InlineData(@"\\server\share\UserFile\Model\a.pmx")]
    [InlineData("//server/share/UserFile/Model/a.pmx")]
    [InlineData(@"\/server\share\UserFile\Model\a.pmx")]
    [InlineData(@"\\?\UNC\server\share\UserFile\Model\a.pmx")]
    [InlineData(@"\\.\UNC\server\share\UserFile\Model\a.pmx")]
    [InlineData(@"\??\UNC\server\share\UserFile\Model\a.pmx")]
    [InlineData(@"\\?\C:\UserFile\Model\a.pmx")]
    public void Locator_RefusesServers(string written)
    {
        var asked = new List<string>();
        var locator = new AssetLocator(Mmd, Pmm) { FileExists = path => { asked.Add(path); return false; } };

        Assert.Null(locator.Find(written));

        var missing = Assert.Single(locator.Missing);
        Assert.Contains("ほかのPC", missing.Refusal);
        // It may still be looked for on this PC.
        Assert.Contains(Path.Combine(Mmd, @"UserFile\Model\a.pmx"), asked);
        Assert.All(asked, path => Assert.StartsWith(_folder.Path, path));
        Assert.Equal(asked, missing.LookedAt);
    }

    [Theory]
    [InlineData(@"C:\models\NUL")]
    [InlineData(@"C:\models\con.pmx")]
    [InlineData(@"C:\aux\a.pmx")]
    [InlineData(@"C:\models\com1 .x")]
    [InlineData("COM²")]
    [InlineData("CONIN$")]
    [InlineData(@"C:\models\a.pmx:stream")]
    [InlineData(@"C:a.pmx")]
    [InlineData("a\0b.pmx")]
    [InlineData("a?.pmx")]
    [InlineData(@"UserFile\Model\*.pmx")]
    public void Locator_RefusesDevicesAndOddNames(string written)
    {
        var asked = new List<string>();
        var locator = new AssetLocator(Mmd, Pmm) { FileExists = path => { asked.Add(path); return true; } };

        Assert.Null(locator.Find(written));
        Assert.Empty(asked);
        Assert.NotNull(Assert.Single(locator.Missing).Refusal);
    }

    [Fact]
    public void Locator_VeryLongNames_End()
    {
        var locator = new AssetLocator(Mmd, Pmm);
        Assert.Null(locator.Find(@"C:\" + new string('x', 100_000)));
        Assert.Null(locator.Find(string.Concat(Enumerable.Repeat(@"UserFile\", 10_000)) + "a.pmx"));
        Assert.Null(locator.Find(@"C:\" + new string('x', 300) + ".pmx"));
        Assert.Equal(3, locator.Missing.Count);
    }

    [Fact]
    public void Locator_DriveThatDoesNotAnswer_IsAskedOnce()
    {
        var file = Put(@"MMD\UserFile\Model\a.pmx");
        var asked = new ConcurrentBag<string>();
        using var release = new ManualResetEventSlim();
        var locator = new AssetLocator(Mmd, Pmm)
        {
            Patience = TimeSpan.FromMilliseconds(200),
            KindOfDrive = root => root == @"Q:\" ? DriveType.Network : root == @"R:\" ? DriveType.NoRootDirectory : DriveType.Fixed,
            FileExists = path =>
            {
                asked.Add(path);
                if (path.StartsWith('Q'))
                {
                    release.Wait();
                }

                return File.Exists(path);
            },
        };

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(file, locator.Find(@"Q:\UserFile\Model\a.pmx"));
            Assert.Equal(file, locator.Find(@"R:\UserFile\Model\a.pmx"));
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"{watch.Elapsed}");
        Assert.Single(asked, path => path.StartsWith('Q'));
        Assert.DoesNotContain(asked, path => path.StartsWith('R'));
        release.Set();
    }

    [Theory]
    [InlineData(@"\\server\share\negi.x")]
    [InlineData("nul.x")]
    [InlineData("")]
    public void FindAccessory_VacOfAStranger(string inside)
    {
        Put(@"MMD\a.vac", $"名前\r\n{inside}\r\n1.0\r\n");
        var asked = new List<string>();
        var locator = new AssetLocator(Mmd, Pmm) { FileExists = path => { asked.Add(path); return File.Exists(path); } };

        Assert.Null(locator.FindAccessory("a.vac"));

        Assert.All(asked, path => Assert.StartsWith(_folder.Path, path));
        Assert.NotNull(Assert.Single(locator.Missing).Refusal);
    }

    [Fact]
    public void FindAccessory_VacWithoutItsX_SaysWhereItLooked()
    {
        Put(@"MMD\sub\a.vac", "名前\r\nb.x\r\n");
        var locator = new AssetLocator(Mmd, Pmm);

        Assert.Null(locator.FindAccessory(@"sub\a.vac"));

        var missing = Assert.Single(locator.Missing);
        Assert.Equal(("b.x", Path.Combine(Mmd, @"sub\b.x")), (missing.Written, missing.LookedAt[0]));
        var file = Put(@"MMD\sub\b.x");
        Assert.Equal(file, locator.FindAccessory(@"sub\a.vac")!.File);
    }
}
