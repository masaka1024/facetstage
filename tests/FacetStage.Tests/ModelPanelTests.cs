using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>
/// What a project says of a model from the model's own file: how many display frames the timeline has, the English name, what can hang on another model. MMD ends with an access violation when it opens a
/// project that says the first of these twice and not the same, so all of it is held against what MMD 9.32 itself wrote.
/// </summary>
public sealed class ModelPanelTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static string Root => Path.GetFullPath(Path.Combine(PmmFiles.Recording, ".."));

    private static string MoreFile(params string[] path) => EditRecordings.MoreFile(Path.Combine(path));

    /// <summary>Of a model whose file says nothing more than what can be found in the project itself.</summary>
    private static ModelData? AnyModel(string written) => File.Exists(written) ? ModelLoader.Load(written) : PmmFiles.Model(written);

    private static byte[] Written(PmmDocument document)
    {
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return stream.ToArray();
    }

    /// <summary>Old memory behind a text of fixed size is the proof that MMD wrote the file: all others write zeros there.</summary>
    private static bool IsFromMmd(byte[] file, PmmDocument document) => Written(document) is var ours && ours.Length == file.Length && !ours.AsSpan().SequenceEqual(file);

    /// <summary>Where the number of display frames stands that comes before the names, for each model. The other one comes behind them.</summary>
    private static int[] FirstCounts(byte[] file, PmmDocument document)
    {
        var (at, places) = (0, new List<int>());
        ReadOnlySpan<byte> bytes = file;
        foreach (var model in document.Models)
        {
            at += bytes[at..].IndexOf((byte[])[.. FacetStage.Motions.PmmWriter.Bytes(model.File), 0]) + 256;
            places.Add(at);
        }

        return [.. places];
    }

    /// <summary>Each model file in each project that MMD wrote on this PC. "samples" stand apart: what an old project said of its frames MMD keeps.</summary>
    [Fact]
    public void NewModel_IsWrittenAsByMmd()
    {
        var (files, seen) = (0, new Dictionary<string, ModelData>());
        var names = new HashSet<string>();
        foreach (var path in Directory.EnumerateFiles(Root, "*.pmm", SearchOption.AllDirectories).Where(f => !f.Contains(@"\samples\", StringComparison.Ordinal)))
        {
            var file = File.ReadAllBytes(path);
            if (file.AsSpan(0, 24).EndsWith("0001"u8))
            {
                continue;
            }

            var document = PmmReader.Read(new MemoryStream(file), written => seen.TryGetValue(written, out var known) ? known : AnyModel(written) is { } model ? seen[written] = model : null);
            // Without the models nothing is mended, which would make another file of it.
            if (!IsFromMmd(file, PmmReader.Read(new MemoryStream(file), _ => null)))
            {
                continue;
            }

            files++;
            Assert.DoesNotContain(document.Warnings.Concat(document.Notes), w => w.Contains("表示枠の数", StringComparison.Ordinal));
            Assert.Equal(document.Models.Select(m => m.Panel.OpenFrames.Length), FirstCounts(file, document).Select(at => (int)file[at]));
            foreach (var model in document.Models.Where(m => m.Data is not null))
            {
                names.Add(model.File);
                var made = ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", model.Data!).Models[0];
                var where = $"{path} {model.File}";
                Assert.Equal((where, model.Panel.OpenFrames.Length, model.NameEnglish.Text), (where, made.Panel.OpenFrames.Length, made.NameEnglish.Text));
                Assert.Equal(model.Panel.OpenFrames.Length, made.Panel.FrameRows);
                Assert.True(model.ParentableBones.SequenceEqual(made.ParentableBones), $"{where}: {string.Join(',', model.ParentableBones)} / {string.Join(',', made.ParentableBones)}");
                Assert.Equal(model.IkBones, made.IkBones);
            }
        }

        Assert.SkipUnless(files > 150 && names.Count > 15, $"MMDで保存したPMMが {files} 個、モデルが {names.Count} 個しかありません。");
    }

    /// <summary>Small models made for the question, which MMD 9.32 opened and saved: with and without a morph and with one that no display frame has; and bones of each kind.</summary>
    [Theory]
    [InlineData("saved", "nomorph", 4, 0, 2, 5, 9, 10)]
    [InlineData("saved", "withmorph", 5, 0, 2, 5, 9, 10)]
    [InlineData("saved", "emptyexpr", 4, 0, 2, 5, 9, 10)]
    [InlineData("saved2", "iks", 5, 0, 1, 2, 3, 5, 8, 9, 10)]
    public void SmallPmx_IsWrittenAsByMmd(string project, string name, int marks, params int[] parentable)
    {
        var data = ModelLoader.Load(MoreFile("pmx_rules", name + ".pmx"));
        var mmd = PmmReader.Read(new MemoryStream(File.ReadAllBytes(MoreFile("pmx_rules", project + ".pmm"))), _ => null).Models.Single(m => m.Name.Text == name);
        var ours = ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", data).Models[0];

        Assert.Equal((marks, "Null_00"), (mmd.Panel.OpenFrames.Length, mmd.NameEnglish.Text));
        Assert.Equal((marks, "Null_00"), (ours.Panel.OpenFrames.Length, ours.NameEnglish.Text));
        Assert.Equal([-1, .. parentable], mmd.ParentableBones);
        Assert.Equal([-1, .. parentable], ours.ParentableBones);
    }

    /// <summary>A model of others with a bone that can be moved but is hidden: no parent.</summary>
    [Fact]
    public void HiddenBone_IsNoParent_AsInMmd()
    {
        var mmd = Assert.Single(PmmReader.Read(new MemoryStream(File.ReadAllBytes(MoreFile("exchange", "v4x_hair.pmm"))), _ => null).Models);
        Assert.SkipUnless(File.Exists(mmd.File), $"{Path.GetFileName(mmd.File)} がありません。");
        var ours = ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", ModelLoader.Load(mmd.File)).Models[0];

        Assert.Equal(22, mmd.ParentableBones.Length);
        Assert.Equal(mmd.ParentableBones, ours.ParentableBones);
        Assert.Equal(mmd.Panel.OpenFrames.Length, ours.Panel.OpenFrames.Length);
    }

    /// <summary>MMD opens the samples and saves them; so does the tool for the exchange, with FacetStage's own opening and saving. The two are the same, but for what is said here.</summary>
    [Theory]
    [InlineData("sample1")]
    [InlineData("sample2", "画面 タイムラインの幅")] // The old file has 435, and MMD made 250 of it beside a picture of 512; why is not known. It keeps such a number in a new file.
    [InlineData("sample3")]
    public void Samples_AreSavedAsByMmd(string name, params string[] differs)
    {
        TestPaths.Require("ia:");
        var mmd = File.ReadAllBytes(MoreFile("samples", name + ".pmm"));
        Assert.Equal(0, Exchange.Program.Write(_folder.Path, [name]));
        var ours = File.ReadAllBytes(Path.Combine(_folder.Path, name + ".pmm"));

        var (theirs, saved) = (PmmFiles.Read(mmd), PmmFiles.Read(ours));
        Assert.Equal(theirs.Models.Select(m => FileName(m.File)).Concat(theirs.Accessories.Select(a => FileName(a.File))), saved.Models.Select(m => FileName(m.File)).Concat(saved.Accessories.Select(a => FileName(a.File))));
        Assert.Equal(differs, PmmCompare.Differences(theirs, saved).Where(d => !d.EndsWith(" 場所", StringComparison.Ordinal)));
        Assert.Equal(theirs.Models.Select(m => m.NameEnglish.Text), saved.Models.Select(m => m.NameEnglish.Text));
        Assert.Contains("Dummy Bone", saved.Models.Select(m => m.NameEnglish.Text));

        // In the files themselves: the reader mends what does not fit.
        var counts = FirstCounts(mmd, theirs).Select(at => mmd[at]).ToArray();
        Assert.Equal(3, counts[0]);
        Assert.Equal(counts, FirstCounts(ours, saved).Select(at => ours[at]));
        Assert.Equal(saved.Models.Select(m => (byte)m.Panel.OpenFrames.Length), counts);

        static string FileName(Cp932Text file) => file.Text[(file.Text.LastIndexOf('\\') + 1)..];
    }

    /// <summary>As FacetStage saved the samples before it was known: 4 before the names and 3 behind them.</summary>
    [Fact]
    public void FrameCounts_ThatDiffer_AreMended()
    {
        var file = File.ReadAllBytes(MoreFile("samples", "sample1.pmm"));
        var right = PmmFiles.Read(file);
        Assert.Empty(right.Warnings);
        foreach (var at in FirstCounts(file, right).Take(2))
        {
            file[at] = 4;
        }

        var opened = PmmFiles.Read(file);

        Assert.Equal(2, opened.Warnings.Length);
        Assert.All(opened.Warnings, w => Assert.Contains("表示枠", w));
        Assert.Empty(opened.Losses);
        Assert.Empty(PmmCompare.Differences(right, opened));
        Assert.Equal(Written(right), Written(opened));
    }

    /// <summary>A model without expressions, as the tool of stage 2 and an earlier FacetStage wrote it: 4 in both places. MMD opens it, and saves 3.</summary>
    [Theory]
    [InlineData("ik_bones")]
    [InlineData("look_materials")]
    public void FrameCounts_WithTheExpressionsThatAreNone_AreMendedAsByMmd(string name)
    {
        var mmd = PmmFiles.Read(File.ReadAllBytes(MoreFile("exchange", name + ".pmm")), AnyModel).Models;
        var before = File.ReadAllBytes(Path.Combine(TestPaths.Require("check:作品"), name + ".pmm"));

        var opened = PmmFiles.Read(before, AnyModel);

        // Mended, and said. When the numbers differ, too, what is said is the one that is written.
        Assert.Contains("4 が 3 に", Assert.Single(opened.Notes, w => w.Contains("表示枠", StringComparison.Ordinal)));
        var other = (byte[])before.Clone();
        other[FirstCounts(before, opened)[mmd.Select((m, i) => (m, i)).Single(m => m.m.Data?.Morphs.Length == 0).i]] = 3;
        Assert.Contains("3 に", Assert.Single(PmmFiles.Read(other, AnyModel).Warnings, w => w.Contains("表示枠", StringComparison.Ordinal)));

        var place = mmd.Select((m, i) => (m, i)).Single(m => m.m.Data?.Morphs.Length == 0).i;
        Assert.Equal(4, before[FirstCounts(before, opened)[place]]);
        Assert.Equal((3, 3), (opened.Models[place].Panel.FrameRows, mmd[place].Panel.FrameRows));
        Assert.Equal(mmd[place].Panel.OpenFrames, opened.Models[place].Panel.OpenFrames);
        var written = Written(opened);
        Assert.Equal(3, written[FirstCounts(written, opened)[place]]);
    }

    /// <summary>The third mark of ダミーボーン is that of its bones, as it has no expressions; in the samples it is open.</summary>
    [Fact]
    public void Timeline_OfAModelWithoutExpressions()
    {
        var document = PmmFiles.Read(File.ReadAllBytes(MoreFile("samples", "sample1.pmm")));
        document = document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } };
        var rows = TimelineRows.Of(document);

        Assert.DoesNotContain(rows, r => r.Name == "表情");
        var group = rows.First(r => r.IsGroup);
        Assert.Equal((2, true, "ﾎﾞｰﾝ02～"), (group.Group, group.IsOpen, group.Name));
        var (closed, marks) = TimelineRows.SetOpen(document, TimelineMarks.None, group.Group, false);
        Assert.Equal([false, false, false], closed.Models[0].Panel.OpenFrames);
        Assert.Same(TimelineMarks.None, marks);

        // An old project, or an earlier FacetStage, can have a mark for the expressions all the same. Then that of the bones is one further.
        rows = TimelineRows.Of(WithModel(document, 0, m => m with { Panel = m.Panel with { OpenFrames = [false, false, false, true] } }));
        Assert.DoesNotContain(rows, r => r.Name == "表情");
        group = rows.First(r => r.IsGroup);
        Assert.Equal((3, true, "ﾎﾞｰﾝ02～"), (group.Group, group.IsOpen, group.Name));

        // The same when nobody has the model file: there is no mark of expressions.
        rows = TimelineRows.Of(WithModel(document, 0, m => m with { Data = null }));
        Assert.DoesNotContain(rows, r => r.Name == TimelineTexts.Morphs);
    }

    /// <summary>MMD leaves out the links and the target of an IK (model_add) and a bone that turns about one axis only (look_edge); the same for a project of 0001, which does not say it.</summary>
    [Fact]
    public void OldProject_TakesParentsFromTheModelAsByMmd()
    {
        var file = File.ReadAllBytes(PmmFiles.UserFile("サンプル（きしめん).pmm"));
        var usual = PmmFiles.Read(file).Models[^1];
        var free = usual.ParentableBones.Where(b => b > 0 && usual.Data!.Bones[b].Ik is null).Take(2).ToArray();
        var changed = PmmReader.Read(new MemoryStream(file), written =>
        {
            // One of its own: the others are shared.
            var name = usual.File.Text[(usual.File.Text.LastIndexOf('\\') + 1)..];
            if (!written.EndsWith(name, StringComparison.Ordinal))
            {
                return PmmFiles.Model(written);
            }

            var model = ModelLoader.Load(PmmFiles.UserFile($@"Model\{name}"));
            model.Bones[free[0]].Flags |= BoneFlags.FixedAxis;
            var ik = model.Bones[model.IkOrder[0]].Ik!;
            ik.Links = [.. ik.Links, new IkLink(free[1], false, default, default)];
            return model;
        }).Models[^1];

        Assert.Equal(usual.ParentableBones.Except(free), changed.ParentableBones);
        Assert.Equal(changed.ParentableBones, ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmd", changed.Data!).Models[0].ParentableBones);
    }
}
