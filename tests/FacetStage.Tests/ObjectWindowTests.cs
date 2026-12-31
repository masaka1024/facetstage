using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.PanelTests;

namespace FacetStage.Tests;

/// <summary>Loading and removing models and accessories, their orders and 外部親 in the window, by its commands and with its real drawing.</summary>
[Collection(GpuCollection.Name)]
public sealed class ObjectWindowTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public ObjectWindowTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
    }

    public void Dispose() => _folder.Dispose();

    private PlayerWindow Opened(string? project = null, string? mmd = null)
    {
        var window = new PlayerWindow(_gpu.Gpu, Path.Combine(_folder.Path, "設定", "settings.json"), null, mmd ?? Path.Combine(_folder.Path, "MMD"));
        window.Open(project ?? ProjectPlayTests.Write(_folder, "a", hasSound: false));
        return window;
    }

    /// <summary>Until all is read and can be edited again, and a picture has it.</summary>
    private static void Ready(PlayerWindow window)
    {
        window.WaitUntil(form => !form.Editor.IsReading && !form.Notice.Message.Contains("読み込んでいます"));
        window.WaitForPictures(2);
    }

    private static void Load(PlayerWindow window, string file, Command command = Command.LoadModel)
    {
        window.Dialogs.File = file;
        Assert.True(CanRun(window, command));
        window.Run(command);
        Ready(window);
    }

    private static bool CanRun(PlayerWindow window, Command command) => window.Get(form => form.Commands.CanRun(command));

    private static string Notice(PlayerWindow window) => window.Get(form => form.Notice.Message);

    private static (string? Undo, string? Redo, bool IsChanged) Steps(PlayerWindow window) => window.Get(form => (form.Editor.Edit!.UndoName, form.Editor.Edit.RedoName, form.Editor.Edit.IsChanged));

    private static int Shown(PlayerWindow window) => window.Session.Pose!.Models.Length;

    /// <summary>One step each, after the author's comment; the model that comes is worked on, and after a removal the camera. Undo brings it back into the picture, also when its file has gone.</summary>
    [Fact]
    public void Model_ComesAndGoes()
    {
        using var window = Opened();
        var file = _folder.Write("新しい.pmx", File.ReadAllBytes(Path.Combine(_folder.Path, "a.pmx")));
        var before = Document(window);
        Load(window, file);
        var name = ModelLoader.Load(file).Name;
        Assert.Contains(window.Dialogs.Said, said => said.StartsWith($"モデル情報 {name}", StringComparison.Ordinal));
        Assert.Equal((2, 1, false), (Document(window).Models.Length, Document(window).View.SelectedModel, Document(window).View.IsEditingCamera));
        Assert.Equal((Texts.LoadingModel, null, true), Steps(window));
        Assert.Equal(2, Shown(window));
        Assert.Equal(3, window.Get(form => form.Panels.Model.Models.Items.Count));

        window.Run(Command.Undo);
        Ready(window);
        Assert.Same(before, Document(window));
        Assert.Equal((1, false), (Shown(window), Steps(window).IsChanged));
        window.Run(Command.Redo);
        Ready(window);
        Assert.Equal(2, Shown(window));

        // Asked first, with MMD's words but for that it cannot be taken back.
        window.Run(Command.RemoveModel);
        Assert.Equal(2, Document(window).Models.Length);
        Assert.Contains($"モデル：{name}を削除します", window.Dialogs.Said[^1]);
        Assert.DoesNotContain("元に戻す事はできません", window.Dialogs.Said[^1]);
        window.Dialogs.Yes = true;
        window.Run(Command.RemoveModel);
        Ready(window);
        Assert.Equal((1, true, Texts.RemovingModel.ToString()), (Document(window).Models.Length, Document(window).View.IsEditingCamera, Steps(window).Undo));
        Assert.Equal(1, Shown(window));
        Assert.False(CanRun(window, Command.RemoveModel));

        File.Delete(file);
        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal((2, 2), (Document(window).Models.Length, Shown(window)));
        window.WaitUntil(form => form.WarningList.Text.Contains("なくなって"));
        _gpu.CheckDebugLayer();
    }

    /// <summary>Whatever does not work out leaves the project alone and says why.</summary>
    [Fact]
    public void Add_BrokenModel_KeepsTheProject()
    {
        using var window = Opened();
        var before = Document(window);
        var model = Path.Combine(_folder.Path, "a.pmx");
        foreach (var (file, command, reason) in new[]
        {
            (_folder.Write("壊れた.pmx", [.. File.ReadAllBytes(model)[..3000]]), Command.LoadModel, "壊れた.pmx"), (_folder.Write("何か.pmd", "Hallo, ihr alle"u8.ToArray()), Command.LoadModel, "何か.pmd"),
            (Path.Combine(_folder.Path, "ない.pmx"), Command.LoadModel, "ない.pmx"), (PmmFiles.UserFile(@"Accessory\negi.x"), Command.LoadModel, Texts.IsNoModel),
            (_folder.Write("né.pmx", File.ReadAllBytes(model)), Command.LoadModel, "書けない文字"), (_folder.Write("壊れた.x", "xof 0303txt 0032 Mesh {"u8.ToArray()), Command.LoadAccessory, "壊れた.x"),
            (model, Command.LoadAccessory, Texts.IsNoAccessory), (_folder.Write("空.vac", "\r\nない.x\r\n1\r\n0,0,0\r\n0,0,0\r\n\r\n"u8.ToArray()), Command.LoadAccessory, "空.vac"),
        })
        {
            window.Do(form => form.Editor.WorkOn(null));
            Load(window, file, command);
            Assert.Contains(reason, Notice(window));
            Assert.Same(before.Models[0], Document(window).Models.Single());
            Assert.Empty(Document(window).Accessories);
            Assert.False(Steps(window).IsChanged);
            Assert.True(window.Get(form => form.Editor.CanEdit));
        }

        // The user does not want it after he has read what the author says, or has changed his mind before.
        window.Dialogs.TakesModel = false;
        Load(window, model);
        window.Dialogs.File = null;
        window.Run(Command.LoadModel);
        Ready(window);
        Assert.False(Steps(window).IsChanged);
        Assert.Equal("", Notice(window));
    }

    /// <summary>A file of which two accessories have one number, in the window: loading one more, and copying the keys of both, ends nothing.</summary>
    [Fact]
    public void DoubledNumbers_EndNothing()
    {
        var negi = PmmFiles.UserFile(@"Accessory\negi.x");
        var file = ProjectPlayTests.Write(_folder, "a", hasSound: false);
        var document = ModelEdits.AddAccessory(ModelEdits.AddAccessory(PmmFiles.Read(File.ReadAllBytes(file), _ => null), negi), negi);
        document = document with { Accessories = [.. document.Accessories.Select(a => a with { Number = 0 })] };
        using (var stream = File.Create(file))
        {
            PmmWriter.Write(stream, document);
        }

        using var window = Opened(file, PmmFiles.Recording);
        Assert.Equal([0, 0], Document(window).Accessories.Select(a => a.Number));
        Load(window, negi, Command.LoadAccessory);
        Assert.Equal((3, 3), (Document(window).Accessories.Length, window.Session.Project!.Accessories.Length));
        window.Do(form => form.Editor.Select(d => d.Select(new TrackRef(TrackKind.Accessory, 0, 0), 0).Select(new TrackRef(TrackKind.Accessory, 1, 0), 0)));
        window.Run(Command.Copy);
        window.Do(form => form.Editor.GoTo(5));
        window.Run(Command.Paste);
        Assert.Equal([2, 2, 1], Document(window).Accessories.Select(a => a.Keys.Length));
        window.WaitForPictures(2);
    }

    /// <summary>At once, before anything looks for the file, and never that it is not there.</summary>
    [Fact]
    public void Add_FromAShare_SaysWhy()
    {
        using var window = Opened();
        window.Do(form => form.Editor.WorkOn(null));
        foreach (var (file, command) in new[] { (@"\\facetstage.invalid\mmd\miku.pmx", Command.LoadModel), (@"\\facetstage.invalid\mmd\negi.x", Command.LoadAccessory) })
        {
            window.Dialogs.File = file;
            window.Run(command);
            Assert.Contains("ドライブ", Notice(window));
            Assert.DoesNotContain("ありません", Notice(window));
            Assert.False(window.Get(form => form.Editor.IsReading));
        }

        Assert.False(Steps(window).IsChanged);
    }

    /// <summary>What there is to say about a step is still there when its picture has taken its time.</summary>
    [Fact]
    public void Add_WhatIsSaid_StaysWhenThePictureTakesLong()
    {
        const string said = "知らせることがあります。";
        using var window = Opened();
        var file = _folder.Write("新しい.pmx", File.ReadAllBytes(Path.Combine(_folder.Path, "a.pmx")));
        var data = ModelLoader.Load(file);
        using (var stands = window.Stop())
        {
            // As a command does it: first the step, then what there is to say.
            window.Do(form =>
            {
                form.Editor.Do(Texts.LoadingModel, document => ModelEdits.AddModel(document, file, data));
                form.Notice.Tell(said);
            });
            window.WaitUntil(form => form.Notice.Message.Contains(Texts.PreparingFiles));
            Assert.Contains(said, Notice(window));
            stands.Set();
            window.WaitUntil(form => !form.Editor.IsReading);
        }

        Assert.Equal(said, Notice(window));
    }

    /// <summary>A name that a project cannot have costs nothing, as the bone is found again: so nothing is said, and the lists have the names of the model.</summary>
    [Fact]
    public void Add_WithNamesThatShiftJisLacks_SaysNothing()
    {
        using var window = Opened();
        var file = Path.Combine(_folder.Path, "名.pmx");
        var data = FacetStage.Motions.NamesModel.Write();
        File.WriteAllBytes(file, data);
        Load(window, file);
        Assert.Equal("", Notice(window));
        Assert.DoesNotContain("名前", string.Concat(window.Get(form => form.WarningList.Text)));
        var model = Document(window).Models[1];
        Assert.Equal("", model.Name.Text);
        Assert.Contains("名前の試験모델简体とても長い", window.Get(form => form.Panels.Model.Models.Items.Cast<object>().Select(i => i.ToString()).ToArray()));
        Assert.Equal(["aとても長い名前のＩＫ右"], window.Get(form => form.Panels.Model.Iks.Items.Cast<object>().Select(i => i.ToString()).ToArray()));
    }

    /// <summary>When nothing was taken back, nobody says so.</summary>
    [Fact]
    public void Add_ThatCannotBeTakenBack_SaysOnlyWhatIsTrue()
    {
        using var window = Opened();
        var broken = _folder.Write("壊れた.x", "xof 0303txt 0032 Mesh {"u8.ToArray());
        IDisposable? drag = null;
        window.Do(form =>
        {
            // Within a drag no step can be taken back.
            drag = form.Editor.BeginGesture("引く");
            form.Editor.Do("後", document => ModelEdits.AddAccessory(document, broken));
        });
        window.WaitUntil(form => !form.Editor.IsReading);
        Assert.Contains("壊れた.x", Notice(window));
        Assert.DoesNotContain("戻しました", Notice(window));
        Assert.Single(Document(window).Accessories);
        window.Do(_ => drag!.Dispose());
    }

    /// <summary>Where the user had scrolled to and which entry he chose is remembered for a model, not for whichever gets its number.</summary>
    [Fact]
    public void NewModel_WithAnOldNumber_InheritsNothing()
    {
        using var window = Opened(EditRecordings.Get("range_model").PathOf("before.pmm"), PmmFiles.Recording);
        window.Do(form => form.Editor.WorkOn(0));

        // MMD's list does not have it, so only the window remembers it.
        Pick(window, form => form.Side.Timeline.Buttons.Target, "左髪７");
        var file = window.Session.Project!.Models[0].File;
        var old = Document(window);
        window.Dialogs.Yes = true;
        window.Run(Command.RemoveModel);
        Ready(window);
        var without = Document(window);
        Load(window, file);
        Assert.Equal((old.Models[0].Number, old.Models[0].Name), (Document(window).Models[0].Number, Document(window).Models[0].Name));
        Assert.Equal("選択ﾎﾞｰﾝ", window.Get(form => form.Side.Timeline.Buttons.Target.Text));

        // The timeline of the window has room for all rows, so a small one shows how far it was scrolled.
        window.Do(form =>
        {
            using var view = new TimelineView { Size = new System.Drawing.Size(300, 60) };
            view.Show(old, true);
            view.FirstRow = 1;
            Assert.Equal(1, view.FirstRow);
            view.Show(without, true);
            view.Show(form.Editor.Edit!.Document, true);
            Assert.Equal(0, view.FirstRow);
            view.Show(without, true);
            view.Show(old, true);
            Assert.Equal(1, view.FirstRow);
        });
    }

    /// <summary>What the drawing cannot show goes again as if it had never been, and the steps before stay.</summary>
    [Fact]
    public void Add_ThatCannotBeShown_IsTakenBack()
    {
        using var window = Opened();
        window.Do(form => form.Editor.Do("先", document => ModelEdits.Show(document, 0, false)));
        var before = Document(window);
        var broken = _folder.Write("壊れた.x", "xof 0303txt 0032 Mesh {"u8.ToArray());
        window.Do(form => form.Editor.Do("後", document => ModelEdits.AddAccessory(document, broken)));
        Ready(window);
        Assert.Same(before, Document(window));
        Assert.Equal(("先", null, true), Steps(window));
        Assert.Contains("壊れた.x", Notice(window));
        window.Run(Command.Undo);
        Assert.True(Document(window).Models[0].IsVisible);
    }

    /// <summary>As all commands that edit: not while a film plays, and not in the middle of a drag.</summary>
    [Fact]
    public void Commands_AreRefusedWhilePlayingAndDragging()
    {
        Command[] all = [Command.LoadModel, Command.DrawOrder, Command.CalculationOrder, Command.LoadAccessory, Command.RemoveAccessory, Command.EditAccessories];
        Command[] ofModel = [Command.LoadModel, Command.RemoveModel, Command.DrawOrder, Command.CalculationOrder, Command.OuterParent, Command.EditAccessories];
        using var window = Opened();
        window.Do(form => form.Editor.WorkOn(null));
        Load(window, PmmFiles.UserFile(@"Accessory\negi.x"), Command.LoadAccessory);
        foreach (var (model, commands) in new (int?, Command[])[] { (null, all), (0, ofModel) })
        {
            window.Do(form => form.Editor.WorkOn(model));
            Assert.Equal(commands, commands.Where(command => CanRun(window, command)));
            window.Do(form =>
            {
                using var drag = form.Editor.BeginGesture("引く")!;
                Assert.DoesNotContain(commands, form.Commands.CanRun);
            });
            window.Do(form => form.Session.Playback!.Play());
            Assert.DoesNotContain(commands, command => CanRun(window, command));
            window.Do(form => form.Session.Playback!.Halt());
        }

        Assert.False(CanRun(window, Command.LoadAccessory) || CanRun(window, Command.RemoveAccessory));
        window.Run(Command.SwitchMode);
        Assert.False(CanRun(window, Command.RemoveModel) || CanRun(window, Command.OuterParent));
    }

    /// <summary>The project changes, or another one comes, while the window of a file is open: then nothing is loaded into what the user did not mean.</summary>
    [Fact]
    public void Load_IntoAnotherProject_IsLeftOut()
    {
        using var window = Opened();
        window.Dialogs.WhileAskedElse = () => window.Do(form => form.Editor.Do("別の変更", document => ModelEdits.Show(document, 0, false)));
        window.Dialogs.File = Path.Combine(_folder.Path, "a.pmx");
        window.Run(Command.LoadModel);
        Ready(window);
        Assert.Single(Document(window).Models);
        Assert.Equal((Texts.AnsweredForSomethingElse, "別の変更"), (Notice(window), Steps(window).Undo));

        // Another project while it is read.
        window.Dialogs.WhileAskedElse = null;
        window.Run(Command.LoadModel);
        window.Dialogs.Save = SaveAnswer.Discard;
        window.Do(form => _ = form.Open(ProjectPlayTests.Write(_folder, "b", hasSound: false)));
        window.WaitUntil(form => form.Editor.Project?.Name == "b.pmm");
        Ready(window);
        Assert.InRange(Document(window).Models.Length, 1, 1);
        Assert.False(Steps(window).IsChanged);
        Assert.True(window.Get(form => form.Editor.CanEdit));
    }

    /// <summary>With numbers that were half typed for the one, which are not for the other; and the rows that are chosen go with theirs.</summary>
    [Fact]
    public void Accessories_ComeAndGo()
    {
        using var window = Opened(mmd: PmmFiles.Recording);
        window.Do(form => form.Editor.WorkOn(null));
        foreach (var name in new[] { "negi.x", "nekomimi.x", "keitai.x" })
        {
            Load(window, PmmFiles.UserFile(@"Accessory\" + name), Command.LoadAccessory);
        }

        Assert.Equal(["negi.x", "nekomimi.x", "keitai.x"], Document(window).Accessories.Select(a => a.Name.Text));
        Assert.Equal((2, "keitai.x"), window.Get(form => (Document(window).AccessoryPanel.Selected, form.Panels.Accessory.Accessories.Text)));
        // One row stays chosen, and leads to the same accessory afterwards.
        window.Do(form => form.Side.Timeline.View.ClickRow(form.Side.Timeline.View.Rows.Single(row => row.Name.Contains("nekomimi")), isMark: false));
        window.Do(form => form.Editor.Select(document => document with { AccessoryPanel = document.AccessoryPanel with { Selected = 0 } }));
        Type(window, form => form.Panels.Accessory.Scale, "7");
        window.Dialogs.Yes = true;
        var small = Document(window).Accessories[1].Now;
        window.Run(Command.RemoveAccessory);
        Ready(window);
        Assert.Contains("アクセサリ：negi.xを削除します", window.Dialogs.Said[^1]);
        Assert.Equal((2, small), (Document(window).Accessories.Length, Document(window).Accessories[0].Now));
        Assert.Equal(["nekomimi.x"], window.Get(form => form.Side.Timeline.View.Rows.Where(row => row.IsSelected).Select(row => row.Name).ToArray()));
        Assert.Equal(2, window.Session.Project!.Accessories.Length);
        window.Run(Command.Undo);
        Ready(window);
        Assert.Equal(3, window.Session.Project!.Accessories.Length);

        // A .vac says where it hangs. This model has no such bone.
        Load(window, PmmFiles.UserFile(@"Accessory\ネギ(右手).vac"), Command.LoadAccessory);
        Assert.Equal(4, window.Session.Project!.Accessories.Length);
        Assert.EndsWith("negi.x", window.Session.Project.Accessories[3].File);
    }

    /// <summary>The windows for the orders change the project as in the recording orders.</summary>
    [Fact]
    public void Orders_AreSetInTheirWindows()
    {
        var recording = EditRecordings.Get("orders");
        using var window = Opened(recording.PathOf("before.pmm"), PmmFiles.Recording);
        OrderQuestion? asked = null;
        window.Dialogs.Order = question =>
        {
            asked = question;
            return new([(2, question.Names[2]), (0, question.Names[0]), (1, question.Names[1])], 1);
        };
        window.Run(Command.DrawOrder);
        Assert.Equal(("モデル描画順設定", false, null), (asked!.Title, asked.CanRename, asked.BeforeModels));

        // Miku, Neru, Luka were drawn in this order.
        Assert.Equal(["初音ミク", "亞北ネル", "巡音ルカ"], asked.Names);
        Assert.Equal([2, 1, 3], new[] { "初音ミク", "巡音ルカ", "亞北ネル" }.Select(name => Document(window).Models.Single(m => m.Name.Text == name).DrawOrder));
        Assert.True(Document(window).View.IsEditingCamera);
        window.Run(Command.CalculationOrder);
        Assert.Equal(("モデル計算順設定", Texts.ChangingCalculationOrder.ToString()), (asked.Title, Steps(window).Undo));

        window.Dialogs.Order = question =>
        {
            asked = question;
            return new([(2, "葱の束"), (0, question.Names[0]), (1, question.Names[1])], question.BeforeModels!.Value);
        };
        window.Run(Command.EditAccessories);
        Assert.Equal(("アクセサリ設定", true, recording.Before.Settings.FirstAccessoryAfterModels), (asked.Title, asked.CanRename, asked.BeforeModels));
        Assert.Contains("葱の束", Document(window).Accessories.Where(a => a.DrawOrder == 0).Select(a => a.Name.Text));
        window.Dialogs.Order = _ => null;
        var last = Document(window);
        window.Run(Command.EditAccessories);
        Assert.Same(last, Document(window));
        window.WaitForPictures(2);
    }

    /// <summary>
    /// 外部親設定 shows the numbers that MMD showed, and フレーム登録 leaves the bone where it is, while 外親登録 leads it elsewhere (parent_keep).
    /// </summary>
    [Fact]
    public void Parent_KeepsThePlace()
    {
        var recording = EditRecordings.Get("parent_keep");
        using var window = Opened(recording.PathOf("before.pmm"), PmmFiles.Recording);
        var centre = ObjectEditTests.IndexOf(recording.Before, 1, "センター");
        var hand = ObjectEditTests.IndexOf(recording.Before, 0, "左手首");
        window.Do(form => form.Editor.Select(document => KeySelection.Bones(document with { View = document.View with { IsEditingCamera = false, SelectedModel = 1 } }, 1, [centre], SelectMode.Only)));
        var before = Place();
        (string Name, (Vector3 Place, Vector3 Angles)? Hand, (Vector3, Vector3)? None) shown = default;
        var keeps = true;
        window.Dialogs.Parent = question =>
        {
            Assert.Equal(["なし", "地面", "初音ミク", "亞北ネル"], question.Parents.Select(p => p.Name));
            Assert.Equal("ルート", question.Bones[0]);
            Assert.Equal("センター", question.Parents[2].Bones[question.Parents[2].First]);
            Assert.Null(question.Kept(new(0, 2, hand, true)));
            var answer = new ParentAnswer(question.First, 2, hand, keeps);
            shown = (question.Bones[question.First], question.Kept(answer), question.Kept(answer with { Parent = 0, ParentBone = -1 }));
            return answer;
        };
        window.Run(Command.OuterParent);
        Assert.Equal("センター", shown.Name);
        Near(new Vector3(4.874095f, -3.265513f, 4.684842f), shown.Hand!.Value.Place);
        Near(new Vector3(-14.423352f, -6.210630f, -2.191082f), shown.Hand.Value.Angles);
        Near(new Vector3(2, 0.599999f, 1.2f), shown.None!.Value.Item1);
        Near(new Vector3(0, -26.000004f, 0), shown.None.Value.Item2);
        Near(before, Place());
        Assert.Equal((Texts.HangingOnInPlace.ToString(), true), (Steps(window).Undo, Document(window).Models[1].Now.Parents[Document(window).Models[1].ParentableBones.IndexOf(centre)].Parent == new PmmBoneRef(0, hand)));

        window.Run(Command.Undo);
        keeps = false;
        window.Run(Command.OuterParent);
        Assert.True((before - Place()).Length() > 1);

        Vector3 Place()
        {
            var pose = window.Session.PoseOf(Document(window), Patience)!;
            var model = pose.Models.Single(m => m.Index == 1);
            return model.Worlds[model.Places[centre]].Translation;
        }

        static void Near(Vector3 expected, Vector3 actual) => Assert.True((expected - actual).Length() < 0.001f, $"{expected} {actual}");
    }

    /// <summary>新規 asks only when something would be lost, unlike MMD, which always asks. What it makes is what MMD saves then.</summary>
    [Fact]
    public void New_IsWhatMmdSaves()
    {
        using var window = Opened();
        window.Run(Command.New);
        window.WaitUntil(form => form.Editor.Project?.File is null && !form.Editor.IsOpening);
        Assert.Empty(window.Dialogs.Said);
        EditRuleTests.Same(EditRecordings.Get("new_project").After, Document(window), "new");
        window.WaitForPictures(2);

        // It can be filled at once.
        Load(window, Path.Combine(_folder.Path, "a.pmx"));
        Assert.Equal((1, 1), (Document(window).Models.Length, Shown(window)));
        window.Dialogs.Save = SaveAnswer.Cancel;
        window.Dialogs.Said.Clear();
        window.Run(Command.New);
        Assert.Single(window.Dialogs.Said, said => said.StartsWith("保存しますか", StringComparison.Ordinal));
        Assert.Single(Document(window).Models);

        // What was built that way can be saved and opened again.
        var file = window.Dialogs.SaveAs = Path.Combine(_folder.Path, "作った.pmm");
        window.Run(Command.Save);
        Assert.False(Steps(window).IsChanged);
        window.Open(file);
        Assert.Equal((1, 1), (Document(window).Models.Length, Shown(window)));
    }

    /// <summary>The windows themselves, without a project.</summary>
    [Fact]
    public void Windows_GiveWhatIsChosen()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                using var order = new OrderForm(new("題", ["あ", "い", "う"]) { CanRename = true, BeforeModels = 2 });
                Assert.Equal((false, true), (order.Up.Enabled, order.Down.Enabled));
                Click(order.Down);
                Click(order.Down);
                Assert.Equal((2, true, false), (order.List.SelectedIndex, order.Up.Enabled, order.Down.Enabled));
                order.NameBox!.Text = "え";
                order.CountBox!.Value = 1;
                order.List.SelectedIndex = 0;
                Assert.Equal("い", order.NameBox.Text);
                Assert.Equal([(1, "い"), (2, "う"), (0, "え")], order.Answer.Order);
                Assert.Equal(1, order.Answer.BeforeModels);
                using var plain = new OrderForm(new("題", ["あ"]));
                Assert.True(plain is { NameBox: null, CountBox: null, Up.Enabled: false, Down.Enabled: false });

                var question = new ParentQuestion(["ルート", "センター"], 1, [new("なし", [], -1), new("地面", [], -1), new("ミク", ["頭", "センター"], 1)], bone => bone == 1 ? (2, 0) : (0, -1),
                    answer => answer.Bone == 0 ? null : (new Vector3(answer.ParentBone, 2.5f, 0), Vector3.UnitZ));
                using var parent = new ParentForm(question);
                Assert.Equal((1, 2, 0), (parent.Bones.SelectedIndex, parent.Parents.SelectedIndex, parent.ParentBones.SelectedIndex));
                Assert.Equal(["0.000000", "2.500000", "0.000000", "0.000000", "0.000000", "1.000000"], parent.Numbers.Select(box => box.Text));
                parent.Bones.SelectedIndex = 0;
                Assert.Equal((0, false, true, false), (parent.Parents.SelectedIndex, parent.ParentBones.Enabled, parent.HangButton.Enabled, parent.KeepButton.Enabled));
                Assert.All(parent.Numbers, box => Assert.Equal("------", box.Text));
                parent.Parents.SelectedIndex = 2;
                Assert.Equal(new ParentAnswer(0, 2, 1, false), parent.Answer);
                parent.ParentBones.SelectedIndex = 0;
                Assert.Equal(0, parent.Answer.ParentBone);

                using var comment = new CommentForm("名前", "一行目\n二行目\r\n" + new string('あ', 3000));
                Assert.Contains("一行目\r\n二行目\r\n", comment.Controls.OfType<TextBox>().Single().Text);
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    order.Rescale(dpi);
                    plain.Rescale(dpi);
                    parent.Rescale(dpi);
                    comment.Rescale(dpi);
                    foreach (var form in new Form[] { order, plain, parent, comment })
                    {
                        var parts = form.Controls.Cast<Control>().ToArray();
                        Assert.All(parts, part => Assert.True(form.ClientRectangle.Contains(part.Bounds), $"{form.Text} {part.GetType().Name} {part.Text} {part.Bounds} in {form.ClientRectangle}"));
                        Assert.All(parts, part => Assert.DoesNotContain(parts, other => other != part && other.Bounds.IntersectsWith(part.Bounds)));
                        Assert.All(parts.Where(part => part is Button), part => Assert.True(TextRenderer.MeasureText(part.Text, form.Font).Width <= part.Width));
                    }
                }
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);

        // A button of a window that is not shown takes no click but this one.
        static void Click(Button button) => typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(button, [EventArgs.Empty]);
    }
}
