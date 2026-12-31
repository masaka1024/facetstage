using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using FacetStage.Viewer;
using Image = FacetStage.Formats.Image;
using PmmWriter = FacetStage.Formats.PmmWriter;

namespace FacetStage.Tests;

/// <summary>The changes of models themselves beside a project: what they do to it, how they come back, and how they get into a file of their own without any other file being lost.</summary>
public sealed class ModelDraftTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>初音ミク of MMD in a folder of the test, with one picture more than it uses.</summary>
    internal static string Miku(TempFolder folder)
    {
        var from = PmmFiles.UserFile(@"Model\初音ミク.pmd");
        foreach (var picture in Directory.GetFiles(Path.GetDirectoryName(from)!).Where(f => ModelLoader.Load(from).Textures.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)))
        {
            folder.Write($@"モデル\{Path.GetFileName(picture)}", File.ReadAllBytes(picture));
        }

        folder.Write(@"モデル\own.bmp", Toon(0, 0, 255));
        return folder.Write(@"モデル\ミク.pmd", File.ReadAllBytes(from));
    }

    /// <summary>A picture of one colour.</summary>
    internal static byte[] Toon(byte red, byte green, byte blue)
    {
        const int side = 32;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("BM"u8);
        w.Write(54 + (side * side * 3));
        w.Write(0);
        w.Write(54);
        w.Write(40);
        w.Write(side);
        w.Write(side);
        w.Write((short)1);
        w.Write((short)24);
        w.Write(0);
        w.Write(side * side * 3);
        w.Write(0L);
        w.Write(0L);
        for (var i = 0; i < side * side; i++)
        {
            w.Write([blue, green, red]);
        }

        w.Flush();
        return stream.ToArray();
    }

    internal static ProjectContent Project(string file) => new(ModelEdits.AddModel(ModelEdits.NewProject(), file, ModelLoader.Load(file)), null);

    internal static EnglishNames Named(ProjectContent content, string name) => EnglishNames.Of(content.Document.Models[0].Data!) with { Model = name };

    private static ImmutableArray<string> ToonsWith(ProjectContent content, int index, string name) => ModelToons.Of(content.Document.Models[0].Data!).SetItem(index, name);

    private static string[] Files(TempFolder folder) => [.. Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    private static Dictionary<string, string> Contents(TempFolder folder) => Files(folder).ToDictionary(f => f, f => Convert.ToHexString(File.ReadAllBytes(f)));

    /// <summary>One step each, and taken back all is as before, to the object. The project itself counts as unchanged, and its file says nothing of it.</summary>
    [Fact]
    public void Draft_UndoIsExact()
    {
        var session = new EditSession(Project(Miku(_folder)));
        var (before, file) = (session.Content, Pmm(session.Document));
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, Named(content, "Miku 2")));
        var named = session.Content;
        Assert.Equal(("Miku 2", 0, false), (session.Document.Models[0].Data!.NameEnglish, session.UnsavedModels.Single(), session.IsChanged));
        Assert.Equal(file, Pmm(session.Document));
        session.Do("toons", content => ModelDraftEdits.SetToons(content, 0, ToonsWith(content, 0, "own.bmp")));
        var all = session.Content;
        var data = session.Document.Models[0].Data!;
        Assert.Equal(("Miku 2", "own.bmp"), (data.NameEnglish, ModelToons.Of(data)[0]));
        Assert.Same(before.Document.Models[0].Data, data.Original);
        Assert.Same(before.Document.Models[0].Data!.Vertices, data.Vertices);

        session.Undo();
        Assert.Same(named, session.Content);
        session.Undo();
        Assert.Same(before, session.Content);
        Assert.Equal((0, false), (session.UnsavedModels.Length, session.IsChanged));
        session.Redo();
        session.Redo();
        Assert.Same(all, session.Content);

        // What is as in the file is no change, however it came there.
        session.Do("back", content => ModelDraftEdits.SetNames(content, 0, EnglishNames.Of(content.Document.Models[0].Data!.Original)));
        session.Do("back", content => ModelDraftEdits.SetToons(content, 0, ModelToons.Of(content.Document.Models[0].Data!.Original)));
        Assert.True(session.Content.Drafts.IsEmpty);
        Assert.Same(before.Document.Models[0].Data, session.Document.Models[0].Data);
    }

    /// <summary>They go with their model and come back with it. The next one can get its number, but not them. Other edits leave them alone.</summary>
    [Fact]
    public void Draft_GoesWithItsModel()
    {
        var file = Miku(_folder);
        var session = new EditSession(Project(file));
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, Named(content, "Miku 2")));
        session.Do("another", content => ModelEdits.Do(content, d => ModelEdits.AddModel(d, file, ModelLoader.Load(file))));
        session.GoTo(5);
        session.WorkOn(1);
        Assert.Equal([0], session.UnsavedModels);
        session.Do("remove", content => ModelEdits.Do(content, d => ModelEdits.RemoveModel(d, 0)));
        Assert.True(session.Content.Drafts.IsEmpty);
        session.Do("a new one", content => ModelEdits.Do(content, d => ModelEdits.AddModel(d, file, ModelLoader.Load(file))));
        Assert.Empty(session.UnsavedModels);
        session.Undo();
        session.Undo();
        Assert.Equal([0], session.UnsavedModels);

        // Saved, nobody is asked. What undo brings then is no longer what the file has, and the same again is.
        session.MarkModelSaved(session.Document.Models[0], ModelDraftEdits.Of(session.Content, 0), @"C:\a.pmd", path => path == @"C:\a.pmd");
        Assert.Empty(session.UnsavedModels);
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, Named(content, "Miku 3")));
        Assert.Equal([0], session.UnsavedModels);
        session.Undo();
        Assert.Empty(session.UnsavedModels);
    }

    /// <summary>Said before anything is taken over, with the name and how much there is room for. What the file has already can stay.</summary>
    [Fact]
    public void Names_TooLong_AreRefused()
    {
        var session = new EditSession(Project(Miku(_folder)));
        var before = session.Content;
        var names = EnglishNames.Of(before.Document.Models[0].Data!);
        foreach (var (wrong, what, room) in new[]
        {
            (names with { Model = new string('a', 20) }, "モデル名", 19), (names with { Comment = new string('a', 256) }, "モデル情報", 255), (names with { Bones = names.Bones.SetItem(3, "あいうえおかきくけこ") }, "ボーン「", 19),
            (names with { Morphs = names.Morphs.SetItem(2, new string('a', 20)) }, "表情「", 19), (names with { Frames = names.Frames.SetItem(0, new string('a', 50)) }, "区分「", 49),
        })
        {
            var refused = Assert.Throws<EditException>(() => session.Do("names", content => ModelDraftEdits.SetNames(content, 0, wrong)));
            Assert.Contains(what, refused.Message);
            Assert.Contains($"半角で{room}文字", refused.Message);
            Assert.Same(before, session.Content);
        }

        Assert.Throws<EditException>(() => session.Do("names", content => ModelDraftEdits.SetNames(content, 0, names with { Model = "né" })));
        Assert.Throws<EditException>(() => session.Do("names", content => ModelDraftEdits.SetNames(content, 0, names with { Bones = [] })));
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, names with { Model = new string('a', 19) }));
        Assert.Equal(new string('a', 19), session.Document.Models[0].Data!.NameEnglish);
    }

    /// <summary>Only a picture right beside the model: whoever gets the model has to have it too.</summary>
    [Fact]
    public void Toon_InOtherFolder_IsRefused()
    {
        var file = Miku(_folder);
        var elsewhere = _folder.Write(@"別\far.bmp", Toon(0, 0, 0));
        _folder.Write(@"モデル\中\in.bmp", Toon(0, 0, 0));
        _folder.Write(@"モデル\text.txt", "a"u8.ToArray());
        _folder.Write($@"モデル\{new string('a', 96)}.bmp", Toon(0, 0, 0));
        var session = new EditSession(Project(file));
        var before = session.Content;
        foreach (var name in new[] { elsewhere, @"..\別\far.bmp", "far.bmp", @"中\in.bmp", "中/in.bmp", "text.txt", "", new string('a', 96) + ".bmp" })
        {
            Assert.Throws<EditException>(() => session.Do("toon", content => ModelDraftEdits.SetToons(content, 0, ToonsWith(content, 0, name))));
            Assert.Same(before, session.Content);
        }

        session.Do("toon", content => ModelDraftEdits.SetToons(content, 0, ToonsWith(content, 0, "own.bmp")));
        session.Do("toon", content => ModelDraftEdits.SetToons(content, 0, ToonsWith(content, 1, "toon05.bmp")));
        Assert.Equal(["own.bmp", "toon05.bmp"], ModelToons.Of(session.Document.Models[0].Data!).Take(2));
        Assert.Contains("own.bmp", ModelToons.PicturesBeside(session.Document.Models[0].Data!));
        Assert.DoesNotContain("text.txt", ModelToons.PicturesBeside(session.Document.Models[0].Data!));
    }

    /// <summary>What is saved is what was seen, the file from which it came stays, and the project can go on with either.</summary>
    [Fact]
    public void Save_IsWhatWasSeen()
    {
        var file = Miku(_folder);
        var before = Contents(_folder);
        var session = Changed(file);
        var data = session.Document.Models[0].Data!;
        Assert.Equal("ミク_ex.pmd", ModelSaver.ProposedName(data));
        var target = Path.Combine(_folder.Path, @"モデル\ミク_ex.pmd");
        ModelSaver.Save(data, ModelDraftEdits.Of(session.Content, 0), target, [], _ => null, mayReplace: true);
        Assert.Equal("ミク_ex2.pmd", ModelSaver.ProposedName(data));

        // The one that is worked on can be such a one itself.
        foreach (var (name, next) in new[] { ("ミク_ex", "ミク_ex2"), ("ミク_ex2", "ミク_ex3"), ("ミク_ex9", "ミク_ex10"), ("ミク_EX", "ミク_ex2"), ("ミク_ex_ex", "ミク_ex2"), ("_ex", "_ex_ex"), ("ミク_ex2026夏", "ミク_ex2026夏_ex"), ("ミク_ex0", "ミク_ex0_ex") })
        {
            Assert.Equal(next + ".pmd", ModelSaver.ProposedName(ModelLoader.Load(_folder.Write($@"名前\{name}.pmd", File.ReadAllBytes(file)))));
            Directory.Delete(Path.Combine(_folder.Path, "名前"), true);
        }

        _ = ModelLoader.Load(_folder.Write(@"名前\ミク_ex3.pmd", File.ReadAllBytes(file)));
        Assert.Equal("ミク_ex4.pmd", ModelSaver.ProposedName(ModelLoader.Load(_folder.Write(@"名前\ミク_ex2.pmd", File.ReadAllBytes(file)))));
        Directory.Delete(Path.Combine(_folder.Path, "名前"), true);
        var again = ModelLoader.Load(target);
        Assert.Equal((EnglishNames.Of(data), "own.bmp"), (EnglishNames.Of(again), ModelToons.Of(again)[0]));
        Assert.All(before, f => Assert.Equal(f.Value, Convert.ToHexString(File.ReadAllBytes(f.Key))));
        Assert.Equal(before.Count + 1, Files(_folder).Length);

        // Without changes it is the same file.
        var same = Path.Combine(_folder.Path, @"モデル\同じ.pmd");
        ModelSaver.Save(data, ModelDraft.Empty, same, [], _ => null, mayReplace: true);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(same));

        // Keys, looks and the number stay; undone the old file and the changes are there again.
        var old = session.Document.Models[0];
        var content = session.Content;
        session.Do("use", now => ModelDraftEdits.Use(now, 0, target, again));
        Assert.Equal(old with { File = target, Data = again, NameEnglish = "Miku 2" }, session.Document.Models[0]);
        Assert.Equal((true, true), (session.Content.Drafts.IsEmpty, session.IsChanged));
        session.Undo();
        Assert.Same(content, session.Content);
        Assert.Throws<EditException>(() => session.Do("use", now => ModelDraftEdits.Use(now, 0, target, PmmFiles.Doll)));
        Assert.Throws<EditException>(() => session.Do("use", now => ModelDraftEdits.Use(now, 0, @"C:\né.pmd", again)));
        Assert.Same(content, session.Content);
    }

    /// <summary>Which effects are drawn does not depend on where a model lies: what the old one had from the files beside it is written down, and what lies beside the new one does not come in.</summary>
    [Fact]
    public void Use_KeepsTheEffects()
    {
        var file = Miku(_folder);
        var target = Path.Combine(_folder.Path, @"モデル\ミク_ex.pmd");
        ModelSaver.Save(ModelLoader.Load(file), ModelDraft.Empty, target, [], _ => null, mayReplace: true);
        var content = Project(file);
        var id = EffectEdits.IdOf(content.Document, new ProjectObject(false, 0));
        var beside = new AutomaticEffects([new EmmObject(id, false, 1, file)], [new EmmTab(EmmTab.MainName, "", null, [new EmmEntry(id, null, EmmEffect.File, @"C:\a.fx", null)])], null);
        var after = ModelDraftEdits.Use(content, 0, target, ModelLoader.Load(target), beside);
        Assert.Equal((target, @"C:\a.fx"), (after.Effects!.Objects.Single().File, after.Effects.Tabs[0].Find(id)!.File));

        var nothing = beside with { Tabs = [new EmmTab(EmmTab.MainName, "", null, [])] };
        Assert.Null(ModelDraftEdits.Use(content, 0, target, ModelLoader.Load(target), nothing).Effects);
        Assert.Equal(EmmEffect.None, ModelDraftEdits.Use(content, 0, target, ModelLoader.Load(target), nothing, hasEffectsBeside: true).Effects!.Tabs[0].Find(id)!.Effect);
    }

    /// <summary>However the way to the file is written, and also when it became one of the project's only at the last moment.</summary>
    [Fact]
    public void Save_OverUsedModel_IsRefused()
    {
        var file = Miku(_folder);
        var session = Changed(file);
        var (data, draft, before) = (session.Document.Models[0].Data!, ModelDraftEdits.Of(session.Content, 0), Contents(_folder));
        var other = _folder.Write(@"モデル\使用中.pmd", File.ReadAllBytes(file));
        before = Contents(_folder);
        Func<string, string?> refusal = path => OutputFiles.FindSame(path, [file, other]) is not null ? DraftTexts.IsUsed(path) : null;
        foreach (var path in new[] { file, file.ToUpperInvariant(), Path.Combine(_folder.Path, @"モデル\..\モデル\.\ミク.pmd"), other, other.ToUpperInvariant(), @"\\?\" + other, file.Replace('\\', '/') })
        {
            Assert.Contains("使っているファイル", Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, path, [], refusal, mayReplace: true)).Message);
            Assert.Equal(before, Contents(_folder));
        }

        var asked = 0;
        Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, Path.Combine(_folder.Path, "a.pmd"), [], _ => ++asked > 1 ? "使っている" : null, mayReplace: true));
        Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, Path.Combine(_folder.Path, "a.pmx"), [], _ => null, mayReplace: true));
        Assert.Equal(before, Contents(_folder));
    }

    /// <summary>What the user was asked about counts, not what is there when the file is ready: one that somebody has put there meanwhile is his. So it is with the pictures.</summary>
    [Fact]
    public void Save_NeverOverWhatCameLater()
    {
        var file = Miku(_folder);
        var session = Changed(file);
        var (data, draft) = (session.Document.Models[0].Data!, ModelDraftEdits.Of(session.Content, 0));
        var target = Path.Combine(_folder.Path, @"別\a.pmd");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var picture = ModelSaver.PicturesElsewhere(data, Path.GetDirectoryName(target)!).Missing.First(p => p.Name == "own.bmp");
        foreach (var step in new[] { "create", "move" })
        {
            var steps = new FaultySteps { Before = (_, name) => { if (name == step) { File.WriteAllText(target, "somebody"); } } };
            Assert.Contains("別のプログラム", Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, [], _ => null, mayReplace: false, steps)).Message);
            Assert.Equal("somebody", File.ReadAllText(target));
            Assert.Contains("別のプログラム", Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, [], _ => null, mayReplace: false)).Message);
            Assert.Equal((1, "somebody"), (Directory.GetFiles(Path.GetDirectoryName(target)!).Length, File.ReadAllText(target)));
            File.Delete(target);
        }

        var beside = Path.Combine(_folder.Path, @"別\own.bmp");
        foreach (var step in new[] { "create", "move" })
        {
            var last = new FaultySteps { Before = (_, name) => { if (name == step && !File.Exists(beside)) { File.WriteAllText(beside, "somebody"); } } };
            Assert.Contains("own.bmp", Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, [picture], _ => null, mayReplace: false, last)).Message);
            Assert.Equal("somebody", File.ReadAllText(beside));
            Assert.Equal([beside], Directory.GetFiles(Path.GetDirectoryName(target)!));
            File.Delete(beside);
        }
    }

    /// <summary>Not even with a yes, and what was there stays.</summary>
    [Fact]
    public void Save_OverReadOnly_IsRefused()
    {
        var session = Changed(Miku(_folder));
        var target = _folder.Write(@"別\前から.pmd", "what was there"u8.ToArray());
        File.SetAttributes(target, FileAttributes.ReadOnly);
        try
        {
            Assert.Contains("読み取り専用", Assert.Throws<EditException>(() => ModelSaver.Save(session.Document.Models[0].Data!, ModelDraftEdits.Of(session.Content, 0), target, [], _ => null, mayReplace: true)).Message);
            Assert.Equal("what was there", File.ReadAllText(target));
        }
        finally
        {
            File.SetAttributes(target, FileAttributes.Normal);
        }
    }

    /// <summary>All that undo and redo can bring back, whatever became of it, and what was only there for a moment.</summary>
    [Fact]
    public void Session_KnowsEveryModelFileItHad()
    {
        var file = Miku(_folder);
        string[] more = [.. new[] { "二", "三", "四" }.Select(name => _folder.Write($@"モデル\{name}.pmd", File.ReadAllBytes(file)))];
        var session = new EditSession(Project(file));
        Assert.Equal([file], session.ModelFiles);
        session.Do("use", content => ModelDraftEdits.Use(content, 0, more[0], ModelLoader.Load(more[0])));
        session.Do("another", content => ModelEdits.Do(content, d => ModelEdits.AddModel(d, more[1], ModelLoader.Load(more[1]))));
        session.Do("gone", content => ModelEdits.Do(content, d => ModelEdits.RemoveModel(d, 0)));
        using (session.BeginGesture("drag"))
        {
            session.Do("moment", content => ModelEdits.Do(content, d => ModelEdits.AddModel(d, more[2], ModelLoader.Load(more[2]))));
            session.Do("moment", (ProjectContent content) => content);
        }

        Assert.Equal(more.Append(file).Order(), session.ModelFiles.Order());
        while (session.Undo())
        {
        }

        Assert.Equal(4, session.ModelFiles.Count);

        // Nor is one that cannot be read, or not now: it is the user's.
        var document = Project(file).Document;
        Assert.Equal([file], new EditSession(document with { Models = [document.Models[0] with { Data = null }] }).ModelFiles);
    }

    /// <summary>What was saved into a file is saved only as long as nothing else was written there; the same changes in another file still count.</summary>
    [Fact]
    public void Saved_EndsWhenItsFileGetsSomethingElse()
    {
        var session = new EditSession(Project(Miku(_folder)));
        Rename("Miku 2");
        Mark(@"C:\a.pmd");
        Rename("Miku 3");
        Mark(@"C:\A.PMD");
        Assert.Empty(session.UnsavedModels);
        Assert.Equal(@"C:\A.PMD", Assert.Single(session.SavedModels).File);
        session.Undo();
        Assert.Equal([0], session.UnsavedModels);
        Mark(@"C:\b.pmd");
        Mark(@"C:\c.pmd");
        session.Redo();
        Assert.Empty(session.UnsavedModels);
        Mark(@"C:\b.pmd");
        session.Undo();
        Assert.Empty(session.UnsavedModels);

        void Rename(string name) => session.Do("names", content => ModelDraftEdits.SetNames(content, 0, Named(content, name)));

        void Mark(string file) => session.MarkModelSaved(session.Document.Models[0], ModelDraftEdits.Of(session.Content, 0), file, other => other.Equals(file, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A damaged project can have one number twice, and changes are known by it: they would come to both.</summary>
    [Fact]
    public void NumberTwice_IsRefused()
    {
        var file = Miku(_folder);
        var document = ModelEdits.AddModel(Project(file).Document, file, ModelLoader.Load(file));
        document = document with { Models = document.Models.SetItem(1, document.Models[1] with { Number = document.Models[0].Number }) };
        var content = new ProjectContent(document, null);
        var names = Named(content, "Miku 2");
        foreach (var place in new[] { 0, 1 })
        {
            Assert.Contains("同じ番号", ModelDraftEdits.Refusal(content, place));
            Assert.Throws<EditException>(() => ModelDraftEdits.SetNames(content, place, names));
            Assert.Throws<EditException>(() => ModelDraftEdits.SetToons(content, place, ToonsWith(content, 0, "own.bmp")));
            Assert.Throws<EditException>(() => ModelDraftEdits.Use(content, place, file, ModelLoader.Load(file)));
        }

        // As it says, to remove one helps.
        Assert.Null(ModelDraftEdits.Refusal(content with { Document = ModelEdits.RemoveModel(document, 1) }, 0));
    }

    /// <summary>One that fills its field in the file is longer than any that can be typed. It is no hindrance to change another, and can come back.</summary>
    [Fact]
    public void Names_TooLongInTheFile_Stay()
    {
        var bytes = File.ReadAllBytes(Miku(_folder));
        var places = new PmdPlaces();
        PmdReader.Read(new MemoryStream(bytes), places);
        "ffffffffffffffffffff"u8.CopyTo(bytes.AsSpan(places.English + 1));
        var session = new EditSession(Project(_folder.Write(@"モデル\長.pmd", bytes)));
        var names = EnglishNames.Of(session.Document.Models[0].Data!);
        Assert.Equal(new string('f', 20), names.Model);
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, names with { Bones = names.Bones.SetItem(1, "other") }));
        Assert.Equal((names.Model, "other"), (session.Document.Models[0].Data!.NameEnglish, session.Document.Models[0].Data!.Bones[1].NameEnglish));
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, names with { Model = "short" }));
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, names));
        Assert.Empty(session.Content.Drafts);
    }

    /// <summary>Another way to write the same name is no change: the file keeps its own.</summary>
    [Fact]
    public void Toon_SameNameInOtherLetters_IsNoChange()
    {
        var bytes = File.ReadAllBytes(Miku(_folder));
        var at = bytes.AsSpan().LastIndexOf("toon02.bmp"u8);
        "TOON02.BMP"u8.CopyTo(bytes.AsSpan(at));
        var session = new EditSession(Project(_folder.Write(@"モデル\大.pmd", bytes)));
        var before = session.Content;
        Assert.Equal("TOON02.BMP", ModelToons.Of(session.Document.Models[0].Data!)[1]);
        session.Do("toon", content => ModelDraftEdits.SetToons(content, 0, ToonsWith(content, 1, "toon02.bmp")));
        Assert.Same(before, session.Content);
        session.Do("toon", content => ModelDraftEdits.SetToons(content, 0, ToonsWith(content, 1, "toon02.bmp").SetItem(0, "own.bmp")));
        Assert.Equal(["own.bmp", "TOON02.BMP"], ModelToons.Of(session.Document.Models[0].Data!).Take(2));
    }

    /// <summary>Whichever step of the disk goes wrong, and when the PC stops there: what was in the file is there still, and so are the changes and the model from which they come.</summary>
    [Fact]
    public void Save_Failed_KeepsTheDraft()
    {
        var file = Miku(_folder);
        var target = _folder.Write(@"別\前から.pmd", "what was there"u8.ToArray());
        var session = Changed(file);
        var (content, data, draft) = (session.Content, session.Document.Models[0].Data!, ModelDraftEdits.Of(session.Content, 0));
        var pictures = ModelSaver.PicturesElsewhere(data, Path.GetDirectoryName(target)!).Missing;
        Assert.NotEmpty(pictures);
        var before = Contents(_folder);

        var steps = new FaultySteps();
        ModelSaver.Save(data, draft, Path.Combine(_folder.Path, @"試し\a.pmd") is var trial && Directory.CreateDirectory(Path.GetDirectoryName(trial)!).Exists ? trial : "", pictures, _ => null, mayReplace: true, steps);
        Directory.Delete(Path.GetDirectoryName(trial)!, true);
        Assert.Contains("move", steps.Done);

        // With "settle" the file is in its place already.
        foreach (var step in steps.Done.Distinct().Where(s => s is not ("delete" or "settle")))
        {
            var refused = Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, pictures, _ => null, mayReplace: true, FaultySteps.FailAt(step, FaultySteps.Error(112))));
            Assert.Contains("前から.pmd", refused.Message);
            Assert.Equal(before, Contents(_folder));
        }

        // Other bytes on the disk than were meant, in the model or in a picture.
        Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, [], _ => null, mayReplace: true, new FaultySteps { Damaged = 300 }));
        Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, [], _ => null, mayReplace: true, new FaultySteps { Room = 1000 }));
        Assert.Equal(before, Contents(_folder));
        for (var i = 0; i < steps.Done.Count; i++)
        {
            var stopped = FaultySteps.StopAt(i);
            try
            {
                ModelSaver.Save(data, draft, target, [], _ => null, mayReplace: true, stopped);
            }
            catch (StoppedException)
            {
                // Something half may lie there under another name, but not under one that was there. After the last step but "settle" the new one is there, and whole.
                Assert.All(before.Where(f => f.Key != target || stopped.Done[^1] != "settle"), f => Assert.Equal(f.Value, Convert.ToHexString(File.ReadAllBytes(f.Key))));
                if (stopped.Done[^1] != "settle")
                {
                    continue;
                }
            }

            Assert.Equal(EnglishNames.Of(data), EnglishNames.Of(ModelLoader.Load(target)));
            File.WriteAllBytes(target, "what was there"u8.ToArray());
        }

        Assert.Same(content, session.Content);
        Assert.Equal([0], session.UnsavedModels);

        // Another program has changed the model since it was opened, or it has gone.
        File.WriteAllBytes(file, [.. File.ReadAllBytes(file), 0]);
        Assert.Contains("書き換えられています", Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, [], _ => null, mayReplace: true)).Message);
        File.Delete(file);
        Assert.Contains("読めない", Assert.Throws<EditException>(() => ModelSaver.Save(data, draft, target, [], _ => null, mayReplace: true)).Message);
        Assert.Equal("what was there"u8.ToArray(), File.ReadAllBytes(target));
    }

    /// <summary>In another folder the pictures are not to be found: they can come along, but never in place of one that is there.</summary>
    [Fact]
    public void Save_Elsewhere_TakesThePictures()
    {
        var session = Changed(Miku(_folder));
        var (data, draft) = (session.Document.Models[0].Data!, ModelDraftEdits.Of(session.Content, 0));
        var folder = Path.Combine(_folder.Path, "別");
        var all = ModelSaver.PicturesElsewhere(data, folder);
        Assert.Contains("own.bmp", all.Missing.Select(p => p.Name));
        Assert.Empty(all.Others);
        Assert.Empty(ModelSaver.PicturesElsewhere(data, Path.GetDirectoryName(data.SourceFile)!).Missing);

        var target = _folder.Write(@"別\own.bmp", Toon(1, 2, 3));
        _folder.Write(@"別\toon02.bmp", Toon(1, 2, 3));
        var (missing, others) = ModelSaver.PicturesElsewhere(data, folder);
        Assert.Equal(["own.bmp", "toon02.bmp"], others);
        Assert.DoesNotContain("own.bmp", missing.Select(p => p.Name));
        ModelSaver.Save(data, draft, Path.Combine(folder, "a.pmd"), all.Missing, _ => null, mayReplace: true);
        Assert.Equal(Toon(1, 2, 3), File.ReadAllBytes(target));
        Assert.Empty(ModelSaver.PicturesElsewhere(data, folder).Missing);
        Assert.All(ModelLoader.Load(Path.Combine(folder, "a.pmd")).TexturePaths, path => Assert.StartsWith(folder, path!));
    }

    /// <summary>A copy of the auto-save has them beside it: written with it, brought back with it, gone with it. Whatever is wrong with that file, the project can be opened.</summary>
    [Fact]
    public void Draft_IsInTheCopy()
    {
        var file = Miku(_folder);
        var session = Changed(file);
        var copies = new TempFolder();
        using var ends = copies;
        var every = TimeSpan.FromMinutes(5);
        using (var auto = new AutoSave(copies.Path, every, new AutoSaveTests.Clock()))
        {
            auto.Offer(@"D:\a.pmm", session.Document, null, null, session.Content.Drafts);
            auto.WriteNow();
            Assert.Null(auto.Problem);

            // The same project with other changes needs another copy, and the old one goes whole.
            session.Do("names", content => ModelDraftEdits.SetNames(content, 0, Named(content, "Miku 3")));
            auto.Offer(@"D:\a.pmm", session.Document, null, null, session.Content.Drafts);
            auto.WriteNow();
        }

        Assert.Equal([".json", ".models", ".pmm"], Kinds());
        var work = Assert.Single(Later(auto => auto.Find().ToArray()));
        Assert.True(work.HadDrafts);
        var notes = new List<string>();
        var restored = ModelDrafts.Restored(Read(), work, notes);
        Assert.Empty(notes);
        Assert.Equal(session.Content.Drafts.Single(), restored.Drafts.Single());
        Assert.Equal("Miku 3", restored.Document.Models[0].Data!.NameEnglish);

        // Another file than the one that was changed.
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(file, [.. bytes, 0]);
        Assert.True(ModelDrafts.Restored(Read(), work, notes).Drafts.IsEmpty);
        Assert.Contains("ミク", Assert.Single(notes));
        File.WriteAllBytes(file, bytes);

        // The file has gone, and comes back later: that is said apart from what can never come back.
        File.Move(file, file + "x");
        var waiting = new List<string>();
        notes.Clear();
        Assert.True(ModelDrafts.Restored(new(PmmFiles.Read(File.ReadAllBytes(work.SavedAs), _ => null), null), work, notes, waiting).Drafts.IsEmpty);
        Assert.Equal(notes, waiting);
        Assert.All(["初音ミク", "開き直", "「消す」"], part => Assert.Contains(part, Assert.Single(notes)));
        File.Move(file + "x", file);

        // Another program has the copy just now: that is no damage, and the next start can read it.
        using (new FileStream(Path.ChangeExtension(work.SavedAs, ".models"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (notes, waiting) = ([], []);
            Assert.True(ModelDrafts.Restored(Read(), work, notes, waiting).Drafts.IsEmpty);
            Assert.Equal(notes, waiting);
            Assert.Contains("開き直", Assert.Single(notes));
            Assert.DoesNotContain("壊れている", notes[0]);
        }

        waiting.Clear();
        // Damaged at any place, cut off, or gone.
        var beside = Path.ChangeExtension(work.SavedAs, ".models");
        var whole = File.ReadAllBytes(beside);
        foreach (var damaged in new byte[][] { [], whole[..10], whole[..^1], [.. whole[..100], (byte)(whole[100] ^ 1), .. whole[101..]], [.. whole, 32], "x\nnull"u8.ToArray() })
        {
            File.WriteAllBytes(beside, damaged);
            notes.Clear();
            Assert.True(ModelDrafts.Restored(Read(), work, notes, waiting).Drafts.IsEmpty);
            Assert.Contains("壊れている", Assert.Single(notes));
            Assert.Empty(waiting);
        }

        File.Delete(beside);
        notes.Clear();
        Assert.True(ModelDrafts.Restored(Read(), work, notes).Drafts.IsEmpty);
        Assert.Contains("なくなっている", Assert.Single(notes));

        // One of a program that knew nothing of this.
        notes.Clear();
        ModelDrafts.Restored(Read(), work with { HadDrafts = false }, notes);
        Assert.Empty(notes);

        File.WriteAllBytes(beside, whole);
        Later(auto =>
        {
            auto.Discard(Assert.Single(auto.Find()));
            return 0;
        });
        Assert.DoesNotContain(".models", Kinds());
        Assert.DoesNotContain(".pmm", Kinds());

        ProjectContent Read() => new(PmmFiles.Read(File.ReadAllBytes(work.SavedAs), ModelLoader.Load), null);

        string[] Kinds() => [.. Files(copies).Select(Path.GetExtension).Where(e => e is ".json" or ".pmm" or ".emm" or ".models").Order(StringComparer.Ordinal)!];

        T Later<T>(Func<AutoSave, T> look)
        {
            using var next = new AutoSave(copies.Path, every, new AutoSaveTests.Clock());
            return look(next);
        }
    }

    /// <summary>A copy of an earlier program can have bodies and joints too, which nobody can change now. They are left out, and the rest comes back.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Draft_OfAnOlderCopy_ComesBack(bool hasNames)
    {
        var file = Miku(_folder);
        var session = Changed(file);
        using var copies = new TempFolder();
        using (var auto = new AutoSave(copies.Path, TimeSpan.FromMinutes(5), new AutoSaveTests.Clock()))
        {
            auto.Offer(null, session.Document, null, null, session.Content.Drafts);
            auto.WriteNow();
        }

        using var next = new AutoSave(copies.Path, TimeSpan.FromMinutes(5), new AutoSaveTests.Clock());
        var work = Assert.Single(next.Find());
        var beside = Path.ChangeExtension(work.SavedAs, ".models");
        var text = File.ReadAllText(beside);
        var entries = JsonNode.Parse(text[(text.IndexOf('\n') + 1)..])!.AsArray();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { IncludeFields = true };
        var data = ModelLoader.Load(file);
        entries[0]!["bodies"] = JsonSerializer.SerializeToNode(data.RigidBodies.Select(b => b with { Mass = 1234 }), options);
        entries[0]!["joints"] = JsonSerializer.SerializeToNode(data.Joints.Select(j => j with { PositionSpring = new Vector3(0.1f, 2, 3) }), options);
        if (!hasNames)
        {
            (entries[0]!["names"], entries[0]!["toons"]) = (null, null);
        }

        var json = Encoding.UTF8.GetBytes(entries.ToJsonString());
        File.WriteAllBytes(beside, [.. Encoding.ASCII.GetBytes(Convert.ToHexString(SHA256.HashData(json))), (byte)'\n', .. json]);
        var notes = new List<string>();
        var restored = ModelDrafts.Restored(new(PmmFiles.Read(File.ReadAllBytes(work.SavedAs), ModelLoader.Load), null), work, notes);
        Assert.Empty(notes);
        Assert.Equal(hasNames ? session.Content.Drafts : [], restored.Drafts);
        Assert.Equal(data.RigidBodies, restored.Document.Models[0].Data!.RigidBodies);
        Assert.Equal(data.Joints, restored.Document.Models[0].Data!.Joints);
    }

    /// <summary>Each model gets its own, whatever its place is and although all have the same file.</summary>
    [Fact]
    public void Draft_InTheCopy_ComesToItsOwnModel()
    {
        var file = Miku(_folder);
        var session = new EditSession(Project(file));
        for (var i = 1; i < 4; i++)
        {
            session.Do("another", content => ModelEdits.Do(content, d => ModelEdits.AddModel(d, file, ModelLoader.Load(file))));
        }

        foreach (var place in new[] { 1, 3 })
        {
            session.Do("names", content => ModelDraftEdits.SetNames(content, place, Named(content, $"Miku {place}")));
        }

        // Then place and number are no longer the same.
        session.Do("gone", content => ModelEdits.Do(content, d => ModelEdits.RemoveModel(d, 0)));
        using var copies = new TempFolder();
        using (var auto = new AutoSave(copies.Path, TimeSpan.FromMinutes(5), new AutoSaveTests.Clock()))
        {
            auto.Offer(null, session.Document, null, null, session.Content.Drafts);
            auto.WriteNow();
        }

        using var next = new AutoSave(copies.Path, TimeSpan.FromMinutes(5), new AutoSaveTests.Clock());
        var work = Assert.Single(next.Find());
        var restored = ModelDrafts.Restored(new(PmmFiles.Read(File.ReadAllBytes(work.SavedAs), ModelLoader.Load), null), work, []);
        Assert.Equal(["Miku 1", "Miku Hatsune", "Miku 3"], restored.Document.Models.Select(m => m.Data!.NameEnglish));
        Assert.Equal(session.Content.Drafts.OrderBy(d => d.Key), restored.Drafts.OrderBy(d => d.Key));
    }

    /// <summary>A disk that is full while the changes are written: the last whole copy stays, and the user is told.</summary>
    [Fact]
    public void Draft_CopyFails_KeepsTheOneBefore()
    {
        var session = Changed(Miku(_folder));
        using var copies = new TempFolder();
        var disk = new FaultySteps();
        using (var auto = new AutoSave(copies.Path, TimeSpan.FromMinutes(5), new AutoSaveTests.Clock()) { Files = disk })
        {
            auto.Offer(null, session.Document, null, null, session.Content.Drafts);
            auto.WriteNow();
            session.Do("names", content => ModelDraftEdits.SetNames(content, 0, Named(content, "Miku 3")));
            disk.Before = (_, step) => { if (step == "move") { throw FaultySteps.Error(112); } };
            auto.Offer(null, session.Document, null, null, session.Content.Drafts);
            auto.WriteNow();
            Assert.NotNull(auto.Problem);
        }

        using var next = new AutoSave(copies.Path, TimeSpan.FromMinutes(5), new AutoSaveTests.Clock());
        var work = Assert.Single(next.Find());
        var restored = ModelDrafts.Restored(new(PmmFiles.Read(File.ReadAllBytes(work.SavedAs), ModelLoader.Load), null), work, []);
        Assert.Equal("Miku 2", restored.Document.Models[0].Data!.NameEnglish);
    }

    private static EditSession Changed(string file)
    {
        var session = new EditSession(Project(file));
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, Named(content, "Miku 2")));
        session.Do("toons", content => ModelDraftEdits.SetToons(content, 0, ToonsWith(content, 0, "own.bmp")));
        return session;
    }

    private static byte[] Pmm(PmmDocument document)
    {
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return stream.ToArray();
    }
}

