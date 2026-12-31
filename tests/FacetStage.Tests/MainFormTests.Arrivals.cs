using System.Diagnostics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>
/// Projects that arrive or leave while something else is going on. Work that was brought back is there only once, in its copy: that goes after a whole save of this very work, or when the
/// user has said about this very work that he does not want it, and never because something else comes.
/// </summary>
public sealed partial class MainFormTests
{
    private const string AboutRestored = "保存しますか a.pmm（自動保存も消える）";

    private string[] Copies => Directory.Exists(AutoSaves) ? Directory.GetFiles(AutoSaves, "*.pmm", SearchOption.AllDirectories) : [];

    /// <summary>The user wants the lost work back, and in the next moment something else happens, while that is still on its way.</summary>
    /// <param name="next">Gets what lets the work come. Without that it comes a second later; it needs a sound for that.</param>
    private PlayerWindow Restoring(Action<MainForm, ManualResetEventSlim> next, string? mmd, Action<PlayerWindow.Answers> answers)
    {
        var comes = new ManualResetEventSlim();
        return new PlayerWindow(_gpu.Gpu, _settings, null, mmd, answers: all =>
        {
            all.LostWork = LostWorkAnswer.Restore;
            all.WhileOpening = () => comes.Wait(1000);
            all.WhileAskedForLostWork = (form, _) => form.BeginInvoke(() =>
            {
                Assert.True(form.Editor.IsOpening);
                next(form, comes);
            });
            answers(all);
        });
    }

    /// <summary>It is in the window, with nothing else on its way.</summary>
    private PlayerWindow Restored(Action<PlayerWindow.Answers>? answers = null)
    {
        var window = Window(answers: all =>
        {
            all.LostWork = LostWorkAnswer.Restore;
            answers?.Invoke(all);
        });
        window.WaitUntil(form => form.Text == "*a.pmm - FacetStage" && !form.Notice.IsWaiting);
        return window;
    }

