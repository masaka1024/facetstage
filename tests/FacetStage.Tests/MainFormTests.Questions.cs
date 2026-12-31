using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>What the window does while something else is going on: a question is open, a project is on its way, the menu bar has the keys, an error ends the program.</summary>
public sealed partial class MainFormTests
{
    private const int LeftDown = 0x201, LeftUp = 0x202;

    /// <summary>While a question is open: as long as the window waits for a file, but not for ever.</summary>
    private static void LetComeWhatIsOnItsWay(PlayerWindow window)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(3) && !window.Get(form => form.Text.Contains("b.pmm")))
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static void SelectBone(PlayerWindow window) => window.Do(form => form.Editor.Select(document => EditProjects.WithModel(document, 0, model => model with
    {
        Now = model.Now with { Bones = model.Now.Bones.SetItem(0, model.Now.Bones[0] with { IsSelected = true }) },
    })));

    private string TwoModels()
    {
        var (first, second) = (ProjectPlayTests.Write(_folder, "a"), _folder.Write("z.pmx", File.ReadAllBytes(Path.Combine(_folder.Path, "a.pmx"))));
        var project = new Motions.Project
        {
            Models = { new Motions.ProjectModel(Motions.ModelInfo.Load(Path.ChangeExtension(first, ".pmx")), Path.ChangeExtension(first, ".pmx")), new Motions.ProjectModel(Motions.ModelInfo.Load(second), second) },
        };
        return _folder.Write("two.pmm", Motions.PmmWriter.Write(project));
    }

    /// <summary>
    /// The user does not want to save a.pmm and opens b.pmm; while that is being read he closes the window after all, and is asked about a.pmm again. His answer is about that one,
    /// however long he thinks and whatever arrives meanwhile.
    /// </summary>
    [Theory]
    [InlineData(nameof(SaveAnswer.Save))]
    [InlineData(nameof(SaveAnswer.Cancel))]
    public void Question_IsAboutTheProjectThatItNames(string how)
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        MoveBone(window, 7);
        var goesOn = window.Stop();
        window.Do(form =>
        {
            _ = form.Open(other);
            window.Dialogs.Save = Enum.Parse<SaveAnswer>(how);
            window.Dialogs.WhileAsked = () =>
            {
                goesOn.Set();
                LetComeWhatIsOnItsWay(window);
            };
            form.Close();
        });
        window.Dialogs.WhileAsked = null;
        Assert.Equal(["保存しますか a.pmm", "保存しますか a.pmm"], window.Dialogs.Said);
        if (how == nameof(SaveAnswer.Save))
        {
            window.WaitForEnd();
            Assert.Equal(7, MovedTo(Read(file)));
            return;
        }

        // He stays with it, and nothing comes later either.
        window.WaitForPictures(20);
        Assert.Equal(("*a.pmm - FacetStage", 7, false), window.Get(form => (form.Text, MovedTo(form.Editor.Edit!.Document), form.Notice.IsWaiting)));
        MoveBone(window, 8);
        window.Run(Command.Save);
        Assert.Equal(8, MovedTo(Read(file)));
    }

    /// <summary>He wants to save it now, but that fails: then what he said before does not count any more, and the other project must not take its place.</summary>
    [Fact]
    public void SaveFails_WhileAnotherOneIsOpened_ChangesAreStillThere()
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        MoveBone(window, 7);
        var goesOn = window.Stop();
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            window.Do(form =>
            {
                _ = form.Open(other);
                window.Dialogs.Save = SaveAnswer.Save;
                form.Close();
            });
            goesOn.Set();
            Assert.True(window.Get(form => form.Visible));
            window.WaitUntil(form => !form.Editor.IsOpening);
            window.WaitForPictures(20);
            Assert.Equal(("*a.pmm - FacetStage", 7), window.Get(form => (form.Text, MovedTo(form.Editor.Edit!.Document))));
            Assert.Contains("保存できませんでした", window.Get(form => form.Notice.Message));
        }

        window.Close();
        Assert.Equal(7, MovedTo(Read(file)));
    }

    /// <summary>The other project is already drawn, only the window has not heard of it yet. Then it is there, and there is nothing to be asked about the one before, which was let go.</summary>
    [Fact]
    public void Close_WhenTheOtherOneHasJustCome_AsksNothingMore()
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        MoveBone(window, 7);
        var goesOn = window.Stop();
        window.Do(form =>
        {
            _ = form.Open(other);
            goesOn.Set();
            Assert.True(SpinWait.SpinUntil(() => form.Session.Project?.File == other, PlayerWindow.Patience));
            window.Dialogs.Save = SaveAnswer.Save;
            form.Close();
        });
        window.WaitForEnd();
        Assert.Equal("保存しますか a.pmm", Assert.Single(window.Dialogs.Said));
        Assert.Equal((0, 0), (MovedTo(Read(file)), MovedTo(Read(other))));
    }

    /// <summary>The notice of an opening has the button that ends it. That the models are hidden is said when it is over, as the notice has one text alone.</summary>
    [Fact]
    public void Opening_KeepsItsNotice_WhenTheModelsAreHidden()
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        var goesOn = window.Stop();
        var (waits, text, button) = window.Get(form =>
        {
            _ = form.Open(other);
            form.Commands.Run(Command.HideModel);
            return (form.Notice.IsWaiting, form.Notice.Message, form.Notice.Button.Text);
        });
        goesOn.Set();
        Assert.Equal((true, Texts.IsOpening("b.pmm").ToString(), Texts.GiveUpButton), (waits, text, button));
        window.WaitUntil(form => form.Text == "b.pmm - FacetStage" && !form.Notice.IsWaiting);
        Assert.Equal(Texts.ModelsAreHidden, window.Get(form => form.Notice.Message));
    }

    /// <summary>That a switch could not be written down is said when the opening is over, too, if it is still so.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Opening_TellsAfterwards_ThatASwitchWasNotKept(bool staysLocked)
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        window.Run(Command.Antialiasing);
        Assert.Equal("", window.Get(form => form.Notice.Message));
        var before = File.ReadAllText(_settings);
        var locked = File.Open(_settings, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var goesOn = window.Stop();
            Assert.Equal(Texts.IsOpening("b.pmm"), window.Get(form =>
            {
                _ = form.Open(other);
                form.Commands.Run(Command.Translucent);
                form.Commands.Run(Command.HideModel);
                return form.Notice.Message;
            }));
            if (!staysLocked)
            {
                locked.Dispose();
            }

            goesOn.Set();
            window.WaitUntil(form => form.Text == "b.pmm - FacetStage" && !form.Notice.IsWaiting);
            var said = window.Get(form => form.Notice.Message);
            Assert.EndsWith(Texts.ModelsAreHidden, said);
            Assert.Equal(staysLocked, said.StartsWith(Texts.OptionsNotKept(""), StringComparison.Ordinal));
            Assert.Equal(!staysLocked, said == Texts.ModelsAreHidden);
        }
        finally
        {
            locked.Dispose();
        }

        Assert.Equal(staysLocked, File.ReadAllText(_settings) == before);
        Assert.Equal(!staysLocked, new PlayerSettings(_settings).Options.IsTranslucent);

        // Said once; and what was not written is written with the next switch.
        window.Run(Command.Translucent);
        window.Open(file, notice: Texts.ModelsAreHidden);
        Assert.Equal((false, true), (new PlayerSettings(_settings).Options.IsTranslucent, new PlayerSettings(_settings).Options.HidesModels));
    }

    /// <summary>An opening that a question ends says what every other one says when it is over: here it is given up.</summary>
    [Fact]
    public void Opening_EndedByAQuestion_TellsOfHiddenModels()
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        window.Run(Command.HideModel);
        MoveBone(window, 7);
        var goesOn = window.Stop();
        window.Do(form =>
        {
            _ = form.Open(other);
            window.Dialogs.Save = SaveAnswer.Cancel;
            window.Dialogs.WhileAsked = goesOn.Set;
            form.Close();
        });
        window.WaitForPictures(10);
        Assert.Equal(("*a.pmm - FacetStage", Texts.Lines(Texts.OpeningStopped("b.pmm"), Texts.ModelsAreHidden)), window.Get(form => (form.Text, form.Notice.Message)));
    }

    /// <summary>The same when it has come just before the question, which is about itself then: it is made of the copy beside a file that is gone.</summary>
    [Fact]
    public void Opening_ComeBeforeAQuestion_TellsOfHiddenModels()
    {
        var (file, other) = (Project(), Project("b"));
        File.Move(other, other + ProjectSaver.BackupEnding);
        using var window = Opened(file);
        window.Run(Command.HideModel);
        (window.Dialogs.Yes, window.Dialogs.Save) = (true, SaveAnswer.Cancel);
        window.Do(form =>
        {
            _ = form.Open(other);
            Assert.True(SpinWait.SpinUntil(() => form.Session.Project?.File == other, PlayerWindow.Patience));
            form.Close();
        });
        window.WaitForPictures(10);
        Assert.Contains("b.pmm", window.Dialogs.Said[^1]);
        Assert.Equal(("*b.pmm - FacetStage", Texts.ModelsAreHidden.ToString()), window.Get(form => (form.Text, form.Notice.Message)));
    }

    /// <summary>While a question is open nothing else begins: no file that is dropped or was on its way, no key, no second question.</summary>
    [Fact]
    public void Question_NothingElseBeginsMeanwhile()
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        MoveBone(window);
        window.Dialogs.Save = SaveAnswer.Cancel;
        var dropped = DragDropEffects.Copy;
        window.Dialogs.WhileAsked = () =>
        {
            window.Dialogs.WhileAsked = null;
            dropped = window.Drop(other);
            window.Do(form =>
            {
                _ = form.Open(other);
                form.Create();
                form.Close();
            });
            window.Press(form => form.Picture, Keys.Right);
            LetComeWhatIsOnItsWay(window);
        };
        Assert.False(window.TryClose());
        window.WaitForPictures(10);
        Assert.Equal(DragDropEffects.None, dropped);
        Assert.Equal("保存しますか a.pmm", Assert.Single(window.Dialogs.Said));
        Assert.Equal(("*a.pmm - FacetStage", 0, false), window.Get(form => (form.Text, form.Editor.Edit!.Frame, form.Notice.IsWaiting)));
    }

    /// <summary>What would be changed while another project is on its way would be lost with nobody asked: so nothing can be.</summary>
    [Fact]
    public void Opening_NothingCanBeEdited()
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        SelectBone(window);
        var goesOn = window.Stop();
        var (before, after) = window.Get(form =>
        {
            var document = form.Editor.Edit!.Document;
            _ = form.Open(other);
            form.Editor.Do("ボーンの移動", now => PoseEdits.SetBone(now, 0, 0, Vector3.One, Quaternion.Identity));
            form.Commands.Run(Command.Register);
            return (document, form.Editor.Edit!.Document);
        });
        goesOn.Set();
        Assert.Same(before, after);
        window.WaitUntil(form => form.Text == "b.pmm - FacetStage" && !form.Notice.IsWaiting);
        Assert.Empty(window.Dialogs.Said);
    }

    /// <summary>The project is on the disk, its list of effects is not: then it is not saved, and the window stays.</summary>
    [Fact]
    public void Close_OnlyTheEffectsFail_StaysOpen()
    {
        var file = Project();
        _folder.Write("a.emm", "[Effect]\r\nDefault = none\r\n"u8.ToArray());
        using var window = Opened(file);
        MoveBone(window);
        var list = _folder.Write("neu.emm", [1]);
        window.Dialogs.SaveAs = Path.Combine(_folder.Path, "neu.pmm");
        window.Dialogs.Save = SaveAnswer.Save;
        using (File.Open(list, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            window.Run(Command.SaveAs);
            Assert.Contains("neu.emm", window.Get(form => form.Notice.Message));
            Assert.Equal("*neu.pmm - FacetStage", Title(window));
            Assert.Equal(1, MovedTo(Read(window.Dialogs.SaveAs)));
            Assert.False(window.TryClose());

            // And the copy is kept for the next time.
            window.Tell(QueryEnd, 0);
            window.Tell(EndSession, 0);
            Assert.Single(Directory.GetFiles(AutoSaves, "*.pmm", SearchOption.AllDirectories));
        }

        window.Close();
        Assert.Contains("Default", File.ReadAllText(list));
        using var next = Window();
        Assert.Empty(next.Dialogs.Said);
    }

    /// <summary>
    /// The same, but then undo leads back to what was saved before with all of it. On the disk stands the newer state, so what the window has would be lost with the program: there is a copy of it.
    /// </summary>
    [Fact]
    public void Undo_AfterOnlyTheEffectsFailed_KeepsACopy()
    {
        var file = Project();
        _folder.Write("a.emm", "[Effect]\r\nDefault = none\r\n"u8.ToArray());
        using var window = Opened(file);
        MoveBone(window);
        var list = _folder.Write("neu.emm", [1]);
        window.Dialogs.SaveAs = Path.Combine(_folder.Path, "neu.pmm");
        using (File.Open(list, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            window.Run(Command.SaveAs);
            window.Run(Command.Undo);
            Assert.Equal(("*neu.pmm - FacetStage", 0), (Title(window), window.Get(form => MovedTo(form.Editor.Edit!.Document))));
            Assert.Equal(1, MovedTo(Read(window.Dialogs.SaveAs)));
            window.Tell(QueryEnd, 0);
            window.Tell(EndSession, 0);
            Assert.Equal(0, MovedTo(Read(Assert.Single(Directory.GetFiles(AutoSaves, "*.pmm", SearchOption.AllDirectories)))));
        }

        // Saved with all of it there is nothing more to keep.
        window.Run(Command.Save);
        Assert.Equal(("neu.pmm - FacetStage", 0), (Title(window), MovedTo(Read(window.Dialogs.SaveAs))));
        window.Tell(QueryEnd, 0);
        window.Tell(EndSession, 0);
        Assert.Empty(Directory.GetFiles(AutoSaves, "*.pmm", SearchOption.AllDirectories));
    }

    /// <summary>The last edit can be what cannot be drawn, and it cannot be taken back any more: so the window says how the file from before stays as it is. When the graphics card is to blame it does not.</summary>
    [Fact]
    public void ErrorInAPicture_SaysHowToSaveSafely()
    {
        using var window = Opened(Project());
        MoveBone(window);
        window.AtNextPicture((_, _) => throw new InvalidOperationException("Kaputt."));
        window.WaitUntil(form => form.StartText.Length > 0);
        var text = window.Get(form => form.StartText);
        Assert.Contains("名前を付けて保存", text);
        Assert.Contains("別の名前で保存するほうが安全です", text);
        Assert.DoesNotContain("上書き保存", text);
    }

    /// <summary>A project saved in カメラ編 can name a model that it has not: the way to モデル編 leads to the nearest one.</summary>
    [Fact]
    public void SwitchMode_FromAModelThatIsNotThere_FindsOne()
    {
        var file = Project();
        var project = Read(file);
        var written = new MemoryStream();
        PmmWriter.Write(written, project with { View = project.View with { IsEditingCamera = true, SelectedModel = 9 } });
        File.WriteAllBytes(file, written.ToArray());
        using var window = Window();
        window.Open(file);
        Assert.Equal(9, window.Get(form => form.Editor.Edit!.Document.View.SelectedModel));
        window.Run(Command.SwitchMode);
        Assert.Equal((false, 0), window.Get(form => (form.Editor.Edit!.Document.View.IsEditingCamera, form.Editor.Edit.Document.View.SelectedModel)));
        window.Run(Command.SwitchMode);
        Assert.True(window.Get(form => form.Editor.Edit!.Document.View.IsEditingCamera));
    }

    /// <summary>All that means something in the window belongs to the box while the user is in it. Nothing of the project may change, also by Enter.</summary>
    [Fact]
    public void Typing_InABox_ChangesNothing()
    {
        using var window = Opened(Project());
        MoveBone(window);
        SelectBone(window);
        window.Do(form => form.Editor.Select(document => EditProjects.WithModel(document, 0, model => model with
        {
            Bones = model.Bones.SetItem(0, [.. model.Bones[0].Select(key => key with { IsSelected = key.Frame > 0 })]),
        })));
        var before = window.Get(form => form.Editor.Edit!.Document);
        Func<MainForm, NumberBox>[] boxes = [form => form.Side.FrameBox, form => form.Bar.FrameBox, form => form.Head.KeptBox];
        foreach (var box in boxes)
        {
            foreach (var key in new[] { Keys.Enter, Keys.A, Keys.G, Keys.H, Keys.Tab | Keys.Shift, Keys.Left, Keys.Right, Keys.Control | Keys.Z, Keys.Control | Keys.V, Keys.Delete, Keys.Enter })
            {
                window.Do(form => form.Head.KeptBox.Show(5));
                window.Press(box, key);
                Assert.True(ReferenceEquals(before, window.Get(form => form.Editor.Edit!.Document)), $"{key}");
            }

            window.Do(form => box(form).Drop());
        }

        // The same keys do change it from the picture.
        window.Press(form => form.Picture, Keys.Delete);
        Assert.Single(window.Get(form => form.Editor.Edit!.Document.Models[0].Bones[0]));
    }

    /// <summary>After Alt the menu bar has the keys: Enter opens a menu and registers nothing, an arrow goes to the next one and not to the next frame.</summary>
    [Fact]
    public void MenuBar_HasTheKeysItself()
    {
        using var window = Opened(Project());
        MoveBone(window);
        SelectBone(window);
        var before = window.Get(form => form.Editor.Edit!.Document);
        var opened = window.EnterMenuBar();
        Assert.True(window.Get(form => form.Menu.Items[0].Selected));
        window.PressInMenuBar(Keys.Right);
        Assert.True(window.Get(form => form.Menu.Items[1].Selected));
        window.PressInMenuBar(Keys.Enter);
        window.PressInMenuBar(Keys.Delete);
        window.PressInMenuBar(Keys.G);
        Assert.Same(before, window.Get(form => form.Editor.Edit!.Document));
        Assert.Contains("編集(&D)", window.Get(_ => opened.ToArray()));
        window.PressInMenuBar(Keys.Escape);
        window.Press(form => form.Picture, Keys.Right);
        Assert.Equal(1, window.Get(form => form.Editor.Edit!.Frame));
    }

    /// <summary>An error that nobody expects ends the program. What was changed is there the next time.</summary>
    [Fact]
    public void UnexpectedError_KeepsTheChanges()
    {
        var file = Project();
        using (var window = Opened(file))
        {
            MoveBone(window, 5);
            window.Do(form => form.BeginInvoke(() => throw new InvalidOperationException("of the test")));
            Assert.Equal("of the test", Assert.Throws<InvalidOperationException>(() => window.WaitForEnd()).Message);
        }

        Assert.Equal(0, MovedTo(Read(file)));
        using var next = Window(answers: answers => answers.LostWork = LostWorkAnswer.Restore);
        Assert.Equal("自動保存 " + file, Assert.Single(next.Dialogs.Said));
        next.WaitUntil(form => form.Text == "*a.pmm - FacetStage" && !form.Notice.IsWaiting);
        Assert.Equal(5, next.Get(form => MovedTo(form.Editor.Edit!.Document)));
    }

    /// <summary>保存しない counts for work that was brought back, too: it is not offered again and again. The question has said so.</summary>
    [Fact]
    public void LostWork_NotSaved_IsGone()
    {
        var file = Project();
        LeaveWork(file, 3);
        using (var window = Window(answers: answers => answers.LostWork = LostWorkAnswer.Restore))
        {
            window.WaitUntil(form => form.Text == "*a.pmm - FacetStage" && !form.Notice.IsWaiting);
            window.Close();
            Assert.Equal("保存しますか a.pmm（自動保存も消える）", window.Dialogs.Said[^1]);
        }

        using var next = Window();
        Assert.Empty(next.Dialogs.Said);
        Assert.Equal(0, MovedTo(Read(file)));
        Assert.Contains("自動保存", Texts.AskSave("a.pmm", isRestored: true));
        Assert.DoesNotContain("自動保存", Texts.AskSave("a.pmm", isRestored: false));
    }

    /// <summary>The program was started with a project, and the lost work cannot be read: the user hears that, and not that it was brought back.</summary>
    [Fact]
    public void LostWork_CannotBeRestored_IsSaid()
    {
        LeaveWork(Project(), 3);
        using var window = Window(Project("b"), answers =>
        {
            answers.LostWork = LostWorkAnswer.Restore;
            answers.WhileAskedForLostWork = (_, work) => File.WriteAllBytes(work.SavedAs, [1, 2, 3]);
        });
        window.WaitUntil(form => !form.Notice.IsWaiting && form.Notice.Message.Length > 0);
        window.WaitForPictures(0);
        Assert.Contains("「a.pmm」を開けませんでした", window.Get(form => form.Notice.Message));
    }

    /// <summary>As in MMD the light is that of the keys, whatever was saved as that of now; and nobody has changed anything by that.</summary>
    [Fact]
    public void Opened_LightIsThatOfTheKeys()
    {
        var file = Project();
        var document = Read(file);
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document with { LightNow = new PmmLightNow(new Vector3(0.25f, 0.5f, 0.75f), Vector3.UnitX) });
        File.WriteAllBytes(file, stream.ToArray());
        Assert.Equal(0.25f, Read(file).LightNow.Color.X);
        using var window = Opened(file);
        Assert.Equal(new FacetStage.Scene.NowValues(document).Light(0), window.Get(form => form.Editor.Edit!.Document.LightNow));
        Assert.Equal("a.pmm - FacetStage", Title(window));
    }

    /// <summary>Only the arrows alone belong to the slider, and after the mouse all keys mean the project again.</summary>
    [Fact]
    public void Slider_KeepsOnlyItsKeys()
    {
        using var window = Opened(Project());
        window.Press(form => form.Bar.Slider, Keys.Control | Keys.Right);
        Assert.Equal(9000, window.Get(form => form.Editor.Edit!.Frame));
        window.Press(form => form.Bar.Slider, Keys.Left);
        Assert.Equal(8999, window.Get(form => form.Editor.Edit!.Frame));
        window.Do(form => form.ActiveControl = form.Bar.Slider);
        window.Mouse(form => form.Bar.Slider, LeftDown, 1, 60);
        window.Mouse(form => form.Bar.Slider, LeftUp, 0, 60);
        Assert.True(window.Get(form => form.ActiveControl == form.Picture));
    }

    /// <summary>The button of the notice does not keep the keys, neither after the mouse nor when it is gone.</summary>
    [Fact]
    public void NoticeClosed_KeysMeanTheProject()
    {
        using var window = Opened(Project());
        window.Do(form =>
        {
            form.Notice.Tell("a");
            form.ActiveControl = form.Notice.Button;
        });
        window.Do(form => form.Notice.Clear());
        Assert.True(window.Get(form => form.ActiveControl == form.Picture));

        // After the mouse also while it is still there, as it waits for what is given up.
        window.Do(form =>
        {
            form.Notice.Wait("a");
            form.ActiveControl = form.Notice.Button;
        });
        window.Mouse(form => form.Notice.Button, LeftDown, 1, 5);
        window.Mouse(form => form.Notice.Button, LeftUp, 0, 5);
        Assert.True(window.Get(form => form.Notice.Visible && form.ActiveControl == form.Picture));
    }

    /// <summary>The auto-save could not be written, so Windows was asked to wait. As soon as the work is saved there is no reason any more.</summary>
    [Fact]
    public void ShutdownHeldUp_OnlyUntilItIsSaved()
    {
        var file = Project();
        using var window = Opened(file);
        MoveBone(window);
        var inTheWay = _folder.Write(@"設定\AutoSave", [1]);
        Assert.Equal(0, window.Tell(QueryEnd, 0));
        window.Tell(EndSession, 0);
        Assert.True(window.HoldsUpTheEnd);
        File.Delete(inTheWay);
        window.Run(Command.Save);
        Assert.Equal("a.pmm - FacetStage", Title(window));
        Assert.False(window.HoldsUpTheEnd);
    }
}
