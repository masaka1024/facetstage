using System.Reflection;
using System.Text;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using PmmWriter = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>The window of the effects, its log, and 自動更新, in the program itself.</summary>
[Collection(GpuCollection.Name)]
public sealed class EffectFormTests(GpuFixture gpu) : IDisposable
{
    private const string Red = "1, 0, 0", Green = "0, 1, 0", Blue = "0, 0, 1";

    /// <summary>Longer than the renderer waits before it looks at files again, and the watcher needs.</summary>
    private const int Watched = 1500;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>All tabs of the recording: the lines, their marks, their order and their files are those of MME.</summary>
    [Fact]
    public void Form_RowsAsMme()
    {
        var recording = OutputRecordings.Get(OutputRecipes.AssignLook);
        using var window = new PlayerWindow(gpu.Gpu, In("settings.json"), null, PmmFiles.Recording);
        window.Open(recording.PathOf("before.pmm"));
        var form = Show(window);

        // MapA is there twice in MME: that of the effect within the target of another has no tab here.
        window.WaitUntil(_ => form.Tabs.Length > 1);
        Assert.Equal(["main", "MapZ", "MapM", "MapA"], window.Get(_ => form.Tabs));
        foreach (var (tab, file) in new[] { ("main", "窓_行.txt"), ("MapZ", "窓_行_MapZ.txt"), ("MapM", "窓_行_MapM.txt"), ("MapA", "窓_行_MapA.txt") })
        {
            window.Do(_ => form.Tab = tab);
            Assert.Equal(Recorded(recording.PathOf(file)), window.Get(_ => Lines(form)));
        }

        // Unfolded, with an effect for the whole object. The numbers and names of the materials are those of MME.
        window.Do(_ =>
        {
            form.Tab = "main";
            Assert.Equal("Main Render Target", form.Description);
            form.ChooseRows([2]);
            form.Do(EffectAction.Expand);
        });
        var red = recording.PathOf("before.pmm").Replace(Path.Combine("assign_look", "before.pmm"), Path.Combine("部品", "red.fx"), StringComparison.Ordinal);
        Choose(window, form, red, 2);
        Assert.Equal(Recorded(recording.PathOf("窓_展開.txt")), window.Get(_ => Lines(form)));

        // Below it all is as in MME, but for ツール and OK.
        Assert.Equal(["ファイル(&F)", "編集(&E)"], window.Get(_ => form.Bar.Items.Cast<ToolStripItem>().Select(item => item.Text)));
        Assert.Equal(["ファイル選択(&F)", "解除(&N)", "非表示/表示(&H)", "default設定でリセット(&R)", "-", "サブセット展開(&E)"], window.Get(_ => form.Context.Items.Cast<ToolStripItem>().Select(NameOf)));
        Assert.Equal(["設定を読込(&O)", "設定を保存(&S)", "-", "モデル単位で設定読込(&M)", "モデル単位で設定保存(&N)", "-", "閉じる(&C)"],
            window.Get(_ => ((ToolStripMenuItem)form.Bar.Items[0]).DropDownItems.Cast<ToolStripItem>().Select(NameOf)));

        static string? NameOf(ToolStripItem item) => item is ToolStripSeparator ? "-" : item.Text;
    }

    [Fact]
    public void Form_TabsComeAndGo()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        Write("a.fx", EffectEditTests.Fills(Red, EffectEditTests.MapOfMain));
        using var window = Opened(file);
        var form = Show(window);
        window.WaitUntil(_ => form.Tabs.Length == 2);
        window.Do(_ => form.Tab = "Map");
        Assert.Equal(("m", "self=hide; *=main_default;"), window.Get(_ => (form.Description, form.LineOf(0).Effect.Trim())));
        Assert.False(window.Get(_ => { form.ChooseRows([0]); return form.CanDo(EffectAction.ChooseFile); }));

        // Without its owner the target is none.
        window.Do(_ => form.Say(""));
        Edit(window, form, "main", EffectAction.Remove, 1);
        window.WaitUntil(_ => form.Tabs.Length == 1);
        window.Do(form => form.Editor.Undo());
        window.WaitUntil(_ => form.Tabs.Length == 2);