/// <summary>モデル拡張 in the window: by the commands of the menu, with the real drawing. All that is written lies in a folder of the test.</summary>
[Collection(GpuCollection.Name)]
public sealed class ModelDraftWindowTests : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _model, _project;

    public ModelDraftWindowTests(GpuFixture gpu)
    {
        (_gpu, _model) = (gpu, ModelDraftTests.Miku(_folder));
        var document = ModelDraftTests.Project(_model).Document;
        document = document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } };
        _project = Written("作品.pmm", document);
    }

    private const string Rules = "配られているモデルは、作者の決まりで改造や再配布ができないことがあります";

    private string Target => Path.Combine(_folder.Path, @"モデル\ミク_ex.pmd");

    public void Dispose() => _folder.Dispose();

    private string Written(string name, PmmDocument document)
    {
        using var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return _folder.Write(name, stream.ToArray());
    }

    private PlayerWindow Opened(bool opens = true, Action<PlayerWindow.Answers>? answers = null)
    {
        var window = new PlayerWindow(_gpu.Gpu, Path.Combine(_folder.Path, "設定", "settings.json"), null, PmmFiles.Recording, answers: answers);
        if (opens)
        {
            window.Open(_project);
        }

        return window;
    }

    private static void Ready(PlayerWindow window)
    {
        window.WaitUntil(form => form.Editor.CanEdit);
        window.WaitForPictures(2);
    }

    private static T Of<T>(PlayerWindow window, Func<EditSession, T> value) => window.Get(form => value(form.Editor.Edit!));

    /// <summary>As it would be written: the notice above the bar makes that of the window smaller.</summary>
    private static Image Picture(PlayerWindow window) => window.Session.Picture().WaitAsync(PlayerWindow.Patience, TestContext.Current.CancellationToken).GetAwaiter().GetResult()!.Image;

    private static PmmModel Model(PlayerWindow window) => Of(window, edit => edit.Document.Models[0]);

    private static void Name(PlayerWindow window, string name)
    {
        window.Dialogs.Names = question => question.Names with { Model = name };
        window.Run(Command.EnglishNames);
        Ready(window);
        Assert.Equal(name, Model(window).Data!.NameEnglish);
    }

    private static int Choose(string[] choices, string choice) => Array.IndexOf(choices, choice) is >= 0 and var at ? at : throw new InvalidOperationException($"There is no {choice} among {string.Join(", ", choices)}.");

    /// <summary>The picture has it with the next one, also in 省エネモード when nothing else would be drawn, and so it is when it is taken back.</summary>
    [Fact]
    public void Toon_ShowsAtOnce()
    {
        using var window = Opened();
        var before = Picture(window);
        window.WaitUntil(form => form.Session.IsSavingEnergy);
        window.Dialogs.Toons = question =>
        {
            Assert.Equal(10, question.Names.Length);
            Assert.All(question.CanChange, Assert.True);
            Assert.Contains("own.bmp", question.Choices);
            return [.. question.Names.Select(_ => "own.bmp")];
        };
        var shown = window.Session.Shown;
        window.Run(Command.ToonTextures);
        window.WaitUntil(form => form.Session.Shown > shown && form.Editor.CanEdit);
        Assert.NotEqual(before.Rgba, Picture(window).Rgba);
        Assert.Contains("拡張モデル保存", window.Get(form => form.Notice.Message));
        Assert.Equal((Texts.ChangingToons.ToString(), false, "作品.pmm - FacetStage"), window.Get(form => (form.Editor.Edit!.UndoName, form.Editor.Project!.IsUnsaved, form.Text)));

        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal(before.Rgba, Picture(window).Rgba);
        _gpu.CheckDebugLayer();
    }

    /// <summary>Of each model by its name, whatever would let it go. To stay leaves all, to leave it writes nothing, and to save it writes the new model and, when that is wanted, the project.</summary>
    [Fact]
    public void Draft_Closing_Asks()
    {
        var (model, project) = (File.ReadAllBytes(_model), File.ReadAllBytes(_project));
        using (var window = Opened())
        {
            Name(window, "Miku 2");
            window.Dialogs.Choice = (heading, choices) =>
            {
                Assert.Contains("初音ミク", heading);
                Assert.Equal([Texts.SaveModelButton, Texts.LeaveModelButton, Texts.StayButton], choices);
                return 2;
            };
            var asked = window.Dialogs.Said.Count;
            Assert.False(window.TryClose());
            window.Run(Command.New);
            window.WaitForPictures(2);
            Assert.Equal("作品.pmm", window.Get(form => form.Editor.Project!.Name));
            Assert.Equal(asked + 2, window.Dialogs.Said.Count);

            // To save it, and then to change the mind in the window for the file: it stays.
            window.Dialogs.Choice = (_, _) => 0;
            Assert.False(window.TryClose());
            Assert.Equal(("ミク_ex.pmd", Path.GetDirectoryName(_model)), (window.Dialogs.FileQuestions[^1].Name, window.Dialogs.FileQuestions[^1].Folder));
            Assert.Contains(Rules, window.Dialogs.FileQuestions[^1].Title);

            // A narrow window cuts its title off, so the question before it says it too.
            Assert.Contains(Rules, window.Dialogs.Said[^1]);

            // Not over the model of the project.
            window.Dialogs.SaveFile = _model.ToUpperInvariant();
            Assert.False(window.TryClose());
            Assert.Contains("使っているファイル", window.Get(form => form.Notice.Message));
            Assert.Equal([0], Of(window, edit => edit.UnsavedModels));

            // The film plays: the project can have the new model nevertheless, and is saved with it.
            window.Run(Command.Play);
            (window.Dialogs.SaveFile, window.Dialogs.Save) = (Target, SaveAnswer.Save);
            window.Close();
        }

        Assert.Equal("Miku 2", ModelLoader.Load(Target).NameEnglish);
        Assert.Equal(model, File.ReadAllBytes(_model));
        Assert.Equal(Target, PmmFiles.Read(File.ReadAllBytes(_project), _ => null).Models[0].File.Text);
        File.WriteAllBytes(_project, project);
        File.Delete(Target);

        using (var window = Opened())
        {
            Name(window, "Miku 2");
            window.Dialogs.Choice = (_, choices) => Choose(choices, Texts.LeaveModelButton);
            window.Close();
        }

        Assert.False(File.Exists(Target));
        Assert.Equal((Convert.ToHexString(model), Convert.ToHexString(project)), (Convert.ToHexString(File.ReadAllBytes(_model)), Convert.ToHexString(File.ReadAllBytes(_project))));
        using var next = Opened();
        Assert.DoesNotContain(next.Dialogs.Said, said => said.Contains("自動保存"));
    }

    /// <summary>A new project with these models, one after the other; the last one is worked on.</summary>
    private static void Loaded(PlayerWindow window, params string[] models)
    {
        window.Run(Command.New);
        window.WaitUntil(form => form.Editor.Project is { File: null } && form.Editor.CanEdit);
        foreach (var model in models)
        {
            window.Dialogs.File = model;
            window.Run(Command.LoadModel);
            Ready(window);
        }

        Assert.Equal(models, Of(window, edit => edit.Document.Models.Select(m => m.File.Text)));
    }

    private static void WorkOn(PlayerWindow window, int place, string name)
    {
        window.Do(form => form.Editor.WorkOn(place));
        window.Dialogs.Names = question => question.Names with { Model = name };
        window.Run(Command.EnglishNames);
        Ready(window);
        Assert.Equal(name, Of(window, edit => edit.Document.Models[place].Data!.NameEnglish));
    }

    /// <summary>Undo and redo lead to every model that the project has had. So none of their files is written, also when the user says yes to that in the window for the name.</summary>
    [Theory]
    [InlineData("another")]
    [InlineData("replaced")]
    [InlineData("removed")]
    [InlineData("undone")]
    public void Save_OverAModelItHad_IsRefused(string kind)
    {
        var other = _folder.Write(@"モデル\別.pmd", [.. File.ReadAllBytes(_model), 1]);
        var victim = kind == "replaced" ? _model : other;
        var before = File.ReadAllBytes(victim);
        using var window = Opened(opens: false);
        Loaded(window, kind == "replaced" ? [_model] : [_model, other]);
        window.Dialogs.Yes = true;
        switch (kind)
        {
            case "replaced":
                WorkOn(window, 0, "Miku 2");
                (window.Dialogs.SaveFile, window.Dialogs.Choice) = (Target, (_, choices) => Choose(choices, Texts.UseButton));
                window.Run(Command.SaveExtendedModel);
                Ready(window);
                Assert.Equal(Target, Model(window).File.Text);
                break;
            case "removed":
                window.Run(Command.RemoveModel);
                Ready(window);
                Assert.Single(Of(window, edit => edit.Document.Models));
                break;
            case "undone":
                window.Run(Command.Undo);
                Ready(window);
                Assert.Single(Of(window, edit => edit.Document.Models));
                break;
        }

        WorkOn(window, 0, "Miku 3");
        (window.Dialogs.SaveFile, window.Dialogs.Choice) = (victim.ToUpperInvariant(), null);
        window.Run(Command.SaveExtendedModel);
        Assert.All(["使っているファイル", "「元に戻す」で戻るファイル"], part => Assert.Contains(part, window.Get(form => form.Notice.Message)));
        Assert.Equal(before, File.ReadAllBytes(victim));
        Assert.Equal([0], Of(window, edit => edit.UnsavedModels));
    }

    /// <summary>The window closes with two changed models: the second cannot take the file that the first has just got and will have.</summary>
    [Fact]
    public void Closing_TwoModels_OneFile_IsRefused()
    {
        var other = _folder.Write(@"モデル\別.pmd", [.. File.ReadAllBytes(_model), 1]);
        using var window = Opened(opens: false);
        Loaded(window, _model, other);
        WorkOn(window, 0, "Miku 1");
        WorkOn(window, 1, "Miku 2");
        (window.Dialogs.SaveFile, window.Dialogs.Choice) = (Target, (_, _) => 0);
        Assert.False(window.TryClose());
        Ready(window);
        Assert.Contains(Path.GetFileName(Target), window.Get(form => form.Notice.Message));
        Assert.Equal("Miku 1", ModelLoader.Load(Target).NameEnglish);
        Assert.Equal([Target, other], Of(window, edit => edit.Document.Models.Select(m => m.File.Text)));
        Assert.Equal([1], Of(window, edit => edit.UnsavedModels));
    }

    /// <summary>A file with the changes of one model gets no other's. The same model can be saved there again, and then what it had before is in no file any more.</summary>
    [Fact]
    public void Save_OverASavedModel_OnlyByItself()
    {
        var other = _folder.Write(@"モデル\別.pmd", [.. File.ReadAllBytes(_model), 1]);
        using var window = Opened(opens: false);
        Loaded(window, _model, other);
        WorkOn(window, 0, "Miku 1");
        (window.Dialogs.SaveFile, window.Dialogs.Choice) = (Target, (_, choices) => Choose(choices, Texts.KeepOldModelButton));
        window.Run(Command.SaveExtendedModel);
        Assert.Empty(Of(window, edit => edit.UnsavedModels));

        WorkOn(window, 1, "Miku 2");
        window.Run(Command.SaveExtendedModel);
        Assert.Contains("「初音ミク」の変更を保存してある", window.Get(form => form.Notice.Message));
        Assert.Equal("Miku 1", ModelLoader.Load(Target).NameEnglish);
        Assert.Equal([1], Of(window, edit => edit.UnsavedModels));

        WorkOn(window, 0, "Miku 3");
        window.Run(Command.SaveExtendedModel);
        Assert.Equal("Miku 3", ModelLoader.Load(Target).NameEnglish);
        Assert.Equal([1], Of(window, edit => edit.UnsavedModels));
        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal([0, 1], Of(window, edit => edit.UnsavedModels));
    }

    /// <summary>While the question for the pictures is open somebody puts a file there, about which nobody was asked.</summary>
    [Fact]
    public void Save_OverWhatCameMeanwhile_IsRefused()
    {
        using var window = Opened();
        Name(window, "Miku 2");
        var target = Path.Combine(_folder.Path, @"別\新しい.pmd");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        window.Dialogs.SaveFile = target;
        window.Dialogs.Choice = (_, choices) =>
        {
            File.WriteAllText(target, "somebody");
            return Choose(choices, Texts.WithoutCopyButton);
        };
        window.Run(Command.SaveExtendedModel);
        Assert.Contains("別のプログラム", window.Get(form => form.Notice.Message));
        Assert.Equal(("somebody", 1), (File.ReadAllText(target), Of(window, edit => edit.UnsavedModels.Length)));
    }

    /// <summary>While files are read the project cannot get the new model, so the window stays and says so. After that all is asked as ever.</summary>
    [Fact]
    public void Closing_WhileFilesAreRead_Waits()
    {
        using (var window = Opened())
        {
            window.Dialogs.Toons = question => [.. question.Names.Select(_ => "own.bmp")];
            using var goesOn = window.Stop();
            window.Run(Command.ToonTextures);
            Assert.True(window.Get(form => form.Editor.IsReading));
            window.Dialogs.Choice = (heading, _) => throw new InvalidOperationException(heading);
            Assert.False(window.TryClose());
            Assert.Contains(Texts.ReadingBeforeModels, window.Get(form => form.Notice.Message));
            goesOn.Set();
            Ready(window);
            Assert.DoesNotContain(Texts.ReadingBeforeModels, window.Get(form => form.Notice.Message));
            (window.Dialogs.SaveFile, window.Dialogs.Save, window.Dialogs.Choice) = (Target, SaveAnswer.Save, (_, _) => 0);
            window.Close();
        }

        Assert.Equal(Target, PmmFiles.Read(File.ReadAllBytes(_project), _ => null).Models[0].File.Text);
    }

    /// <summary>Another project, by the menu or let go above the window, asks as the closing does.</summary>
    [Fact]
    public void Draft_OpeningAnother_Asks()
    {
        var other = _folder.Write("別の作品.pmm", File.ReadAllBytes(_project));
        using var window = Opened();
        Name(window, "Miku 2");
        var asked = 0;
        window.Dialogs.Choice = (_, _) =>
        {
            asked++;
            return 2;
        };
        window.Dialogs.Project = other;
        window.Run(Command.Open);
        window.Drop(other);
        window.WaitForPictures(2);
        Assert.Equal((2, "作品.pmm", "Miku 2"), (asked, window.Get(form => form.Editor.Project!.Name), Model(window).Data!.NameEnglish));
        window.Dialogs.Choice = (_, choices) => Choose(choices, Texts.LeaveModelButton);
        window.Drop(other);
        window.WaitUntil(form => form.Editor.Project!.Name == "別の作品.pmm" && form.Editor.CanEdit);
        Assert.Equal("Miku Hatsune", Model(window).Data!.NameEnglish);
    }

    /// <summary>Windows ends, and nothing but a model is changed: it asks nobody, and the next start has the change.</summary>
    [Fact]
    public void Draft_WindowsEnds_IsKept()
    {
        const int queryEnd = 0x11, endSession = 0x16;
        using (var window = Opened())
        {
            Name(window, "Miku 2");
            Assert.False(window.Get(form => form.Editor.Project!.IsUnsaved));
            Assert.Equal(1, window.Tell(queryEnd, 0));
            Assert.Single(Copies());
            window.Dialogs.Choice = (heading, _) => throw new InvalidOperationException(heading);
            window.Tell(endSession, 1);
            window.WaitForEnd();
        }

        using var next = Opened(opens: false, answers => answers.LostWork = LostWorkAnswer.Restore);
        next.WaitUntil(form => form.Editor.CanEdit);
        Assert.Equal("Miku 2", Model(next).Data!.NameEnglish);
    }

    private string[] Copies() => Directory.GetFiles(Path.Combine(_folder.Path, "設定"), "*.models", SearchOption.AllDirectories);

    /// <summary>The disk with the model is not there when the copy is brought back. That says nothing of the changes: whatever becomes of the project, the copy waits for the model.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Draft_WithoutItsModel_Waits(bool saves)
    {
        using (var window = Opened())
        {
            Name(window, "Miku 2");
            window.Tell(0x11, 0);
            window.Tell(0x16, 1);
            window.WaitForEnd();
        }

        File.Move(_model, _model + "x");
        using (var window = Opened(opens: false, answers => answers.LostWork = LostWorkAnswer.Restore))
        {
            window.WaitUntil(form => form.Editor.CanEdit);
            Assert.Contains("開き直", window.Get(form => form.Notice.Message));
            window.Dialogs.Save = saves ? SaveAnswer.Save : SaveAnswer.Discard;
            window.Dialogs.Yes = true;
            window.Close();
            Assert.DoesNotContain(window.Dialogs.Said, said => said.Contains("自動保存も消える"));
        }

        Assert.Single(Copies());
        File.Move(_model + "x", _model);
        using var next = Opened(opens: false, answers => answers.LostWork = LostWorkAnswer.Restore);
        next.WaitUntil(form => form.Editor.CanEdit);
        Assert.Equal("Miku 2", Model(next).Data!.NameEnglish);
        next.Dialogs.Choice = (_, choices) => Choose(choices, Texts.LeaveModelButton);
        next.Close();
        Assert.Empty(Copies());
    }

    /// <summary>The same when another program has the copy of the changes just then.</summary>
    [Fact]
    public void Draft_WhoseCopyIsHeld_Waits()
    {
        using (var window = Opened())
        {
            Name(window, "Miku 2");
            window.Tell(0x11, 0);
            window.Tell(0x16, 1);
            window.WaitForEnd();
        }

        using (new FileStream(Assert.Single(Copies()), FileMode.Open, FileAccess.Read, FileShare.Delete))
        using (var window = Opened(opens: false, answers => answers.LostWork = LostWorkAnswer.Restore))
        {
            window.WaitUntil(form => form.Editor.CanEdit);
            Assert.Contains("開き直", window.Get(form => form.Notice.Message));
            window.Dialogs.Save = SaveAnswer.Discard;
            window.Close();
        }

        Assert.Single(Copies());
        using var next = Opened(opens: false, answers => answers.LostWork = LostWorkAnswer.Restore);
        next.WaitUntil(form => form.Editor.CanEdit);
        Assert.Equal("Miku 2", Model(next).Data!.NameEnglish);
    }

    /// <summary>To remove a model asks the same.</summary>
    [Fact]
    public void Draft_Removing_Asks()
    {
        using var window = Opened();
        Name(window, "Miku 2");
        window.Dialogs.Yes = true;
        window.Dialogs.Choice = (_, _) => 2;
        window.Run(Command.RemoveModel);
        Assert.Single(Of(window, edit => edit.Document.Models));
        window.Dialogs.Choice = (_, _) => 0;
        window.Dialogs.SaveFile = Target;
        window.Run(Command.RemoveModel);
        Ready(window);
        Assert.Empty(Of(window, edit => edit.Document.Models));
        Assert.Equal("Miku 2", ModelLoader.Load(Target).NameEnglish);

        // It comes back with them, and they are in a file now.
        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal(("Miku 2", 0), (Model(window).Data!.NameEnglish, Of(window, edit => edit.UnsavedModels.Length)));
    }

    /// <summary>The project goes on with the new model: one step, the same picture, and undone it has the old one with its changes.</summary>
    [Fact]
    public void Save_ThenUse_IsOneStep()
    {
        // Of the kind that only lies beside the model, so that the new one would not have it by itself.
        Image plain;
        using (var without = Opened())
        {
            plain = Picture(without);
        }

        var effect = _folder.Write(@"モデル\ミク.fx", System.Text.Encoding.UTF8.GetBytes(EffectEditTests.Fills("1, 0, 0")));
        using var window = Opened();
        window.Dialogs.Toons = question => [.. question.Names.Select(_ => "own.bmp")];
        window.Run(Command.ToonTextures);
        Ready(window);
        var (seen, before) = (Picture(window), Model(window));
        Assert.Null(Of(window, edit => edit.Effects));
        Assert.NotEqual(plain.Rgba, seen.Rgba);
        window.Dialogs.SaveFile = Target;
        window.Dialogs.Choice = (heading, choices) => heading.Contains("ミク_ex.pmd") ? Choose(choices, Texts.KeepOldModelButton) : throw new InvalidOperationException(heading);
        window.Run(Command.SaveExtendedModel);
        Assert.Contains(Rules, window.Dialogs.Said[^1]);
        Assert.Same(before, Model(window));
        Assert.Equal((0, false), (Of(window, edit => edit.UnsavedModels.Length), Of(window, edit => edit.IsChanged)));

        window.Dialogs.SaveFile = Path.Combine(_folder.Path, @"モデル\二.pmx");
        window.Dialogs.Choice = (_, choices) =>
        {
            Assert.Equal(Texts.UseButton, choices[0]);
            return 0;
        };
        window.Run(Command.SaveExtendedModel);
        Ready(window);
        var after = Model(window);
        Assert.Equal(effect, Of(window, edit => edit.Effects)!.Tabs[0].Find("Pmd1")!.File);
        Assert.Equal(before with { File = Path.Combine(_folder.Path, @"モデル\二.pmd"), Data = after.Data }, after with { NameEnglish = before.NameEnglish });
        Assert.Equal((true, true, Texts.UsingNewModel.ToString()), Of(window, edit => (edit.IsChanged, edit.Content.Drafts.IsEmpty, edit.UndoName)));
        Assert.Equal(seen.Rgba, Picture(window).Rgba);
        window.Run(Command.Undo);
        Ready(window);
        Assert.Same(before, Model(window));
        Assert.Equal((0, false), Of(window, edit => (edit.UnsavedModels.Length, edit.IsChanged)));
        _gpu.CheckDebugLayer();
    }

    /// <summary>Into another folder: the pictures that would be missing are named, and come along when the user wants it.</summary>
    [Fact]
    public void Save_Elsewhere_AsksForThePictures()
    {
        using var window = Opened();
        Name(window, "Miku 2");
        var target = _folder.Write(@"別\前から.pmd", "a"u8.ToArray());
        window.Dialogs.SaveFile = target;
        window.Dialogs.Choice = (_, choices) => choices.Length - 1;
        window.Run(Command.SaveExtendedModel);
        Assert.Contains(Texts.PicturesElsewhere, window.Dialogs.Said[^1]);
        Assert.Equal((1, 1), (File.ReadAllBytes(target).Length, Directory.GetFiles(Path.GetDirectoryName(target)!).Length));
        window.Dialogs.Choice = (_, choices) => choices[0] == Texts.CopyButton ? 0 : choices.Length - 1;
        window.Run(Command.SaveExtendedModel);
        Assert.All(ModelLoader.Load(target).TexturePaths, path => Assert.StartsWith(Path.GetDirectoryName(target)!, path!));
    }

    /// <summary>The project is saved, which says nothing of the models: their copy stays, and the next start brings them back into the picture. A project whose copy of them is damaged comes too.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draft_ComesBack(bool isDamaged)
    {
        var copies = Path.Combine(_folder.Path, "控え");
        var session = new EditSession(ModelDraftTests.Project(_model));
        session.Do("names", content => ModelDraftEdits.SetNames(content, 0, ModelDraftTests.Named(content, "Miku 2")));

        // In the folder that the window looks into, as a program that was ended leaves it.
        string folder;
        using (var window = Opened())
        {
            Name(window, "Miku 2");
            window.Run(Command.Save);
            Assert.Equal([0], Of(window, edit => edit.UnsavedModels));
            folder = Path.Combine(_folder.Path, "設定");
            var file = Assert.Single(Directory.GetFiles(folder, "*.models", SearchOption.AllDirectories));
            foreach (var from in Directory.GetFiles(Path.GetDirectoryName(file)!).Where(f => !IsHeld(f)))
            {
                Directory.CreateDirectory(copies);
                File.Copy(from, Path.Combine(copies, Path.GetFileName(from)));
            }

            window.Dialogs.Choice = (_, _) => 1;
            window.Close();
            Assert.Empty(Directory.GetFiles(folder, "*.models", SearchOption.AllDirectories));
            folder = Path.GetDirectoryName(file)!;
        }

        Directory.CreateDirectory(folder);
        foreach (var from in Directory.GetFiles(copies))
        {
            File.WriteAllBytes(Path.Combine(folder, Path.GetFileName(from)), isDamaged && from.EndsWith(".models", StringComparison.Ordinal) ? [1, 2, 3] : File.ReadAllBytes(from));
        }

        using var next = Opened(opens: false, answers => answers.LostWork = LostWorkAnswer.Restore);
        next.WaitUntil(form => form.Editor.CanEdit);
        next.WaitForPictures(2);
        Assert.Equal(isDamaged ? "Miku Hatsune" : "Miku 2", Model(next).Data!.NameEnglish);
        Assert.Equal(isDamaged ? 0 : 1, Of(next, edit => edit.UnsavedModels.Length));
        Assert.Equal(isDamaged, next.Get(form => form.Notice.Message).Contains("壊れている"));
        next.Dialogs.Choice = (_, _) => 1;
        next.Close();
        Assert.Empty(Directory.GetFiles(Path.Combine(_folder.Path, "設定"), "*.models", SearchOption.AllDirectories));

        static bool IsHeld(string file)
        {
            try
            {
                File.OpenRead(file).Dispose();
                return false;
            }
            catch (IOException)
            {
                return true;
            }
        }
    }

    /// <summary>The windows themselves, which nobody sees here.</summary>
    [Fact]
    public void Forms_SayWhatWasTyped()
    {
        var model = ModelLoader.Load(_model);
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                var names = EnglishNames.Of(model);
                var odd = names with { Model = "a\r\nb\0c", Comment = "a\nb\r\nc" };
                using var english = new EnglishNamesForm(new(model, names));
                Assert.Equal(names, english.Answer);
                using var untouched = new EnglishNamesForm(new(model, odd));
                Assert.Equal(odd, untouched.Answer);
                using (var full = new EnglishNamesForm(new(model, names with { Model = new string('f', 20) })))
                {
                    full.ModelBox.Text = "b";
                    full.ModelBox.Text = new string('f', 20);
                    Assert.True(full.AcceptingButton.Enabled);
                }

                english.ModelBox.Text = new string('a', 20);
                Assert.Equal((false, true), (english.AcceptingButton.Enabled, english.RefusalShown.Contains("半角で19文字")));
                english.Rows[0].Forth.PerformClick();
                english.Rows[0].List.SelectedIndex = 2;
                english.Rows[0].Name.Text = "bone";
                Assert.False(english.AcceptingButton.Enabled);
                english.ModelBox.Text = "Miku 2";
                Assert.Equal((true, ""), (english.AcceptingButton.Enabled, english.RefusalShown));
                Assert.DoesNotContain("base", english.Rows[1].List.Items.Cast<string>());
                english.Rows[1].Name.Text = "first";
                english.Rows[2].Name.Text = "group";
                var answer = english.Answer;
                Assert.Equal(("Miku 2", "bone", names.Comment, names.Bones[1]), (answer.Model, answer.Bones[2], answer.Comment, answer.Bones[1]));
                Assert.Equal(("first", "group"), (answer.Morphs[model.Morphs.ToList().FindIndex(m => !EnglishNames.IsBase(model, m))], answer.Frames[0]));

                using var toons = new ToonForm(new([.. ModelToons.Of(model).SetItem(1, "old.bmp")], [true, .. Enumerable.Repeat(false, 9)], ["toon01.bmp", "own.bmp"]));
                Assert.Equal("old.bmp", toons.Answer[1]);
                toons.Lists[0].SelectedItem = "own.bmp";
                Assert.Equal(("own.bmp", false), (toons.Answer[0], toons.Lists[1].Enabled));
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    english.Rescale(dpi);
                    toons.Rescale(dpi);
                    foreach (var form in new Form[] { english, toons })
                    {
                        Control[] all = [.. form.Controls.Cast<Control>()];
                        Assert.All(all, c => Assert.True(form.ClientRectangle.Contains(c.Bounds), $"{dpi}: {c.Text} {c.Bounds} in {form.ClientRectangle}"));
                        Assert.All(all, a => Assert.All(all, b => Assert.True(a == b || !a.Bounds.IntersectsWith(b.Bounds), $"{dpi}: {a.Text} {a.Bounds}, {b.Text} {b.Bounds}")));
                    }
                }
            }
            catch (Exception caught)
            {
                error = ExceptionDispatchInfo.Capture(caught);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
