using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.PanelTests;
using PhysicsNumber = FacetStage.Motions.PhysicsNumber;
using SmallPmd = FacetStage.Motions.SmallPmd;

namespace FacetStage.Tests;

/// <summary>What the user is told when something baked comes into the main window: a motion into a project that would not take its marks, and a project whose swing is in its keys.</summary>
[Collection(GpuCollection.Name)]
public sealed class BakeNoticeTests : IDisposable
{
    private const int Last = 30;
    private const string Baked = "作品_ベイク.pmm", BakedMotion = "作品_振り子_ベイク.vmd";

    /// <summary>As the design has it.</summary>
    private const string IsBaked = "ベイク済みです。体の動きを直しても、揺れは付いてきません。";

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public BakeNoticeTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        Directory.CreateDirectory(In(@"MMD\UserFile\Motion"));
    }

    public void Dispose()
    {
        // One test switches it.
        Speech.Current = Language.Japanese;
        _folder.Dispose();
    }

    private string In(string name) => Path.Combine(_folder.Path, name);

    private PlayerWindow Window(Action<PlayerWindow.Answers>? answers = null) => new(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"), answers: answers);

    /// <summary>"作品.pmm" with two pendulums, and the first of them baked, or both.</summary>
    private void Bake(params int[] models)
    {
        var project = BakerTests.Work(_folder, hasEffects: false);
        var result = new Baker().Run(
            project, BakePlan.Of(project) with { Models = [.. models], Last = Last, Pmm = In(Baked), MotionFolder = _folder.Path }, PlayOptions.Usual, _ => { }, TestContext.Current.CancellationToken, null);
        Assert.Equal((BakeEnd.Done, null), (result.End, result.Error));
    }

    /// <summary>The project before the bake, with its first model to work on, and its physics as wanted.</summary>
    private PlayerWindow Original(PhysicsNumber mode = PhysicsNumber.One)
    {
        BakerTests.Work(_folder, hasEffects: false, mode: mode);
        var window = Window();
        window.Open(In("作品.pmm"));
        window.Do(form => form.Editor.WorkOn(0));
        return window;
    }

    /// <param name="choice">Which button is pressed; null when no question may come.</param>
    /// <param name="hasOtherMarks">Whether the question is to say that other models can swing in another way then.</param>
    private static void Load(PlayerWindow window, string file, int? choice, bool hasOtherMarks = false)
    {
        window.Dialogs.File = file;
        window.Dialogs.Choice = (heading, buttons) =>
        {
            Assert.Equal((Texts.AskOnOffMode, 3), (heading, buttons.Length));
            return choice ?? throw new InvalidOperationException(heading);
        };
        window.Run(Command.LoadMotion);
        window.WaitUntil(form => !form.Editor.IsReading && !form.Notice.Message.Contains("読み込んでいます"));
        window.WaitForPictures(2);
        Assert.Equal(choice is null ? [] : [Texts.AskOnOffMode + Texts.Joined(Texts.MarksDoNotCount, hasOtherMarks ? Texts.OtherMarksCountToo : "")], window.Dialogs.Said);
    }

    private static PmmBoneKey[] SwingOf(PlayerWindow window) => SwingOf(Document(window));

    private static PmmBoneKey[] SwingOf(PmmDocument document, int model = 0) => [.. document.Models[model].Bones[PhysicsKeys.BonesOf(document.Models[model])[0]]];

    private static void IsLoaded(PlayerWindow window)
    {
        Assert.Equal(Enumerable.Range(0, Last + 1), SwingOf(window).Select(key => key.Frame));
        Assert.All(SwingOf(window), key => Assert.True(key.IsPhysicsOff));
        Assert.Equal("モーションデータの読込", window.Get(form => form.Editor.Edit!.UndoName));
    }

    [Fact]
    public void Load_MarkedMotionIntoAlways_Asks()
    {
        Bake(0);
        using var window = Original();
        var before = Document(window);
        Assert.Equal(1, before.Settings.PhysicsMode);
        Load(window, In(BakedMotion), 0);
        Assert.Contains("オン/オフモード", window.Dialogs.Said[0]);
        Assert.Contains("替えますか", window.Dialogs.Said[0]);
        IsLoaded(window);
        Assert.Equal(2, Document(window).Settings.PhysicsMode);
        window.WaitUntil(form => form.Session.Project!.Document.Settings.PhysicsMode == 2);

        // One step for both.
        window.Run(Command.Undo);
        Assert.Equal((1, null), (Document(window).Settings.PhysicsMode, window.Get(form => form.Editor.Edit!.UndoName)));
        Assert.Equal(SwingOf(before), SwingOf(window));
        window.Run(Command.Redo);
        IsLoaded(window);
        Assert.Equal(2, Document(window).Settings.PhysicsMode);
        _gpu.CheckDebugLayer();
    }

    [Fact]
    public void Load_AnswerNo_LoadsOnly()
    {
        Bake(0);
        using var window = Original();
        Load(window, In(BakedMotion), 1);
        IsLoaded(window);
        Assert.Equal(1, Document(window).Settings.PhysicsMode);
        window.Run(Command.Undo);
        Assert.Null(window.Get(form => form.Editor.Edit!.UndoName));
    }

    /// <summary>To close the window is no answer.</summary>
    [Fact]
    public void Load_ChangedMind_LoadsNothing()
    {
        Bake(0);
        using var window = Original();
        var before = Document(window);
        Load(window, In(BakedMotion), 2);
        Assert.Same(before, Document(window));
        Assert.Equal("", window.Get(form => form.Notice.Message));
    }

    /// <summary>What was refused as a whole does not leave the other setting behind.</summary>
    [Fact]
    public void Load_Refused_KeepsTheMode()
    {
        Bake(0);
        using var window = Original();
        window.Do(form => form.Editor.GoTo(KeyEdits.LastFrame - 5));
        var before = Document(window);
        Assert.Equal(KeyEdits.LastFrame - 5, before.Settings.CurrentFrame);
        Load(window, In(BakedMotion), 0);
        Assert.Contains("何も読み込みませんでした", window.Get(form => form.Notice.Message));
        Assert.Same(before, Document(window));
        Assert.Equal((1, null), (before.Settings.PhysicsMode, window.Get(form => form.Editor.Edit!.UndoName)));
    }

    /// <summary>With the other mode the marks of all models count, so another one can stop to swing: that must not come without a word.</summary>
    [Fact]
    public void Load_OtherModelHasMarks_SaysThatItChanges()
    {
        Bake(0);
        using var window = Original();
        window.Do(form => form.Editor.Do("印", document => WithMark(document, 1, isOfPhysics: true)));
        Load(window, In(BakedMotion), 0, hasOtherMarks: true);
        Assert.Contains("ほかのモデル", window.Dialogs.Said[0]);
        Assert.Equal(2, Document(window).Settings.PhysicsMode);
        Assert.True(SwingOf(Document(window), 1)[0].IsPhysicsOff);
    }

    [Theory]
    [InlineData(1, true, true)]
    [InlineData(1, false, false)]
    [InlineData(null, false, false)]
    [InlineData(0, true, false)]
    public void HasMarksElsewhere_OnlyOfPhysicsInOthers(int? model, bool isOfPhysics, bool expected)
    {
        var document = BakerTests.Work(_folder, hasEffects: false).Document;
        Assert.Equal(expected, BakeEdits.HasMarksElsewhere(model is { } its ? WithMark(document, its, isOfPhysics) : document, 0));
    }

    private static PmmDocument WithMark(PmmDocument document, int place, bool isOfPhysics)
    {
        var model = document.Models[place];
        var moved = PhysicsKeys.BonesOf(model);
        var bone = isOfPhysics ? moved[0] : Enumerable.Range(0, model.Bones.Length).First(i => !moved.Contains(i));
        return document with { Models = document.Models.SetItem(place, model with { Bones = model.Bones.SetItem(bone, [model.Bones[bone][0] with { IsPhysicsOff = true }, .. model.Bones[bone].Skip(1)]) }) };
    }

    [Theory]
    [InlineData(PhysicsNumber.Off, true)]
    [InlineData(PhysicsNumber.Two, true)]
    [InlineData(PhysicsNumber.Three, true)]
    [InlineData(PhysicsNumber.One, false)]
    public void Load_OtherModesOrMotions_DoNotAsk(PhysicsNumber mode, bool isMarked)
    {
        Bake(0);
        if (!isMarked)
        {
            var motion = Motion();
            Write(motion with { Bones = [.. motion.Bones.Select(bone => bone with { Keys = [.. bone.Keys.Select(key => Marked(key, false))] })] });
        }

        using var window = Original(mode);
        Load(window, In(BakedMotion), null);
        Assert.Equal((int)mode, Document(window).Settings.PhysicsMode);
        Assert.Equal(Last + 1, SwingOf(window).Length);
        Assert.All(SwingOf(window), key => Assert.Equal(isMarked, key.IsPhysicsOff));
    }

    /// <summary>Only a mark that comes to a bone that physics moves would be lost.</summary>
    [Fact]
    public void NeedsOnOffMode_OnlyForMarksThatCome()
    {
        Bake(0);
        var document = ProjectFiles.Open(In("作品.pmm")).Document;
        var motion = Motion();
        var swing = motion.Bones.Single(bone => bone.Name.Text == SmallPmd.Pendulum);
        Assert.True(Needs(motion));

        // One key is enough, and so is one for a model of another name.
        Assert.True(Needs(motion with { Bones = [swing with { Keys = [Marked(swing.Keys[0], false), swing.Keys[1]] }] }));
        Assert.True(Needs(motion with { ModelName = "他の人" }));
        Assert.False(Needs(motion with { Bones = [swing with { Name = VmdName.ToWrite(SmallPmd.Support, VmdName.TrackSize) }] }));
        Assert.False(Needs(motion with { Bones = [swing with { Name = VmdName.ToWrite("尻尾", VmdName.TrackSize) }] }));
        Assert.False(Needs(motion with { Bones = [] }));

        // Nobody knows which bones these are.
        Assert.False(BakeEdits.NeedsOnOffMode(document with { Models = [.. document.Models.Select(model => model with { Data = null })] }, 0, motion));

        bool Needs(VmdData loaded) => BakeEdits.NeedsOnOffMode(document, 0, loaded);
    }

    /// <summary>In one line, however many models are baked, and beside all that is said otherwise.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(0, 1)]
    public void Open_Baked_SaysSo(params int[] models)
    {
        Bake(models);
        using var window = Window();
        window.Open(In(Baked), notice: IsBaked);
        window.Run(Command.HideModel);
        window.Open(In(Baked), notice: IsBaked + Environment.NewLine + Texts.ModelsAreHidden);
        window.Run(Command.HideModel);
        window.Run(Command.EnglishMode);
        window.Open(In(Baked), notice: "This project is baked. When you change the motion of the body, the swing does not follow it.");
    }

    /// <summary>What cannot come back of a project that was lost is said as before.</summary>
    [Fact]
    public void Open_BakedAndLost_SaysBoth()
    {
        Bake(0, 1);
        using (var window = Window())
        {
            window.Open(In(Baked), notice: IsBaked);
            window.Do(form => form.Editor.WorkOn(0));
            window.Dialogs.Names = question => question.Names with { Model = "Pendulum 2" };
            window.Run(Command.EnglishNames);
            window.Tell(0x11, 0);
            window.Tell(0x16, 1);
            window.WaitForEnd();
        }

        File.WriteAllText(Assert.Single(Directory.GetFiles(In("設定"), "*.models", SearchOption.AllDirectories)), "x");
        using var next = Window(answers => answers.LostWork = LostWorkAnswer.Restore);
        next.WaitUntil(form => form.Editor.CanEdit);
        Assert.Equal([DraftTexts.CopyDamaged, IsBaked], next.Get(form => form.Notice.Message).Split(Environment.NewLine));
    }

    [Fact]
    public void Open_NotBaked_SaysNothing()
    {
        // A key with the mark is not all of the swing.
        var project = BakerTests.Work(_folder, hasEffects: false);
        var model = project.Document.Models[0];
        var bone = PhysicsKeys.BonesOf(model)[0];
        using (var file = File.Create(In("印.pmm")))
        {
            PmmWriter.Write(file, project.Document with
            {
                Models = project.Document.Models.SetItem(0, model with { Bones = model.Bones.SetItem(bone, [model.Bones[bone][0] with { IsPhysicsOff = true }]) }),
            });
        }

        using var window = Window();
        window.Open(In("作品.pmm"));
        window.Open(In("印.pmm"));
        Assert.True(SwingOf(window)[0].IsPhysicsOff);
    }

    private VmdData Motion()
    {
        using var file = File.OpenRead(In(BakedMotion));
        return VmdReader.Read(file);
    }

    private void Write(VmdData motion)
    {
        using var file = File.Create(In(BakedMotion));
        VmdWriter.Write(file, motion);
    }

    private static VmdBoneKey Marked(VmdBoneKey key, bool isOff) => key with { Interpolation = KeyCurves.ToVmdBone([.. Enum.GetValues<BoneCurve>().Select(curve => KeyCurves.Of(key, curve))], isOff) };
}