        // The tab that is shown goes: Main comes, and says why.
        window.Do(_ => form.Tab = "Map");
        window.Run(Command.UseEffects);
        window.WaitUntil(_ => form.Tabs.Length == 1);
        Assert.Equal("main", window.Get(_ => form.Tab));
        Assert.Equal(Texts.TabHasGone("Map", usesEffects: false), window.Get(_ => form.About));
        window.Run(Command.UseEffects);
        window.WaitUntil(_ => form.Tabs.Length == 2);
    }

    [Fact]
    public void Form_ManyRows_OneUndo()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1), ("c.pmd", 8));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(_ => { form.ChooseRows([3]); form.Do(EffectAction.Expand); });
        var before = window.Get(_ => Lines(form));

        // Two objects and two single materials.
        Choose(window, form, red, 1, 2, 5, 7);
        Assert.Equal([1, 2, 5, 7], Having(window, form, "red.fx"));
        Edit(window, form, "main", EffectAction.Toggle, 1, 2, 5);
        Assert.Equal([1, 2, 5], window.Get(_ => form.Rows.Index().Where(row => form.LineOf(row.Index).IsShown == false).Select(row => row.Index).ToArray()));
        Assert.Equal([1, 2, 5], window.Get(_ => form.List.Chosen));

        Undo(window, form);
        Assert.Equal([1, 2, 5, 7], Having(window, form, "red.fx"));
        Assert.DoesNotContain(window.Get(_ => Lines(form)), line => line.StartsWith("Off", StringComparison.Ordinal));
        Undo(window, form);
        Assert.Equal(before, window.Get(_ => Lines(form)));
        Assert.Null(window.Get(f => f.Editor.Edit!.UndoName));

        // A click on the mark of one that is not chosen is for that alone, and does not choose it.
        window.Do(_ => form.ChooseRows([1, 2]));
        ClickMark(window, form, 3);
        window.WaitUntil(_ => form.LineOf(3).IsShown == false);
        Assert.Equal([1, 2], window.Get(_ => form.List.Chosen));
        Assert.True(window.Get(_ => form.LineOf(1).IsShown));

        // On one that is chosen it is for all of them.
        ClickMark(window, form, 2);
        window.WaitUntil(_ => form.LineOf(1).IsShown == false && form.LineOf(2).IsShown == false);
        Assert.Empty(window.Dialogs.Said);
    }

    [Fact]
    public void Form_TwoSameModels()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1), ("a.pmd", 1));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        Assert.Equal(["(default)", "a.pmd (1)", "b.pmd", "a.pmd (3)"], window.Get(_ => form.Rows.Select(row => row.Text)));
        Choose(window, form, red, 3);
        Assert.Equal([3], Having(window, form, "red.fx"));
        window.Do(_ => Key(form, Keys.Control | Keys.A));
        Assert.Equal([0, 1, 2, 3], window.Get(_ => form.List.Chosen));
        window.Do(_ => form.ChooseRows([0, 1, 3]));
        Assert.Equal([0, 1, 3], window.Get(_ => form.List.Chosen));
    }

    [Fact]
    public void Form_DropOnRow()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(_ => form.ChooseRows([1]));
        Assert.Equal(DragDropEffects.None, Drop(window, form, 2, Path.Combine(_folder.Path, "b.pmd")));
        Assert.Equal(DragDropEffects.Copy, Drop(window, form, 2, Path.Combine(_folder.Path, "b.pmd"), red));
        window.WaitUntil(_ => form.LineOf(2).Effect == red);

        // Only that line, whatever is chosen.
        Assert.Equal([2], Having(window, form, "red.fx"));
        Assert.Equal((255, 0, 0), Color(window));

        // Nothing is taken where nothing can be changed.
        window.Run(Command.Play);
        window.WaitUntil(_ => window.Playback.IsPlaying);
        Assert.Equal(DragDropEffects.None, Drop(window, form, 1, red));
        Assert.False(window.Get(_ => form.CanDo(EffectAction.ChooseFile)));
        window.Run(Command.Play);
        window.WaitUntil(_ => form.CanDo(EffectAction.ChooseFile));
    }

    [Fact]
    public void Form_ExpandedStaysAfterUndo()
    {
        var file = Project(("a.pmd", 8), ("b.pmd", 8));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(_ => { form.ChooseRows([2]); form.Do(EffectAction.Expand); form.ChooseRows([4]); });
        Assert.Equal(11, window.Get(_ => form.Rows.Length));

        // The other model goes: what is unfolded and chosen stays with its model, not with its place.
        window.Do(f => f.Editor.Do("消す", (PmmDocument d) => ModelEdits.RemoveModel(d, 0)));
        window.WaitUntil(f => form.Rows.Length == 10 && f.Editor.CanEdit);
        Assert.Equal("  |-- 1: 材質1", window.Get(_ => form.Chosen.Single().Text));
        window.Do(f => f.Editor.Do("消す", (PmmDocument d) => ModelEdits.RemoveModel(d, 0)));
        window.WaitUntil(f => form.Rows.Length == 1 && f.Editor.CanEdit);
        window.Do(f => f.Editor.Undo());
        window.WaitUntil(f => form.Rows.Length == 10 && f.Editor.CanEdit);

        // Ctrl+Z in the window is that of the project.
        window.Do(_ => Key(form, Keys.Control | Keys.Z));
        window.WaitUntil(f => form.Rows.Length == 11 && f.Editor.CanEdit);
        Assert.Equal(["(default)", "a.pmd", "b.pmd"], window.Get(_ => form.Rows.Where(row => row.Material is null).Select(row => row.Text)));
        window.Do(_ => Key(form, Keys.Control | Keys.Y));
        window.WaitUntil(f => form.Rows.Length == 10 && f.Editor.CanEdit);

        // Another project has nothing of it.
        window.Do(_ => Key(form, Keys.Control | Keys.S));
        window.Open(Project("other", ("a.pmd", 8), ("b.pmd", 8)));
        window.WaitUntil(_ => form.Rows.Length == 3);

        // Esc closes the window, and what the drawing says then finds none.
        window.Do(_ => Key(form, Keys.Escape));
        Assert.Empty(window.Get(f => f.OwnedForms));
        window.Run(Command.UpdateEffects);
        window.WaitForPictures(3);
        form = Show(window);
        Assert.Equal(3, window.Get(_ => form.Rows.Length));
    }

    /// <summary>The order is that of drawing and not of the names, and there is no head of a column to click.</summary>
    [Fact]
    public void Form_SortsNothingByItself()
    {
        var file = Project(("z.pmd", 1), ("a.pmd", 12), ("m.pmd", 1));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(_ => { form.ChooseRows([2]); form.Do(EffectAction.Expand); });
        Assert.Equal(["z.pmd", "a.pmd", .. Enumerable.Range(0, 12).Select(i => $"  {(i < 11 ? "|" : "`")}-- {i}: 材質{i}"), "m.pmd"], window.Get(_ => form.Rows.Skip(1).Select(row => row.Text)));
        Assert.Equal(ColumnHeaderStyle.Nonclickable, window.Get(_ => form.List.HeaderStyle));
        Assert.Equal(SortOrder.None, window.Get(_ => form.List.Sorting));
    }

    [Fact]
    public void Form_BrokenEffect_ShowsWhy()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        var broken = Write("broken.fx", FxScene.Vs + "\nfloat4 ps() : COLOR0 { return nothing; }\ntechnique T < string MMDPass = \"object\"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }\n"
            + "technique Ss < string MMDPass = \"object_ss\"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }");
        using var window = Opened(file);
        var form = Show(window);
        Choose(window, form, broken, 2);
        window.WaitUntil(_ => form.LineOf(2).IsBroken);
        var (item, about) = window.Get(_ => (form.List.ItemOf(2).SubItems[1].Text, form.About));
        Assert.StartsWith(Texts.CannotUseMark, item);
        Assert.StartsWith(broken + Environment.NewLine, about);
        Assert.True(about.Length > broken.Length + 10, about);
        Assert.False(window.Get(_ => form.LineOf(1).IsBroken));

        // The log has it too, with the file. After it is mended all is well.
        var log = ShowLog(window);
        window.WaitUntil(_ => log.Entries.Length > 0);
        Assert.Contains(window.Get(_ => log.Entries), entry => entry.Note.File == broken);
        Write("broken.fx", EffectEditTests.Fills(Green));
        window.Do(_ => form.UpdateButton.PerformClick());
        window.WaitUntil(_ => !form.LineOf(2).IsBroken);
        Assert.Equal((0, 255, 0), Color(window));
    }

    /// <summary>設定を保存 and 設定を読込, and the same for one model.</summary>
    [Fact]
    public void Form_SavesAndLoads()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        Choose(window, form, red, 1);
        window.Dialogs.SaveFile = Path.Combine(_folder.Path, "all.emm");
        window.Do(_ => form.Do(EffectAction.SaveAll));
        window.Dialogs.SaveFile = Path.Combine(_folder.Path, "one.emd");
        window.Do(_ => form.Do(EffectAction.SaveObject));
        Assert.Equal(["p.emm", "a.emd"], window.Dialogs.FileQuestions.TakeLast(2).Select(q => q.Name));
        Edit(window, form, "main", EffectAction.Remove, 1);
        Assert.Empty(Having(window, form, "red.fx"));

        window.Dialogs.File = Path.Combine(_folder.Path, "all.emm");
        window.Do(_ => form.Do(EffectAction.LoadAll));
        window.WaitUntil(_ => form.LineOf(1).Effect == red);
        Undo(window, form);
        Assert.Empty(Having(window, form, "red.fx"));

        window.Dialogs.File = Path.Combine(_folder.Path, "one.emd");
        window.Do(_ => { form.ChooseRows([2]); form.Do(EffectAction.LoadObject); });
        window.WaitUntil(_ => form.LineOf(2).Effect == red);

        // Only for a whole object, and only for one.
        Assert.Equal((false, false), window.Get(_ => { form.ChooseRows([1, 2]); var two = form.CanDo(EffectAction.LoadObject); form.ChooseRows([0]); return (two, form.CanDo(EffectAction.SaveObject)); }));

        // What cannot be read changes nothing, and the window says why.
        window.Dialogs.File = Write("bad.emm", "nothing");
        var before = window.Get(_ => Lines(form));
        window.Do(_ => form.Do(EffectAction.LoadAll));
        window.WaitUntil(f => form.About.Length > 0 && f.Editor.CanEdit);
        Assert.Contains("bad.emm", window.Get(_ => form.About));
        Assert.Equal(before, window.Get(_ => Lines(form)));

        // What a list says of a target that nobody has is left out, and the window says so.
        window.Dialogs.File = Write("lost.emm", PmmWriter.Bytes("[Info]\r\nVersion = 3\r\n\r\n[Object]\r\nPmd1 = a.pmd\r\nPmd2 = b.pmd\r\nPmd9 = gone.pmd\r\n\r\n[Effect]\r\nPmd1 = red.fx\r\n\r\n[Effect@Gone]\r\nOwner = Pmd9\r\nPmd1 = none\r\n\r\n"));
        window.Do(_ => form.Do(EffectAction.LoadAll));
        window.WaitUntil(_ => form.About.Contains("gone.pmd", StringComparison.Ordinal));
        Assert.Equal([1], Having(window, form, "red.fx"));
    }

    /// <summary>設定を保存 over the list of the project itself: it was not another program, and the one from before is kept. What another program does is still told, with the list and with the project.</summary>
    [Fact]
    public void Form_SavesTheListOfTheProject_AsksOnlyForOthers()
    {
        var (file, list) = (Project(("a.pmd", 1), ("b.pmd", 1)), Path.Combine(_folder.Path, "p.emm"));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        Choose(window, form, red, 1);
        window.Run(Command.Save);
        var before = File.ReadAllBytes(list);
        Choose(window, form, red, 2);
        window.Dialogs.SaveFile = list;
        window.Do(_ => form.Do(EffectAction.SaveAll));
        Assert.Equal(before, File.ReadAllBytes(list + ".bak"));
        Assert.NotEqual(before, File.ReadAllBytes(list));
        Edit(window, form, "main", EffectAction.Remove, 1);
        window.Run(Command.Save);
        Assert.Empty(window.Dialogs.Said);
        Assert.False(window.Get(f => f.Editor.Project!.IsUnsaved));

        // Really another program: the list.
        File.AppendAllText(list, "\r\n");
        Edit(window, form, "main", EffectAction.Remove, 2);
        window.Run(Command.Save);
        Assert.Contains("p.emm", Assert.Single(window.Dialogs.Said));
        Assert.Contains("別のプログラム", window.Dialogs.Said[0]);
        Assert.True(window.Get(f => f.Editor.Project!.IsUnsaved));
        window.Dialogs.Said.Clear();

        // 設定を保存 does not take that away without a word either.
        var others = File.ReadAllBytes(list);
        window.Do(_ => form.Do(EffectAction.SaveAll));
        Assert.Contains("p.emm", Assert.Single(window.Dialogs.Said));
        Assert.Equal(others, File.ReadAllBytes(list));
        window.Dialogs.Yes = true;
        window.Do(_ => form.Do(EffectAction.SaveAll));
        Assert.Equal(others, File.ReadAllBytes(list + ".bak"));
        window.Dialogs.Yes = false;
        window.Dialogs.Said.Clear();

        // The project, which 設定を保存 knows nothing about.
        var other = File.ReadAllBytes(file);
        File.WriteAllBytes(file, [.. other, 0]);
        window.Do(f => f.Editor.Do("ボーンの移動", document => PoseEdits.SetBone(document, 0, 0, new System.Numerics.Vector3(1, 0, 0), System.Numerics.Quaternion.Identity)));
        window.Do(_ => form.Do(EffectAction.SaveAll));
        window.Run(Command.Save);
        Assert.Contains(window.Dialogs.Said, said => said.Contains("p.pmm", StringComparison.Ordinal) && said.Contains("別のプログラム", StringComparison.Ordinal));
        Assert.Equal(other.Length + 1, new FileInfo(file).Length);
    }

    /// <summary>A question stops only the window that it belongs to. This one stands beside it, and must not change what the question is about.</summary>
    [Fact]
    public void Form_WhileAsked_ChangesNothing()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        Choose(window, form, red, 1);
        var saved = File.ReadAllBytes(file);
        var (asked, can) = (0, Array.Empty<EffectAction>());
        var dropped = DragDropEffects.Copy;
        window.Dialogs.Save = SaveAnswer.Cancel;
        window.Dialogs.File = red;
        window.Dialogs.SaveFile = Path.Combine(_folder.Path, "all.emm");
        window.Dialogs.WhileAsked = () =>
        {
            asked++;
            form.ChooseRows([1]);
            can = [.. Enum.GetValues<EffectAction>().Where(form.CanDo)];
            Assert.All(form.Controls.OfType<Button>().Concat(form.Controls.OfType<GroupBox>().SelectMany(box => box.Controls.OfType<Button>())).Where(button => button != form.UpdateButton && button.Text != Texts.CloseButton), button => button.PerformClick());
            foreach (var key in new[] { Keys.Enter, Keys.Space, Keys.Control | Keys.Z, Keys.Control | Keys.S, Keys.Control | Keys.Shift | Keys.E })
            {
                Key(form, key);
            }

            var line = form.List.GetItemRect(1);
            var x = Enumerable.Range(line.Left, 40).First(x => form.List.HitTest(x, line.Top + (line.Height / 2)).Location == ListViewHitTestLocations.StateImage);
            PlayerWindow.Send(Message.Create(form.List.Handle, 0x201, 1, ((line.Top + (line.Height / 2)) << 16) | (x + 3)));
            dropped = Drop(form, 2, red);

            // What was let go just before the question comes only now.
            Application.DoEvents();
        };
        var before = window.Get(f => f.Editor.Edit!.Effects);
        window.Do(f =>
        {
            Assert.Equal(DragDropEffects.Copy, Drop(form, 2, red));
            f.Commands.Run(Command.New);
        });
        window.Dialogs.WhileAsked = null;
        Settle(window);
        Assert.Equal((1, DragDropEffects.None), (asked, dropped));
        Assert.Equal([EffectAction.Close, EffectAction.Expand], can);
        Assert.Same(before, window.Get(f => f.Editor.Edit!.Effects));
        Assert.True(window.Get(f => f.Editor.Project!.IsUnsaved));
        Assert.True(window.Get(f => f.Session.Options.UsesEffects));
        Assert.Equal(saved, File.ReadAllBytes(file));
        Assert.False(File.Exists(window.Dialogs.SaveFile));

        // Afterwards all is as before.
        Choose(window, form, red, 2);
        Assert.Equal([1, 2], Having(window, form, "red.fx"));
    }

    /// <summary>The (default) of the main screen is for whoever has nothing of its own.</summary>
    [Fact]
    public void Form_DefaultAndReset()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        var own = Write("a.fx", EffectEditTests.Fills(Red));
        var green = Write("green.fx", EffectEditTests.Fills(Green));
        using var window = Opened(file);
        var form = Show(window);
        Choose(window, form, green, 0, 1);

        // What is there already stays as it is.
        Assert.Equal([0, 1], Having(window, form, "green.fx"));
        Assert.Equal((false, false), window.Get(_ => { form.ChooseRows([0]); return (form.CanDo(EffectAction.Reset), form.CanDo(EffectAction.Toggle)); }));
        Edit(window, form, "main", EffectAction.Reset, 1);
        Assert.Equal(own, window.Get(_ => form.LineOf(1).Effect));
    }

    /// <summary>Small and large, and at several scalings, nothing lies on anything else or outside.</summary>
    [Fact]
    public void Form_FitsAtEveryScaling()
    {
        var file = Project(("a.pmd", 1));
        using var window = Opened(file);
        Form[] forms = [Show(window), ShowLog(window)];
        window.Do(_ =>
        {
            foreach (var form in forms.Cast<BesideForm>())
            {
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    form.Rescale(dpi);
                    foreach (var size in new[] { form.MinimumSize, form.MinimumSize + new System.Drawing.Size(300, 200) })
                    {
                        form.Size = size;
                        var parts = form.Controls.Cast<Control>().Where(part => form is not EffectForm || part is not (EffectListView or Label)).ToArray();
                        Assert.All(parts, part => Assert.True(form.ClientRectangle.Contains(part.Bounds) && part.Height > 0, $"{dpi} {form.Text}: {part.GetType().Name} {part.Text} {part.Bounds} / {form.ClientSize}"));
                        Assert.All(parts.SelectMany((one, i) => parts.Skip(i + 1).Select(other => (one, other))), pair =>
                            Assert.False(pair.one.Bounds.IntersectsWith(pair.other.Bounds), $"{dpi} {form.Text}: {pair.one.Text} {pair.one.Bounds} / {pair.other.Text} {pair.other.Bounds}"));
                        if (form is EffectForm effects)
                        {
                            Assert.True(effects.List.Height > 60 * dpi / 96, $"{dpi}: {effects.List.Bounds}");

                            // It lies on the page of the tab, and not below it.
                            Assert.Same(effects.List, effects.GetChildAtPoint(effects.List.Bounds.Location + (effects.List.Size / 2)));
                            Assert.False(effects.List.Columns[1].Width < 100 * dpi / 96);
                        }
                    }
                }
            }
        });
    }

    /// <summary>The columns fill the list and no more, however many lines there are and however large it is, so that there is nothing to scroll sideways.</summary>
    [Fact]
    public void Form_Columns_FillTheList()
    {
        var file = Project(("a.pmd", 12));
        using var window = Opened(file);
        var (form, log) = (Show(window), ShowLog(window));
        window.Do(_ =>
        {
            var list = form.List;
            Fits(list, hasMore: false);
            foreach (var dpi in new[] { 96, 144, 192 })
            {
                form.Rescale(dpi);
                form.Size = form.MinimumSize;
                Fits(list, hasMore: false);
                form.ChooseRows([1]);
                form.Do(EffectAction.Expand);
                Fits(list, hasMore: true);
                form.Width += 157;
                Fits(list, hasMore: true);

                // So high that all lines have room, as far as Windows lets it, and back.
                form.ClientSize = new System.Drawing.Size(form.ClientSize.Width, 4000);
                Fits(list, hasMore: false);
                form.Size = form.MinimumSize;
                Fits(list, hasMore: true);
                form.ChooseRows([1]);
                form.Do(EffectAction.Expand);
                Fits(list, hasMore: false);
            }
        });

        // The log gets its lines while it is open.
        window.Do(_ => Fits(log.List, hasMore: false));
        window.Do(_ =>
        {
            for (var i = 0; i < 100; i++)
            {
                log.Log.Add(new EffectNote("a.fx", i, "理由"));
            }
        });
        window.WaitUntil(_ => log.Entries.Length >= 100);
        window.Do(_ =>
        {
            Fits(log.List, hasMore: true);
            log.Width += 157;
            Fits(log.List, hasMore: true);
            log.Controls.OfType<Button>().Single(b => b.Text == Texts.ClearLogButton).PerformClick();
        });
        window.WaitUntil(_ => log.Entries.Length == 0);
        window.Do(_ => Fits(log.List, hasMore: false));
    }

    /// <summary>A width that the user has chosen stays; the last column gets what is left, as long as it was not chosen itself.</summary>
    [Fact]
    public void Form_ColumnOfTheUser_Stays()
    {
        var file = Project(("a.pmd", 40));
        using var window = Opened(file);
        var (form, log) = (Show(window), ShowLog(window));
        window.Do(_ =>
        {
            form.Rescale(96);
            log.Rescale(96);
            foreach (var list in new[] { form.List, log.List })
            {
                Drag(list, 0, 111);
                Assert.Equal(111, list.Columns[0].Width);
                Fits(list, hasMore: false);
            }

            form.ChooseRows([1]);
            form.Do(EffectAction.Expand);
            Assert.Equal(111, form.List.Columns[0].Width);
            Fits(form.List, hasMore: true);
            foreach (Form each in new Form[] { form, log })
            {
                each.Width += 90;
            }

            Assert.Equal((111, 111), (form.List.Columns[0].Width, log.List.Columns[0].Width));
            Fits(form.List, hasMore: true);
            Fits(log.List, hasMore: false);

            // Another screen: as large as before for the eye.
            form.Rescale(192);
            Assert.Equal(222, form.List.Columns[0].Width);
            Fits(form.List, hasMore: true);
            form.Rescale(96);
            Assert.Equal(111, form.List.Columns[0].Width);

            // The last one too: then nothing changes by itself any more.
            Drag(form.List, 1, 700);
            form.ChooseRows([1]);
            form.Do(EffectAction.Expand);
            form.Width += 50;
            Assert.Equal((111, 700), (form.List.Columns[0].Width, form.List.Columns[1].Width));
        });

        // As the header does it with the mouse.
        static void Drag(ListView list, int column, int width)
        {
            const int setColumnWidth = 0x1000 + 30;
            PlayerWindow.Send(Message.Create(list.Handle, setColumnWidth, column, width));
        }
    }

    /// <param name="hasMore">More lines than have room, and with them the bar at the right.</param>
    private static void Fits(ListView list, bool hasMore)
    {
        const int style = -16, sideways = 0x100000, upAndDown = 0x200000;
        var bars = GetWindowLongW(list.Handle, style);
        var widths = list.Columns.Cast<ColumnHeader>().Select(column => column.Width).ToArray();
        Assert.True((bars & upAndDown) != 0 == hasMore, $"{list.VirtualListSize} lines in {list.ClientSize}");
        Assert.True((bars & sideways) == 0 && widths.Sum() == list.ClientSize.Width, $"{string.Join("+", widths)} in {list.ClientSize}, {list.DeviceDpi}, sideways {bars & sideways:x}");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint window, int index);

    /// <summary>The effect, a file that it includes and a picture that it reads: none is read again until 全て更新.</summary>
    [Fact]
    public void AutoUpdate_Off_KeepsThePicture()
    {
        var file = Project(("a.pmd", 1));
        Write("a.fx", "#include \"c.fxsub\"\n" + EffectEditTests.Fills("COLOR"));
        Write("c.fxsub", $"#define COLOR {Red}\n");
        using var window = Opened(file);
        Assert.Equal((255, 0, 0), Color(window));
        Assert.True(window.Get(f => f.Menu.ItemOf(Command.RefreshEffects).Enabled));
        window.Run(Command.RefreshEffects);
        window.WaitForPictures(3);
        Write("c.fxsub", $"#define COLOR {Green}\n");
        Thread.Sleep(Watched);
        window.WaitForPictures(5);
        Assert.Equal((255, 0, 0), Color(window));
        window.Run(Command.UpdateEffects);
        Until(window, (0, 255, 0));

        Write("a.fx", EffectEditTests.Fills(Blue));
        Thread.Sleep(Watched);
        window.WaitForPictures(5);
        Assert.Equal((0, 255, 0), Color(window));
        window.Run(Command.UpdateEffects);
        Until(window, (0, 0, 255));

        // The texture, too.
        _folder.Write("t.bmp", Bmp(255, 0, 0));
        Write("a.fx", Textured);
        window.Run(Command.UpdateEffects);
        Until(window, (255, 0, 0));
        _folder.Write("t.bmp", Bmp(0, 255, 0));
        Thread.Sleep(Watched);
        window.WaitForPictures(5);
        Assert.Equal((255, 0, 0), Color(window));
        window.Run(Command.UpdateEffects);
        Until(window, (0, 255, 0));
    }

    /// <summary>What has changed while it was off comes when it is on again. And the switch is as it was the next time.</summary>
    [Fact]
    public void AutoUpdate_BackOn_TakesTheNewFile()
    {
        var file = Project(("a.pmd", 1));
        Write("a.fx", EffectEditTests.Fills(Red));
        using (var window = Opened(file))
        {
            Assert.True(window.Get(f => f.Menu.ItemOf(Command.RefreshEffects).Checked || Checked(f)));
            window.Run(Command.RefreshEffects);
            window.WaitForPictures(3);
            Write("a.fx", EffectEditTests.Fills(Green));
            Thread.Sleep(Watched);
            Assert.Equal((255, 0, 0), Color(window));
            window.Run(Command.RefreshEffects);
            Until(window, (0, 255, 0));
            Write("a.fx", EffectEditTests.Fills(Blue));
            Until(window, (0, 0, 255));
            window.Run(Command.RefreshEffects);
        }

        using var next = Opened(file);
        Assert.False(next.Session.FollowsEffectFiles);
        Assert.False(next.Get(Checked));

        static bool Checked(MainForm form)
        {
            form.Menu.Show(form.Editor.Edit);
            return form.Menu.ItemOf(Command.RefreshEffects).Checked;
        }
    }

    /// <summary>A picture that an effect reads and that was good: on it comes, off it does not, and on again it does.</summary>
    [Fact]
    public void AutoUpdate_Picture_ComesOnlyWhenItIsOn()
    {
        var file = Project(("a.pmd", 1));
        _folder.Write("t.bmp", Bmp(255, 0, 0));
        Write("a.fx", Textured);
        using var window = Opened(file);
        Assert.Equal((255, 0, 0), Color(window));
        _folder.Write("t.bmp", Bmp(0, 255, 0));
        Until(window, (0, 255, 0));

        window.Run(Command.RefreshEffects);
        window.WaitForPictures(3);
        _folder.Write("t.bmp", Bmp(0, 0, 255));
        Thread.Sleep(Watched);
        window.WaitForPictures(5);
        Assert.Equal((0, 255, 0), Color(window));
        window.Run(Command.RefreshEffects);
        Until(window, (0, 0, 255));
    }

    /// <summary>Somebody writes it slowly, and then puts something there that is none: the one from before stays.</summary>
    [Fact]
    public void AutoUpdate_HalfAPicture_KeepsTheOldOne()
    {
        var file = Project(("a.pmd", 1));
        var picture = _folder.Write("t.bmp", Bmp(255, 0, 0));
        Write("a.fx", Textured);
        using var window = Opened(file);
        var log = ShowLog(window);
        Assert.Equal((255, 0, 0), Color(window));
        var bytes = Bmp(0, 255, 0);
        using (var writer = new FileStream(picture, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            writer.Write(bytes.AsSpan(0, 30));
            writer.Flush(flushToDisk: true);
            Thread.Sleep(Watched);
            Assert.Equal((255, 0, 0), Color(window));
            Assert.Empty(window.Get(_ => log.Entries));
            writer.Write(bytes.AsSpan(30));
        }

        Until(window, (0, 255, 0));
        Write("t.bmp", "no picture");
        window.WaitUntil(_ => log.Entries.Length > 0);
        Assert.Equal((0, 255, 0), Color(window));
        var entry = Assert.Single(window.Get(_ => log.Entries));
        Assert.Equal(picture, entry.Note.File);
        Assert.Contains("前の絵", entry.Note.Reason);

        // Once and not with every look.
        Thread.Sleep(Watched);
        Assert.Equal(1, Assert.Single(window.Get(_ => log.Entries)).Count);
        _folder.Write("t.bmp", Bmp(0, 0, 255));
        Until(window, (0, 0, 255));
    }

    /// <summary>An effect in use is saved with a fault: it is drawn as before, which the line says until the file is good again.</summary>
    [Fact]
    public void Form_SavedBroken_SaysThatTheOldOneIsShown()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        Choose(window, form, red, 1);
        window.Do(_ => form.ChooseRows([1]));
        var changes = 0;
        window.Session.TargetsChanged += () => Interlocked.Increment(ref changes);
        Write("red.fx", EffectEditTests.Fills("nothing"));
        window.WaitUntil(_ => Shown(1).StartsWith(Texts.KeptMark, StringComparison.Ordinal));
        Assert.Equal((255, 0, 0), Color(window));
        Assert.StartsWith(red + Environment.NewLine, window.Get(_ => form.About));
        Assert.Contains("nothing", window.Get(_ => form.About));
        Assert.DoesNotContain(Texts.KeptMark, window.Get(_ => Shown(2)));

        // One word for it, however often it is looked at or saved with the same fault.
        window.WaitForPictures(5);
        Assert.Equal(1, Volatile.Read(ref changes));
        Write("red.fx", EffectEditTests.Fills("nothing"));
        Thread.Sleep(Watched);
        window.WaitForPictures(5);
        Assert.Equal(1, Volatile.Read(ref changes));

        Write("red.fx", EffectEditTests.Fills(Green));
        Until(window, (0, 255, 0));
        window.WaitUntil(_ => !Shown(1).Contains(Texts.KeptMark, StringComparison.Ordinal));
        Assert.Equal(red, window.Get(_ => form.About));
        Assert.Equal(2, Volatile.Read(ref changes));

        string Shown(int row) => form.List.ItemOf(row).SubItems[1].Text;
    }

    /// <summary>What was left out of a list, and why the tab has gone: both are news.</summary>
    [Fact]
    public void Form_ListTakesTheTab_BothAreSaid()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        var map = Write("map.fx", EffectEditTests.Fills(Red, EffectEditTests.MapOfMain));
        using var window = Opened(file);
        var form = Show(window);
        Choose(window, form, map, 1);
        window.WaitUntil(_ => form.Tabs.Length == 2);
        window.Do(_ => form.Tab = "Map");
        window.Dialogs.File = Write("list.emm", PmmWriter.Bytes("[Info]\r\nVersion = 3\r\n\r\n[Object]\r\nPmd1 = a.pmd\r\nPmd2 = b.pmd\r\nPmd9 = gone.pmd\r\n\r\n[Effect]\r\nPmd1 = none\r\nPmd9 = none\r\n\r\n"));
        window.Do(_ => form.Do(EffectAction.LoadAll));
        window.WaitUntil(f => form.Tabs.Length == 1 && f.Editor.CanEdit);
        Settle(window);
        Assert.Contains("gone.pmd", window.Get(_ => form.About));
        Assert.Contains(Texts.TabHasGone("Map", usesEffects: true), window.Get(_ => form.About));
    }

    /// <summary>What was said of an earlier edit does not stand where the next one has something to say.</summary>
    [Fact]
    public void Form_NewEdit_TakesAwayTheOldWord()
    {
        var file = Project(("a.pmd", 1));
        var broken = Write("broken.fx", EffectEditTests.Fills("nothing"));
        using var window = Opened(file);
        var form = Show(window);
        window.Dialogs.SaveFile = Path.Combine(_folder.Path, "all.emm");
        window.Dialogs.File = broken;
        window.Do(_ => { form.ChooseRows([1]); form.Do(EffectAction.SaveAll); });
        Assert.Contains("all.emm", window.Get(_ => form.About));
        window.Do(_ => form.Do(EffectAction.ChooseFile));
        window.WaitUntil(_ => form.LineOf(1).IsBroken);
        Settle(window);
        Assert.Contains("nothing", window.Get(_ => form.About));

        window.Do(_ => { form.Say("old"); Key(form, Keys.Control | Keys.Z); });
        Assert.DoesNotContain("old", window.Get(_ => form.About));
        Settle(window);
        window.Do(_ => form.Say("old"));
        ClickMark(window, form, 1);
        Assert.DoesNotContain("old", window.Get(_ => form.About));
    }

    /// <summary>It counts where it was let go, also when another tab is shown before it is done.</summary>
    [Fact]
    public void Form_Drop_StaysInItsTab()
    {
        var file = Project(("a.pmd", 1), ("b.pmd", 1));
        Write("a.fx", EffectEditTests.Fills(Red, EffectEditTests.MapOfMain));
        var green = Write("green.fx", EffectEditTests.Fills(Green));
        using var window = Opened(file);
        var form = Show(window);
        window.WaitUntil(_ => form.Tabs.Length == 2);
        window.Do(f =>
        {
            form.Tab = "Map";
            Assert.Equal(DragDropEffects.Copy, Drop(form, 2, green));
            form.Tab = "main";
        });
        window.WaitUntil(f => f.Editor.Edit!.UndoName is not null && f.Editor.CanEdit);
        Settle(window);
        Assert.Empty(Having(window, form, "green.fx"));
        window.Do(_ => form.Tab = "Map");
        Assert.Equal([2], Having(window, form, "green.fx"));
    }

    [Fact]
    public void Form_FoldedObject_TellsOfItsMaterials()
    {
        var file = Project(("a.pmd", 3), ("b.pmd", 3));
        var broken = Write("broken.fx", EffectEditTests.Fills("nothing"));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(_ => { form.ChooseRows([1]); form.Do(EffectAction.Expand); });
        Choose(window, form, broken, 3);
        window.WaitUntil(_ => form.LineOf(3).IsBroken);
        Assert.DoesNotContain(Texts.MaterialMark, window.Get(_ => form.List.ItemOf(1).SubItems[1].Text));
        window.Do(_ => { form.ChooseRows([1]); form.Do(EffectAction.Expand); });
        Assert.StartsWith(Texts.MaterialMark, window.Get(_ => form.List.ItemOf(1).SubItems[1].Text));
        Assert.Contains("材質1", window.Get(_ => form.About));
        Assert.Contains("nothing", window.Get(_ => form.About));
        Assert.DoesNotContain(Texts.MaterialMark, window.Get(_ => form.List.ItemOf(2).SubItems[1].Text));
    }

    /// <summary>The next model gets the number of one that has gone, and nothing else of it.</summary>
    [Fact]
    public void Form_NumberUsedAgain_IsAnotherModel()
    {
        var file = Project(("a.pmd", 3), ("b.pmd", 3));
        var other = _folder.Write("c.pmd", SmallPmd.WriteMany(3));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(_ => { form.ChooseRows([1]); form.Do(EffectAction.Expand); });
        window.Do(f => f.Editor.Do("消す", (PmmDocument d) => ModelEdits.RemoveModel(d, 0)));
        window.WaitUntil(f => form.Rows.Length == 2 && f.Editor.CanEdit);
        window.Do(f => f.Editor.Do("読む", (PmmDocument d) => ModelEdits.AddModel(d, other, ModelLoader.Load(other))));
        window.WaitUntil(f => form.Rows.Any(row => row.Text == "c.pmd") && f.Editor.CanEdit);
        Assert.Equal(["(default)", "b.pmd", "c.pmd"], window.Get(_ => form.Rows.Select(row => row.Text)));

        // And the first one is as it was when it comes back.
        Undo(window, form);
        Undo(window, form);
        window.WaitUntil(_ => form.Rows.Length == 6);
    }

    /// <summary>With another order of drawing the lines move, and what is chosen and unfolded goes with its model.</summary>
    [Fact]
    public void Form_OtherOrder_KeepsWhatIsChosen()
    {
        var file = Project(("a.pmd", 3), ("b.pmd", 1), ("a.pmd", 3));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(_ => { form.ChooseRows([3]); form.Do(EffectAction.Expand); form.ChooseRows([5]); });
        var key = window.Get(_ => form.Chosen.Single().Key);
        window.Do(f => f.Editor.Do("順", (PmmDocument d) => ModelEdits.SetDrawOrder(d, [2, 1, 0])));
        window.WaitUntil(_ => form.Rows[1].Object == key.Item1);
        Assert.Equal(3, Assert.Single(window.Get(_ => form.List.Chosen)));
        Assert.Equal(key, window.Get(_ => form.Chosen.Single().Key));
        window.Dialogs.File = red;
        window.Do(_ => form.Do(EffectAction.ChooseFile));
        window.WaitUntil(f => f.Editor.CanEdit && form.LineOf(3).Effect == red);
        Assert.Equal([3], Having(window, form, "red.fx"));
    }

    /// <summary>While something is dragged in the main window nothing here can be changed, and after it all can.</summary>
    [Fact]
    public void Form_WhileDragging_IsGrey()
    {
        var file = Project(("a.pmd", 1));
        var red = Write("red.fx", EffectEditTests.Fills(Red));
        using var window = Opened(file);
        var form = Show(window);
        window.Do(f =>
        {
            form.ChooseRows([1]);
            var item = form.Context.Items[0];
            Assert.True(item.Enabled);
            using (f.Editor.BeginGesture("ドラッグ"))
            {
                f.Commands.Refresh();
                Assert.False(item.Enabled || form.CanDo(EffectAction.Toggle) || form.CanDo(EffectAction.LoadAll));
                Assert.Equal(DragDropEffects.None, Drop(form, 1, red));
            }

            Assert.True(item.Enabled);
        });
    }

    /// <summary>The project goes because it cannot be drawn, or the graphics card does: the window stands there empty, and shows the next project.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Form_ProjectLost_IsEmpty(bool isCard)
    {
        var file = Project(("a.pmd", 1));
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var warp = Gpu.Create(debug: true, warp: true);
        using var window = new PlayerWindow(isCard ? warp : gpu.Gpu, In("settings.json"), null, _folder.Path);
        window.Open(file);
        var form = Show(window);
        for (var i = 0; i < 3 && window.Get(f => f.Editor.Project is not null); i++)
        {
            window.AtNextPicture((own, _) =>
            {
                if (!isCard)
                {
                    throw new InvalidOperationException("test");
                }

                own.Flush();
                using var device = own.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>();
                device.RemoveDevice();
            });
            Thread.Sleep(Watched);
        }

        window.WaitUntil(f => f.StartText.Length > 0 && form.Rows.IsEmpty);
        Assert.Equal((Texts.NoProjectForEffects, false), window.Get(_ => (form.About, form.CanDo(EffectAction.LoadAll))));
        window.Do(f => f.Notice.Clear());
        window.Open(file);
        window.WaitUntil(_ => form.Rows.Length == 2);
    }

    /// <summary>Two faults that come by turns: each is one entry with its number of times.</summary>
    [Fact]
    public void Log_TakingTurns_FillsNothing()
    {
        var time = new DateTime(2026, 1, 2, 3, 4, 5);
        var log = new EffectLog(() => time);
        log.Add(new EffectNote("other.fx", 1, "先の物"));
        for (var i = 0; i < 2000; i++)
        {
            time = time.AddSeconds(1);
            log.Add(new EffectNote("a.fx", (i % 3) + 1, "理由"));
        }

        Assert.Equal([("other.fx", 1, 1), ("a.fx", 3, 666), ("a.fx", 1, 667), ("a.fx", 2, 667)], log.Entries.Select(e => (e.Note.File, e.Note.Line, e.Count)));
        Assert.Equal(time, log.Entries[^1].Time);
    }

    [Fact]
    public void Log_KeepsAThousand()
    {
        var time = new DateTime(2026, 1, 2, 3, 4, 5);
        var log = new EffectLog(() => time);
        for (var i = 0; i < EffectLog.Most + 5; i++)
        {
            log.Add(new EffectNote(@"C:\x\a.fx", i, "理由"));
        }

        Assert.Equal((EffectLog.Most, 5, EffectLog.Most + 4), (log.Entries.Length, log.Entries[0].Note.Line, log.Entries[^1].Note.Line));

        // What comes again is counted, and pushes nothing out.
        time = time.AddMinutes(1);
        log.Add(log.Entries[^1].Note);
        log.Add(log.Entries[^1].Note);
        Assert.Equal((EffectLog.Most, 5), (log.Entries.Length, log.Entries[0].Note.Line));
        Assert.Equal((time, 3), (log.Entries[^1].Time, log.Entries[^1].Count));
        Assert.Equal("2026-01-02 03:05:05\tC:\\x\\a.fx\t1004\t理由（3回）", Texts.LogLine(log.Entries[^1]));

        // From many threads at once.
        log.Clear();
        Assert.Empty(log.Entries);
        Parallel.For(0, 4000, i => log.Add(new EffectNote("a.fx", i, "理由")));
        Assert.Equal(EffectLog.Most, log.Entries.Length);
    }

    /// <summary>The window: what is copied, cleared, and that it is not the list of the warnings.</summary>
    [Fact]
    public void Log_CopiesAndClears()
    {
        var file = Project(("a.pmd", 1));
        var broken = Write("a.fx", EffectEditTests.Fills(Red) + "\nfloat4 x = ;");
        using var window = Opened(file);
        var log = ShowLog(window);
        window.WaitUntil(_ => log.Entries.Length > 0);
        string? copied = null;
        window.Do(_ =>
        {
            log.SetClipboard = text => copied = text;
            log.Copy();
        });
        var lines = copied!.Split(Environment.NewLine);
        Assert.Equal(window.Get(_ => log.Entries.Length), lines.Length);
        Assert.Contains(lines, line => line.Split('\t') is [_, var name, var number, { Length: > 0 }] && name == broken && int.Parse(number, null) > 1);
        window.Do(_ => log.Controls.OfType<Button>().Single(b => b.Text == Texts.ClearLogButton).PerformClick());
        window.WaitUntil(_ => log.Entries.Length == 0);
        Assert.Equal(Texts.NothingInLog, window.Get(_ => log.About));
    }

    [Fact]
    public void Menu_EffectIsNotGrey()
    {
        using var window = Opened(Project(("a.pmd", 1)));
        window.Do(form =>
        {
            form.Menu.Show(form.Editor.Edit);
            foreach (var command in new[] { Command.AssignEffects, Command.RefreshEffects, Command.EffectLog, Command.UseEffects, Command.UpdateEffects })
            {
                Assert.True(form.Menu.ItemOf(command).Enabled, $"{command}");
                Assert.True(string.IsNullOrEmpty(form.Menu.ItemOf(command).ToolTipText));
            }
        });

        // Once for each, however often it is wanted.
        var (first, log) = (Show(window), ShowLog(window));
        Assert.Same(first, Show(window));
        Assert.Same(log, ShowLog(window));
        Assert.Equal(2, window.Get(form => form.OwnedForms.Length));
        Assert.False(window.HasFocus);

        // The whole program ends with both open.
    }

    private const string Textured = "texture2D Tex < string ResourceName = \"t.bmp\"; >;\nsampler S = sampler_state { texture = <Tex>; };\n" + FxScene.Vs + FxScene.ScreenVs + """
        float4 ps() : COLOR0 { return float4(tex2D(S, 0.5).rgb, 1); }
        technique T < string MMDPass = "object"; > { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); } }
        technique Ss < string MMDPass = "object_ss"; > { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); } }
        """;

    /// <summary>One colour, 2x2 pixels with 24 bits.</summary>
    private static byte[] Bmp(byte r, byte g, byte b)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("BM"u8);
        foreach (var value in new[] { 70, 0, 54, 40, 2, 2, 1 | (24 << 16), 0, 16, 0, 0, 0, 0 })
        {
            w.Write(value);
        }

        for (var row = 0; row < 2; row++)
        {
            w.Write([b, g, r, b, g, r, 0, 0]);
        }

        w.Flush();
        return stream.ToArray();
    }

    private string In(string name) => Path.Combine(_folder.Path, name);

    private string Write(string name, string text) => _folder.Write(name, Encoding.UTF8.GetBytes(text));

    private string Write(string name, byte[] bytes) => _folder.Write(name, bytes);

    private string Project(params (string Name, int Materials)[] models) => Project("p", models);

    private string Project(string name, params (string Name, int Materials)[] models) => Project(_folder, name, models);

    internal static string Project(TempFolder folder, string name, params (string Name, int Materials)[] models)
    {
        var project = new Motions.Project();
        foreach (var (model, materials) in models)
        {
            var file = folder.Write(model, SmallPmd.WriteMany(materials));
            project.Models.Add(new ProjectModel(ModelInfo.Load(file), file));
        }

        // Something to play.
        var first = project.Models[0];
        first.Bone(first.Info.Bones[0], new BoneKey(0, default, System.Numerics.Quaternion.Identity), new BoneKey(9000, default, System.Numerics.Quaternion.Identity));
        return folder.Write(name + ".pmm", PmmWriter.Write(project));
    }

    private PlayerWindow Opened(string file)
    {
        var window = new PlayerWindow(gpu.Gpu, In("settings.json"), null, _folder.Path);
        window.Open(file);
        return window;
    }

    internal static EffectForm Show(PlayerWindow window)
    {
        window.Run(Command.AssignEffects);
        var form = window.Get(f => f.OwnedForms.OfType<EffectForm>().Single());
        window.WaitUntil(_ => form.Rows.Length > 0);
        return form;
    }

    private static EffectLogForm ShowLog(PlayerWindow window)
    {
        window.Run(Command.EffectLog);
        return window.Get(f => f.OwnedForms.OfType<EffectLogForm>().Single());
    }

    /// <summary>
    /// A line got the focus while an arrow key was down. Then Windows Forms wants to hide a tip while it takes the list apart, and for that makes its window once more: without columns.
    /// </summary>
    [Theory]
    [InlineData("effects", true)]
    [InlineData("effects", false)]
    [InlineData("log", true)]
    [InlineData("log", false)]
    public void Lists_CloseAfterAnArrowKey(string kind, bool isMainClosed)
    {
        using var window = new PlayerWindow(gpu.Gpu, Path.Combine(_folder.Path, "settings.json"), null, _folder.Path);
        window.Open(Project(_folder, "p", ("a.pmd", 3), ("b.pmd", 3)));
        Form form = kind == "log" ? ShowLog(window) : Show(window);
        var list = window.Get(_ => (form as EffectLogForm)?.List ?? ((EffectForm)form).List);
        if (form is EffectLogForm log)
        {
            window.Do(_ => log.Log.Add(new EffectNote("a.fx", 1, "x")));
            window.WaitUntil(_ => log.Entries.Length > 0);
        }

        window.Hold(Keys.Down);
        window.Do(_ => list.Items[0].Focused = true);

        // The tip of a line comes after a moment.
        Thread.Sleep(1500);
        if (isMainClosed)
        {
            window.Close();
        }
        else
        {
            window.Do(_ => form.Close());
            Assert.True(window.Get(_ => form.IsDisposed));
        }
    }

    /// <summary>ファイル選択 for these lines, until it is done.</summary>
    private static void Choose(PlayerWindow window, EffectForm form, string file, params int[] rows)
    {
        window.Dialogs.File = file;
        Edit(window, form, window.Get(_ => form.Tab), EffectAction.ChooseFile, rows);
    }

    /// <summary>Does it for these lines, and waits until the window has heard of it.</summary>
    private static void Edit(PlayerWindow window, EffectForm form, string tab, EffectAction action, params int[] rows)
    {
        var effects = window.Get(f => f.Editor.Edit!.Effects);
        window.Do(_ =>
        {
            form.Tab = tab;
            form.ChooseRows(rows);
            Assert.True(form.CanDo(action), $"{action}");
            form.Do(action);
        });
        window.WaitUntil(f => f.Editor.CanEdit && !ReferenceEquals(f.Editor.Edit!.Effects, effects));
        Settle(window);
    }

    private static void Undo(PlayerWindow window, EffectForm form)
    {
        window.Do(_ => Key(form, Keys.Control | Keys.Z));
        window.WaitUntil(f => f.Editor.CanEdit);
        Settle(window);
    }

    /// <summary>The next pictures have told what they had, and the window has heard it.</summary>
    private static void Settle(PlayerWindow window)
    {
        window.WaitForPictures(3);
        window.Do(_ => { });
    }

    /// <summary>What Windows Forms does with a key before a control gets it.</summary>
    private static void Key(EffectForm form, Keys key)
    {
        form.ActiveControl = form.List;
        object[] arguments = [Message.Create(form.Handle, 0x100, (nint)(key & Keys.KeyCode), 0), key];
        Assert.True((bool)typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, arguments)!);
    }

    private static void ClickMark(PlayerWindow window, EffectForm form, int row) => window.Do(_ =>
    {
        var line = form.List.GetItemRect(row);
        var x = Enumerable.Range(line.Left, 40).First(x => form.List.HitTest(x, line.Top + (line.Height / 2)).Location == ListViewHitTestLocations.StateImage);
        PlayerWindow.Send(Message.Create(form.List.Handle, 0x201, 1, ((line.Top + (line.Height / 2)) << 16) | (x + 3)));
    });

    private static DragDropEffects Drop(PlayerWindow window, EffectForm form, int row, params string[] files) => window.Get(_ => Drop(form, row, files));

    private static DragDropEffects Drop(EffectForm form, int row, params string[] files)
    {
        var line = form.List.GetItemRect(row);
        var place = form.List.PointToScreen(new System.Drawing.Point(line.Left + 60, line.Top + (line.Height / 2)));
        var e = new DragEventArgs(new DataObject(DataFormats.FileDrop, files), 0, place.X, place.Y, DragDropEffects.Copy, DragDropEffects.None);
        Call("OnDragOver");
        if (e.Effect != DragDropEffects.None)
        {
            Call("OnDragDrop");
        }

        return e.Effect;

        void Call(string name) => typeof(Control).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form.List, [e]);
    }

    private static int[] Having(PlayerWindow window, EffectForm form, string file) =>
        window.Get(_ => form.Rows.Index().Where(row => Path.GetFileName(form.LineOf(row.Index).Effect) == file).Select(row => row.Index).ToArray());

    /// <summary>The mark, the name and the file of each line; of a file only the name, as each PC has its own folders.</summary>
    private static string[] Lines(EffectForm form) => [.. form.Rows.Select((_, i) =>
    {
        var (name, effect, isShown, _, _) = form.LineOf(i);
        Assert.Equal(isShown is { } mark && mark, form.List.ItemOf(i).Checked);
        return $"{(isShown is null ? "-" : isShown.Value ? "On" : "Off")}|{name}|{Path.GetFileName(effect).Trim()}";
    })];

    private static string[] Recorded(string file) => [.. File.ReadLines(file).Where(line => line.StartsWith("row #", StringComparison.Ordinal)).Select(line =>
    {
        var parts = line.Split('\t');
        return $"{parts[2]["check=".Length..]}|{parts[3]}|{Path.GetFileName(parts[4][(parts[4].IndexOf(" | ", StringComparison.Ordinal) + 3)..]).Trim()}";
    })];

    private static (int, int, int) Color(PlayerWindow window)
    {
        var picture = window.Picture();
        var at = ((picture.Height / 2 * picture.Width) + (picture.Width / 2)) * 4;
        return (picture.Rgba[at], picture.Rgba[at + 1], picture.Rgba[at + 2]);
    }

    private static void Until(PlayerWindow window, (int, int, int) color)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (Color(window) != color)
        {
            Assert.True(watch.Elapsed < PlayerWindow.Patience, $"{Color(window)}");
            window.WaitForPictures(2);
        }
    }
}

/// <summary>What the window of the effects costs. Alone, because other tests at the same time would be measured too.</summary>
[Collection(nameof(EffectFormCostTests))]
[CollectionDefinition(nameof(EffectFormCostTests), DisableParallelization = true)]
public sealed class EffectFormCostTests
{
    /// <summary>100 models with 50 materials each: to open it, to unfold all, to change one line and to go to another tab takes at most half a second each.</summary>
    [Fact]
    public void Form_100Models_StaysQuick()
    {
        const int models = 100, materials = 50;
        var most = TimeSpan.FromSeconds(0.5);
        using var gpu = new GpuFixture();
        using var folder = new TempFolder();
        var file = EffectFormTests.Project(folder, "p", [.. Enumerable.Range(0, models).Select(i => ($"m{i:D3}.pmd", materials))]);
        folder.Write("m000.fx", Encoding.UTF8.GetBytes(EffectEditTests.Fills("1, 0, 0", EffectEditTests.MapOfMain.Replace("*=main_default", "*=hide", StringComparison.Ordinal))));
        var other = folder.Write("other.fx", Encoding.UTF8.GetBytes(EffectEditTests.Fills("0, 1, 0")));
        using var window = new PlayerWindow(gpu.Gpu, Path.Combine(folder.Path, "settings.json"), null, folder.Path);
        window.Open(file);
        window.WaitUntil(f => f.Session.Targets.Length == 1);

        // The window shows a change when the picture has it. Without its shadows a picture of so many materials takes about 0.15 s in a build for debugging, and with them twice as long.
        window.Run(Command.ShowGroundShadow);
        window.Run(Command.ShowSelfShadow);

        // .NET has translated the code once before.
        EffectFormTests.Show(window);
        window.Do(f => f.OwnedForms.Single().Close());

        EffectForm form = null!;
        var drawn = 0;
        var opening = Time(() => window.Do(f =>
        {
            f.Commands.Run(Command.AssignEffects);
            form = f.OwnedForms.OfType<EffectForm>().Single();
            Draw();
        }));
        Assert.Equal(models + 1, form.Rows.Length);
        var unfolding = Time(() => window.Do(_ =>
        {
            form.ChooseRows([.. Enumerable.Range(0, form.Rows.Length)]);
            form.Do(EffectAction.Expand);
            Draw();
        }));
        Assert.Equal((models * (materials + 1)) + 1, form.Rows.Length);
        window.Dialogs.File = other;
        var changing = Time(() =>
        {
            window.Do(_ =>
            {
                form.ChooseRows([5000]);
                form.Do(EffectAction.ChooseFile);
            });
            window.WaitUntil(_ => form.LineOf(5000).Effect == other);
            window.Do(_ => Draw());
        });
        var going = Time(() => window.Do(_ =>
        {
            form.Tab = "Map";
            Draw();
        }));
        Assert.Equal((false, "(none)", true, "(none)"), window.Get(_ => (form.LineOf(1).IsShown, form.LineOf(1).Effect, form.List.ItemOf(1).Checked == false, form.LineOf(5000).Effect)));
        var folding = Time(() => window.Do(_ =>
        {
            form.ChooseRows([.. Enumerable.Range(0, form.Rows.Length)]);
            form.Do(EffectAction.Expand);
            Draw();
        }));
        Assert.Equal(models + 1, form.Rows.Length);
        window.Do(_ => form.Do(EffectAction.Expand));
        var all = Time(() =>
        {
            window.Do(_ =>
            {
                form.Tab = "main";
                form.ChooseRows([.. Enumerable.Range(1, form.Rows.Length - 1)]);
                form.Do(EffectAction.Toggle);
            });
            window.WaitUntil(_ => form.LineOf(5000).IsShown == false);
            window.Do(_ => Draw());
        });
        Assert.True(drawn >= 6 * 5, $"{drawn}");
        TestContext.Current.TestOutputHelper?.WriteLine($"open {opening}, unfold {unfolding}, change {changing}, tab {going}, fold {folding}, all lines {all}, {drawn} lines drawn");
        Assert.All([opening, unfolding, changing, going, folding, all], time => Assert.InRange(time, TimeSpan.Zero, most));

        // Beside the screen Windows may draw nothing. This is what it asks for: all lines that have room.
        void Draw()
        {
            form.Update();
            var first = form.List.TopItem?.Index ?? 0;
            var room = form.List.ClientSize.Height / form.List.GetItemRect(first).Height;
            for (var i = first; i < Math.Min(first + room, form.Rows.Length); i++, drawn++)
            {
                form.List.ItemOf(i);
            }

            using var picture = new System.Drawing.Bitmap(form.List.Width, form.List.Height);
            form.List.DrawToBitmap(picture, new System.Drawing.Rectangle(System.Drawing.Point.Empty, picture.Size));
        }

        // The user looks at what he has done before he goes on, and chooses a file in a window. Without that the last picture for the step before, of about 0.2 s, was still on its way when some of these began.
        TimeSpan Time(Action action)
        {
            window.WaitForRest();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            action();
            return watch.Elapsed;
        }
    }
}
