using System.Numerics;
using FacetStage.Exchange;
using FacetStage.Formats;
using FacetStage.Scene;
using Folders = FacetStage.Motions.Folders;

namespace FacetStage.Tests;

/// <summary>The projects that MMD is to open at the end of stages 3 and 4.</summary>
public sealed class ExchangeTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>The plan asks for each of these at least once.</summary>
    [Fact]
    public void Dance_HasEachKindOfThing()
    {
        var made = Write("dance");
        var (miku, luka) = (made.Models.Single(m => m.File.Text.EndsWith("初音ミク.pmd", StringComparison.Ordinal)), made.Models.Single(m => m.File.Text.EndsWith("巡音ルカ.pmd", StringComparison.Ordinal)));
        Assert.True(miku.Bones.Count(keys => keys.Length > 1) > 5);
        Assert.True(miku.Morphs.Count(keys => keys.Length > 1) >= 2);
        Assert.True(miku.Bones.SelectMany(keys => keys).Select(key => string.Join(' ', key.Interpolation)).Distinct().Count() > 3);
        Assert.Contains(miku.Display, key => key.Ik.Contains(false));
        Assert.Equal([PmmBoneRef.None, new PmmBoneRef(miku.Number, miku.BoneNames.IndexOf("左手首")), PmmBoneRef.None], luka.Display.Select(key => key.Parents.FirstOrDefault(p => p.IsBone, PmmBoneRef.None)));
        Assert.True(made.Camera.Length > 3 && made.Camera.Any(key => key.Follow.IsBone));
        Assert.True(made.Light.Length > 1 && made.SelfShadow.Length > 1 && made.Gravity.Length > 1);
        Assert.Equal(2, made.Accessories.Length);
        Assert.Contains(made.Accessories, a => a.Keys.Length > 1 && a.Keys[0].Parent.IsBone);
    }

    /// <summary>The tool opens each again and compares; it says 1 when anything is not as it was.</summary>
    [Theory]
    [InlineData("vmd_ik")]
    [InlineData("vmd_across")]
    [InlineData("own_motion")]
    [InlineData("sample1")]
    [InlineData("ik_bones")]
    [InlineData("ray_changed")]
    public void Others_AreWrittenAndReadAgain(string name) => Assert.NotEmpty(Write(name).Models);

    /// <summary>To make one of them again must not take what is to be done with the others out of the list.</summary>
    [Fact]
    public void List_KeepsTheOthers()
    {
        Write("vmd_ik");
        var first = List();
        Write("vmd_across");
        var both = List();
        Assert.StartsWith(first, both);
        Assert.Contains("■ vmd_across.pmm\r\n中身: ", both);

        // Again: in its place, once, and the same.
        Write("vmd_ik");
        Assert.Equal(both, List());

        string List() => File.ReadAllText(Path.Combine(_folder.Path, Exchange.Program.ListFile));
    }

    /// <summary>Those of stage 4 hold what they are to show in MMD.</summary>
    [Fact]
    public void Backdrop_HasFilmPictureAndCapture()
    {
        NeedsParts();
        var (shown, hidden) = (Write("backdrop").Settings, Write("backdrop_hidden").Settings);
        Assert.Equal((true, true, 3), (shown.Film.IsShown, shown.Picture.IsShown, shown.ScreenCapture));
        Assert.EndsWith("grid30.avi", shown.Film.File.Text, StringComparison.Ordinal);
        Assert.EndsWith("grid_4x3.jpg", shown.Picture.File.Text, StringComparison.Ordinal);
        Assert.Equal((false, true, 1), (hidden.Film.IsShown, hidden.Picture.IsShown, hidden.ScreenCapture));
        Assert.Equal((-60, -40, 0.5f), (hidden.Picture.X, hidden.Picture.Y, hidden.Picture.Size));
    }

    [Fact]
    public void Effects_AreInTheListOrBesideTheModel()
    {
        NeedsParts();
        var settings = Write("effects").Settings;
        Assert.Equal((true, 3), (settings.Film.IsShown, settings.ScreenCapture));
        var main = Edit.EffectFiles.ReadList(Path.Combine(_folder.Path, "effects.emm")).Tabs[0].Entries;
        Assert.Contains(main, e => e is { Id: "Pmd2", Material: null, IsShown: true } && e.File!.EndsWith("yellow.fx", StringComparison.Ordinal));
        Assert.Contains(main, e => e is { Id: "Pmd2", Material: 0 } && e.File!.EndsWith("green.fx", StringComparison.Ordinal));
        Assert.Contains(main, e => e is { Id: "Pmd3", Material: null, IsShown: false });

        Assert.Single(Write("emd").Models);
        Assert.False(File.Exists(Path.Combine(_folder.Path, "emd.emm")));
        Assert.Equal(2, Edit.EffectFiles.ReadObject(Path.Combine(_folder.Path, "モデル", "box_emd.emd")).Tab.Entries.Length);
    }

    /// <summary>What was seen in stage 3 is told apart, but only where it was seen.</summary>
    [Fact]
    public void Differences_KnownOnes_AreOnlyThoseSeen()
    {
        var saved = Edit.ModelEdits.NewProject();
        Assert.NotNull(KnownDifferences.InProject("ik_bones", "モデル1 英語名", saved, saved));
        Assert.Null(KnownDifferences.InProject("backdrop", "モデル1 英語名", saved, saved));
        Assert.Null(KnownDifferences.InProject("ik_bones", "モデル1 名前", saved, saved));
        Assert.Null(KnownDifferences.InProject("backdrop", "設定 背景AVI", saved, saved));

        var floor = new EmmEntry("Acs1", null, EmmEffect.File, "a.fx", null);
        var (ours, hidden, other) = (List(floor), List(floor with { IsShown = false }), List(floor with { File = "b.fx" }));
        Assert.Empty(KnownDifferences.InEffects("alicia_ray", ours, ours));
        Assert.NotNull(Assert.Single(KnownDifferences.InEffects("alicia_ray", ours, hidden)).Reason);
        Assert.Null(Assert.Single(KnownDifferences.InEffects("effects", ours, hidden)).Reason);
        Assert.Null(Assert.Single(KnownDifferences.InEffects("alicia_ray", ours, other)).Reason);
        Assert.Null(Assert.Single(KnownDifferences.InEffects("ray_changed", ours, hidden)).Reason);

        // MME filled in twenty lines, and no others are taken for them.
        var (leek, model) = (new EmmEntry("Acs1", null, EmmEffect.None, null, false), new EmmEntry("Pmd3", null, EmmEffect.File, @"ray-mmd\shadow\PSSM1.fx", null));
        Assert.All(KnownDifferences.InEffects("ray_changed", List(), List(leek, model)), found => Assert.NotNull(found.Reason));
        Assert.All(KnownDifferences.InEffects("effects", List(), List(leek, model)), found => Assert.Null(found.Reason));
        foreach (var line in new[] { ours.Tabs[1].Entries[0], leek with { IsShown = null }, leek with { Id = "Acs2" }, leek with { Material = 0 }, model with { File = @"ray-mmd\shadow\PSSM2.fx" }, model with { IsShown = false } })
        {
            Assert.Null(Assert.Single(KnownDifferences.InEffects("ray_changed", List(), List(line))).Reason);
        }

        static EmmData List(params EmmEntry[] entries) => new()
        {
            Version = 3, Objects = [new EmmObject("Acs1", true, 1, "a.x")], Warnings = [],
            Tabs = [new EmmTab(EmmTab.MainName, "", new EmmEntry(EmmTab.DefaultId, null, EmmEffect.None, null, null), []), new EmmTab("PSSM1", "Acs1", null, [.. entries])],
        };
    }

    /// <summary>MMD takes these three from the keys when it opens a project; any other value is a new difference. The names are those that the comparison gives.</summary>
    [Fact]
    public void Differences_ValuesOfNow_AreKnownOnlyAsTheKeysSay()
    {
        var start = Edit.ModelEdits.NewProject();
        var ours = start with
        {
            LightNow = new PmmLightNow(new Vector3(0.1f), new Vector3(0, -1, 0)),
            Settings = start.Settings with { SelfShadowDistance = 0.02f },
        };
        var found = PmmCompare.WithValues(ours, start);
        Assert.Equal(["照明 今の値 色", "照明 今の値 向き", "設定 セルフシャドウの距離"], found.Select(d => d.Place));
        Assert.Equal("設定 セルフシャドウの距離: 0.02 → 0.01125", found[2].ToString());
        Assert.All(found, d => Assert.NotNull(KnownDifferences.InProject("backdrop", d.Place, ours, start)));

        // The other way round MMD would have written what no key says.
        Assert.All(PmmCompare.WithValues(start, ours), d => Assert.Null(KnownDifferences.InProject("backdrop", d.Place, start, ours)));
    }

    /// <summary>Without a picture MMD writes 0, or what is left of the project before. Nothing else is taken for that.</summary>
    [Fact]
    public void Differences_PlaceOfNoPicture_IsKnownOnlyWithoutAFile()
    {
        var start = Edit.ModelEdits.NewProject();
        PmmBackground none = new("", 0, 0, 2, false), file = new("a.png", 0, 0, 2, false);
        AssertKnown(true, none, none with { Size = 0 });
        AssertKnown(true, none, new("", -60, -40, 0.5f, false));
        AssertKnown(false, file, file with { X = 1 });
        AssertKnown(false, file, none with { Size = 0 });
        AssertKnown(false, none, file with { X = 1 });
        AssertKnown(false, none, none with { IsShown = true });
        AssertKnown(false, none, none with { Size = 0 }, isFilm: true);

        void AssertKnown(bool isKnown, PmmBackground mine, PmmBackground theirs, bool isFilm = false)
        {
            var (ours, saved) = (With(mine), With(theirs));
            var found = Assert.Single(PmmCompare.WithValues(ours, saved));
            Assert.Equal(isFilm ? "設定 背景AVI" : "設定 背景画像", found.Place);
            Assert.Equal(isKnown, KnownDifferences.InProject("effects", found.Place, ours, saved) is not null);

            PmmDocument With(PmmBackground background) => start with { Settings = isFilm ? start.Settings with { Film = background } : start.Settings with { Picture = background } };
        }
    }

    /// <summary>As the recordings of MMD have it, whose lights and ranges were not registered when the project was saved.</summary>
    [Theory]
    [InlineData("control_stage")]
    [InlineData("light_shadow_gravity")]
    public void Differences_ValuesOfNow_AreThoseThatMmdWrote(string recording)
    {
        var folder = TestData.Find(AppContext.BaseDirectory).Edit is { } edit ? Path.Combine(edit, recording) : null;
        Assert.SkipUnless(File.Exists(Path.Combine(folder ?? "", "after.pmm")), $"MMDの記録 {recording} がありません。");
        var (before, after) = (Read("before"), Read("after"));
        string[] places = ["照明 今の値 色", "照明 今の値 向き", "設定 セルフシャドウの距離"];
        Assert.Equal(places, PmmCompare.Differences(before, after).Intersect(places));
        Assert.All(places, place => Assert.NotNull(KnownDifferences.InProject("backdrop", place, before, after)));

        PmmDocument Read(string name)
        {
            using var stream = File.OpenRead(Path.Combine(folder!, name + ".pmm"));
            return PmmReader.Read(stream, _ => null);
        }
    }

    /// <summary>That MMD assigned nothing must not look as if all was well.</summary>
    [Fact]
    public void Emd_WhatMmdDidNotTakeOver_IsADifference()
    {
        NeedsParts();
        var own = OwnFiles.Of(Write("emd"));
        var (model, file) = Assert.Single(own);
        var (mmd, name) = (Directory.CreateDirectory(Path.Combine(_folder.Path, "MMD")).FullName, Path.GetFileName(file));
        var lines = Edit.EffectFiles.ReadObject(file).Tab.Entries;

        Assert.Equal(2, OwnFiles.Differences(own, null, mmd).Count);
        File.Copy(file, Path.Combine(mmd, name));
        Assert.Empty(OwnFiles.Differences(own, List(model, [.. lines]), mmd));
        Assert.Equal(2, OwnFiles.Differences(own, List(model), mmd).Count);
        Assert.Equal(2, OwnFiles.Differences(own, List("other.pmd", [.. lines]), mmd).Count);
        Assert.Equal(2, OwnFiles.Differences(own, List(model, [lines[0], lines[1] with { Material = 1 }]), mmd).Count);

        // MME writes a file that lies near from where the .emd is.
        var near = File.ReadAllText(file, Cp932()).Replace(Path.GetDirectoryName(Path.GetDirectoryName(PartOf(lines[0])))!, Path.GetRelativePath(mmd, Path.GetDirectoryName(Path.GetDirectoryName(PartOf(lines[0])))!), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Obj = " + PartOf(lines[0]), near);
        File.WriteAllText(Path.Combine(mmd, name), near, Cp932());
        Assert.Empty(OwnFiles.Differences(own, List(model, [.. lines]), mmd));
        File.WriteAllText(Path.Combine(mmd, name), near.Replace("show = true", "show = false", StringComparison.Ordinal), Cp932());
        Assert.Equal(2, OwnFiles.Differences(own, List(model, [.. lines]), mmd).Count);

        static string PartOf(EmmEntry line) => line.File!;

        static System.Text.Encoding Cp932() => System.Text.CodePagesEncodingProvider.Instance.GetEncoding(932)!;

        static EmmData List(string model, params EmmEntry[] entries) => new()
        {
            Version = 3, Objects = [new EmmObject("Pmd1", false, 1, model)], Warnings = [],
            Tabs = [new EmmTab(EmmTab.MainName, "", new EmmEntry(EmmTab.DefaultId, null, EmmEffect.None, null, null), [.. entries.Select(e => e with { Id = "Pmd1" })])],
        };
    }

    private static void NeedsParts() => Assert.SkipUnless(TestData.Find(AppContext.BaseDirectory) is { Output: { } output } && File.Exists(Path.Combine(output, "部品", "grid30.avi"))
        && File.Exists(Path.Combine(output, "assign", "after.pmm")), "testdata.json に output がないか、部品がありません。");

    private PmmDocument Write(string name)
    {
        PmmFiles.UserFile(@"Model\初音ミク.pmd");
        Assert.SkipUnless(TestData.Find(AppContext.BaseDirectory) is { Check: { } check, Ia: not null, Motion: not null } && Directory.Exists(Path.Combine(check, Folders.WorkName)), "testdata.json に check、ia、motion がありません。");
        Assert.Equal(0, Exchange.Program.Write(_folder.Path, [name]));
        using var stream = File.OpenRead(Path.Combine(_folder.Path, name + ".pmm"));
        return PmmReader.Read(stream, _ => null);
    }

    /// <summary>The .emd is saved by a step of its own, which is easily forgotten after the project was made anew.</summary>
    [Fact]
    public void SavedBefore_IsToldOfEachFile()
    {
        using var folder = new TempFolder();
        var (ours, own, saved) = (Path.Combine(folder.Path, "emd.pmm"), Path.Combine(folder.Path, "box.emd"), Path.Combine(folder.Path, "MMD", "emd.pmm"));
        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
        var now = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        List<(string, string)> models = [(Path.ChangeExtension(own, ".pmd"), own)];
        Make(ours, 0);
        Make(own, 0);
        Make(saved, 1);
        Make(Path.ChangeExtension(saved, ".emm"), 1);
        Make(Path.Combine(folder.Path, "MMD", "box.emd"), 1);
        Assert.Empty(OwnFiles.TooOld(ours, saved, models));

        Make(Path.Combine(folder.Path, "MMD", "box.emd"), -1);
        Assert.StartsWith("MMDの box.emd（", Assert.Single(OwnFiles.TooOld(ours, saved, models)));
        Make(Path.ChangeExtension(saved, ".emm"), -1);
        Assert.Equal(2, OwnFiles.TooOld(ours, saved, models).Count);

        void Make(string file, int hours)
        {
            File.WriteAllText(file, "");
            File.SetLastWriteTimeUtc(file, now.AddHours(hours));
        }
    }
}