    /// <summary>For questions of the tests, in the thread of the window: until the lost work is there, but not for ever.</summary>
    private static void LetTheRestoredCome(MainForm form)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(4) && form.Text != "*a.pmm - FacetStage")
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static void Begin(MainForm form, string what, string file)
    {
        switch (what)
        {
            case "open":
                _ = form.Open(file);
                break;
            case "new":
                form.Create();
                break;
            case "drop":
                var e = new DragEventArgs(new DataObject(DataFormats.FileDrop, new[] { file }), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
                typeof(MainForm).GetMethod("OnDragDrop", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(form, [e]);
                break;
            default:
                form.Close();
                break;
        }
    }

    /// <summary>As if the PC stopped: nobody decides anything.</summary>
    private static void EndWithWindows(PlayerWindow window)
    {
        window.Tell(EndSession, 1);
        window.WaitForEnd();
    }

    private void IsOfferedAgain(float x)
    {
        Assert.NotEmpty(Copies);
        using var next = Restored();
        Assert.Equal(x, next.Get(form => MovedTo(form.Editor.Edit!.Document)));
    }

    /// <summary>The next project exists only as the version from before, or its MMD is not known: so there is a question, for as long as the user likes, and the lost work could arrive behind it.</summary>
    [Theory]
    [InlineData("backup")]
    [InlineData("folder")]
    public void Restoring_AQuestionAboutTheNextProject_KeepsTheCopy(string question)
    {
        var (file, next) = (Project(), Project("c"));
        if (question == "backup")
        {
            File.Move(next, next + ".bak");
        }
        else
        {
            // This one lies in an MMD, so only for the other one it has to be asked.
            file = ProjectPlayTests.Write(_folder, @"MMD\a");
            File.Copy(Path.Combine(_folder.Path, "s.wav"), Path.Combine(_mmd, "s.wav"));
        }

        LeaveWork(file, 3);
        var isAnswered = false;
        Action come = () => { };
        using (var window = Restoring((form, comes) =>
        {
            come = () =>
            {
                comes.Set();
                LetTheRestoredCome(form);
                isAnswered = true;
            };
            _ = form.Open(next);
        }, question == "backup" ? _mmd : null, answers =>
        {
            (answers.Yes, answers.Mmd, answers.Save) = (true, _mmd, SaveAnswer.Cancel);
            answers.WhileAskedElse = () => come();
        }))
        {
            window.WaitUntil(form => isAnswered && !form.Notice.IsWaiting && form.Text != "FacetStage");
            Assert.Equal(question == "backup" ? 0 : 1, window.Dialogs.Asked);

            // It was given up before the question, or else the user was asked about it.
            Assert.True(window.Dialogs.Said.Contains(AboutRestored) || !Title(window).Contains("a.pmm"));
            EndWithWindows(window);
        }

        IsOfferedAgain(3);
    }

    /// <summary>The lost work is already drawn, only the window has not heard of it. Whatever the user begins now, he is asked about it. (A drop comes a message later, so after the work.)</summary>
    [Theory]
    [InlineData("open")]
    [InlineData("new")]
    [InlineData("close")]
    public void Restored_InThisMoment_AsksBeforeItGoes(string what)
    {
        var (file, next) = (Project(), Project("c"));
        LeaveWork(file, 3);
        using (var window = Restoring((form, comes) =>
        {
            comes.Set();
            Assert.True(SpinWait.SpinUntil(() => form.Session.Project is not null, PlayerWindow.Patience));
            Assert.Null(form.Editor.Project);
            Begin(form, what, next);
        }, _mmd, answers => answers.Save = SaveAnswer.Cancel))
        {
            window.WaitUntil(form => !form.Notice.IsWaiting && form.Text != "FacetStage");
            Assert.Equal(["自動保存 " + file, AboutRestored], window.Dialogs.Said);
            Assert.Equal("*a.pmm - FacetStage", Title(window));
            EndWithWindows(window);
        }

        IsOfferedAgain(3);
    }

    /// <summary>It is in the window, and something else comes in every way there is.</summary>
    [Theory]
    [InlineData("open")]
    [InlineData("new")]
    [InlineData("drop")]
    [InlineData("close")]
    public void Restored_AsksBeforeItGoes(string what)
    {
        var (file, next) = (Project(), Project("c"));
        LeaveWork(file, 3);
        using (var window = Restored(answers => answers.Save = SaveAnswer.Cancel))
        {
            window.Do(form => Begin(form, what, next));
            window.WaitUntil(_ => window.Dialogs.Said.Contains(AboutRestored));
            window.WaitForPictures(10);
            Assert.Equal("*a.pmm - FacetStage", Title(window));
            EndWithWindows(window);
        }

        IsOfferedAgain(3);
    }

    /// <summary>What is still being read does not come any more when the window closes or the user gives it up; nobody has decided anything about it.</summary>
    [Theory]
    [InlineData("close")]
    [InlineData("give up")]
    [InlineData("open")]
    [InlineData("new")]
    [InlineData("drop")]
    [InlineData("Windows ends")]
    public void Restoring_GivenUp_KeepsTheCopy(string what)
    {
        var (file, next) = (Project(), Project("c"));
        LeaveWork(file, 3);
        using (var window = Restoring((form, _) =>
        {
            if (what == "give up")
            {
                form.Session.GiveUpOpening();
            }
            else if (what != "Windows ends")
            {
                Begin(form, what, next);
            }
        }, _mmd, _ => { }))
        {
            if (what == "Windows ends")
            {
                window.Tell(QueryEnd, 0);
                EndWithWindows(window);
            }
            else if (what == "close")
            {
                window.WaitForEnd();
            }
            else
            {
                window.WaitUntil(form => !form.Notice.IsWaiting);
                Assert.DoesNotContain("a.pmm", Title(window));
            }
        }

        IsOfferedAgain(3);
    }

    /// <summary>保存しない was said because another project was to come. It does not come: so the answer does not count, and the work is asked about again.</summary>
    [Theory]
    [InlineData("fails")]
    [InlineData("given up")]
    public void Restored_NotWanted_ButTheNextOneDoesNotCome(string how)
    {
        var (file, next) = (Project(), Project("c"));
        LeaveWork(file, 3);
        using (var window = Restored())
        {
            if (how == "fails")
            {
                File.WriteAllBytes(next, [1, 2, 3]);
            }

            var goesOn = how == "fails" ? null : window.Stop();
            window.Do(form => _ = form.Open(next));
            if (goesOn is not null)
            {
                window.Do(form => form.Session.GiveUpOpening());
                goesOn.Set();
            }

            window.WaitUntil(form => !form.Notice.IsWaiting && !form.Editor.IsOpening);
            Assert.Equal("*a.pmm - FacetStage", Title(window));
            window.Dialogs.Save = SaveAnswer.Cancel;
            Assert.False(window.TryClose());
            Assert.Equal(["自動保存 " + file, AboutRestored, AboutRestored], window.Dialogs.Said);
            EndWithWindows(window);
        }

        IsOfferedAgain(3);
    }

    /// <summary>
    /// Should a way ever be forgotten on which nobody is asked: the copies are still not taken away. Those of work that was brought back, and those of changes from now.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Replaced_WithoutAnAnswer_KeepsTheCopy(bool isRestored)
    {
        var file = Project();
        if (isRestored)
        {
            LeaveWork(file, 3);
        }

        using (var window = isRestored ? Restored() : Opened(file))
        {
            if (!isRestored)
            {
                MoveBone(window, 3);
            }

            // The changes from now are on the disk as well.
            window.Tell(QueryEnd, 0);
            window.Tell(EndSession, 0);
            Assert.Single(Copies);
            window.Do(form => form.Editor.Take(null));
            Assert.Null(window.Get(form => form.Editor.Project));
        }

        IsOfferedAgain(3);
    }

    /// <summary>保存 fails: neither the work nor its copy goes, and the other project does not come.</summary>
    [Fact]
    public void Restored_SaveFails_KeepsTheCopy()
    {
        var (file, next) = (Project(), Project("c"));
        LeaveWork(file, 3);
        using (var window = Restored(answers => answers.Save = SaveAnswer.Save))
        {
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                window.Do(form => _ = form.Open(next));
                window.WaitForPictures(10);
                Assert.Equal("*a.pmm - FacetStage", Title(window));
                Assert.Contains("保存できませんでした", window.Get(form => form.Notice.Message));
            }

            EndWithWindows(window);
        }

        IsOfferedAgain(3);
    }

    /// <summary>
    /// Windows ends while the question is open, and ends the window; the user can still answer. 保存 saves, and nothing else is touched any more. Nothing is lost by any answer.
    /// </summary>
    [Theory]
    [InlineData("close", nameof(SaveAnswer.Save))]
    [InlineData("close", nameof(SaveAnswer.Discard))]
    [InlineData("close", nameof(SaveAnswer.Cancel))]
    [InlineData("open", nameof(SaveAnswer.Save))]
    [InlineData("open", nameof(SaveAnswer.Discard))]
    public void WindowsEnds_WhileAQuestionIsOpen(string what, string how)
    {
        var (file, next) = (Project(), Project("c"));
        using (var window = Opened(file))
        {
            MoveBone(window, 7);
            window.Dialogs.Save = Enum.Parse<SaveAnswer>(how);
            window.Dialogs.WhileAsked = () =>
            {
                window.Dialogs.WhileAsked = null;
                window.Tell(QueryEnd, 0);
                window.Tell(EndSession, 1);
            };
            window.Do(form => Begin(form, what, next));
            window.WaitForEnd();
            Assert.Equal("保存しますか a.pmm", Assert.Single(window.Dialogs.Said));
        }

        Assert.Equal(how == nameof(SaveAnswer.Save) ? 7 : 0, MovedTo(Read(file)));
        IsOfferedAgain(7);
    }

    /// <summary>Another question after 保存 would stand there without its window: there is none, and the work is offered at the next start.</summary>
    [Fact]
    public void WindowsEnds_NothingElseIsAsked()
    {
        using (var window = Window())
        {
            window.Do(form => form.Create());
            window.WaitUntil(form => form.Text.Contains("新しい作品") && !form.Notice.IsWaiting);
            window.Do(form => form.Editor.Do("キーの登録", (PmmDocument document) => document with { View = document.View with { Width = document.View.Width + 2 } }));
            (window.Dialogs.Save, window.Dialogs.SaveAs) = (SaveAnswer.Save, Path.Combine(_folder.Path, "neu.pmm"));
            window.Dialogs.WhileAsked = () =>
            {
                window.Dialogs.WhileAsked = null;
                window.Tell(QueryEnd, 0);
                window.Tell(EndSession, 1);
            };
            window.Do(form => form.Close());
            window.WaitForEnd();
            Assert.Null(window.Dialogs.ProposedName);
        }

        Assert.Single(Copies);
    }
}
