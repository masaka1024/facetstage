using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The windows around a bake, which do not come onto the screen here. What the main window does with them is in <see cref="BakeWindowTests"/>.</summary>
public sealed class BakeFormTests
{
    private const string LongName = "とても長い名前のモデル_衣装ちがい_髪の揺れを強くした版_Ver2.05_a_very_long_name_without_any_place_to_break";

    /// <summary>Two that can be baked, and two that cannot.</summary>
    internal static BakeQuestion Question(Func<BakeAnswer, BakeCheck>? check = null) => new(
        [new(0, "初音ミク", 45, null), new(1, "舞台", 0, Texts.BakeWithoutSwing), new(2, LongName, 1, null), new(4, "Lost", 0, Texts.BakeWithoutFile)], 1800, 1790)
    {
        Check = check ?? (answer => new BakeCheck(null, [], [Texts.BakeSize(1_234_567, 98_765_432), .. Enumerable.Repeat(Texts.BakeOthersChange, answer.Models.Length)])),
    };

    /// <summary>Until all is said about what is chosen now.</summary>
    internal static void Settle(BakeForm form)
    {
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                Application.DoEvents();
                return !form.IsLooking;
            },
            TimeSpan.FromSeconds(30)));
    }

    private static void InWindow(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                action();
            }
            catch (Exception thrown)
            {
                error = thrown;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(error is null, error?.ToString());
    }

    [Fact]
    public void Form_StartsAsDesigned() => InWindow(() =>
    {
        using var form = new BakeForm(Question());

        // Nothing can begin before it is looked at.
        Assert.False(form.CanAccept);
        Settle(form);
        Assert.Equal(["True", "False", "True", "False"], form.Models.Select(box => $"{box.Checked}"));
        Assert.Equal(("1800", true, false, true, false), (form.Last.Text, form.WritesProject.Checked, form.WritesMotions.Checked, form.SwingOnly.Checked, form.Everything.Checked));
        Assert.Equal((false, false, true, ""), (form.SwingOnly.Enabled, form.Everything.Enabled, form.CanAccept, form.Problem));
        Assert.Equal([0, 2], form.Answer.Models);
        Assert.Equal(ScrollBars.None, form.NoteList.ScrollBars);
        Assert.Equal((1800, true, false, BakedPart.SwingOnly), (form.Answer.Last, form.Answer.WritesProject, form.Answer.WritesMotions, form.Answer.Part));
        Assert.Contains(form.Controls.Cast<Control>(), part => part.Text == Texts.BakeAbout);
        Assert.Contains(form.Controls.Cast<Control>(), part => part.Text == Texts.BakeLastKey(1790));

        form.WritesMotions.Checked = true;
        form.Everything.Checked = true;
        Assert.Equal((true, true, BakedPart.Everything, true), (form.SwingOnly.Enabled, form.Everything.Enabled, form.Answer.Part, form.Answer.WritesMotions));
        form.WritesMotions.Checked = false;
        Assert.False(form.SwingOnly.Enabled || form.Everything.Enabled);
    });

    [Fact]
    public void Form_NothingChosen_CannotBegin() => InWindow(() =>
    {
        using var form = new BakeForm(Question());
        Settle(form);
        Refuses(Texts.BakeChoosesNoModel, () => form.Models[0].Checked = form.Models[2].Checked = false, () => form.Models[2].Checked = true);
        Refuses(Texts.BakeWritesNothing, () => form.WritesProject.Checked = false, () => form.WritesMotions.Checked = true);
        foreach (var wrong in new[] { "", "x", "-1", "1.5", "99999999999999" })
        {
            Refuses(Texts.BakeFramesOutside(KeyEdits.LastFrame), () => form.Last.Text = wrong, () => form.Last.Text = "１０");
            Assert.Equal(10, form.Answer.Last);
        }

        Assert.Equal([2], form.Answer.Models);

        using var none = new BakeForm(new BakeQuestion([new(0, "舞台", 0, Texts.BakeWithoutSwing)], 10, 10));
        Settle(none);
        Assert.Equal((Texts.BakeWithoutModels, false), (none.Problem, none.CanAccept));

        void Refuses(string why, Action breaks, Action repairs)
        {
            breaks();
            Assert.Equal((why, false), (form.Problem, form.CanAccept));
            Settle(form);
            Assert.Equal((why, false), (form.Problem, form.CanAccept));
            repairs();
            Settle(form);
            Assert.Equal(("", true), (form.Problem, form.CanAccept));
        }
    });

    [Fact]
    public void Form_ModelWithoutFile_CannotBeChosen() => InWindow(() =>
    {
        // Not even when it was before.
        var question = Question();
        using var form = new BakeForm(question.After(new BakeAnswer([2, 4], 77, false, true, BakedPart.Everything)));
        Settle(form);
        Assert.Equal([true, false, true, false], form.Models.Select(box => box.Enabled));
        Assert.Equal([2], form.Answer.Models);
        Assert.Equal(("77", false, true, true), (form.Last.Text, form.WritesProject.Checked, form.WritesMotions.Checked, form.Everything.Checked));
        Assert.Equal(question.Choices.Select(choice => choice.WhyNot ?? Texts.BakeSwings(choice.Bones)), form.Reasons.Select(label => label.Text));
    });

    /// <summary>What is said is about what is chosen last, however long it took to look at something before.</summary>
    [Fact]
    public void Form_NotesFollowTheChoice() => InWindow(() =>
    {
        using var goesOn = new ManualResetEventSlim(true);
        var (asked, atOnce, most) = (new List<int>(), 0, 0);
        using var form = new BakeForm(Question(answer =>
        {
            most = Math.Max(most, Interlocked.Increment(ref atOnce));
            goesOn.Wait(TimeSpan.FromSeconds(30));
            asked.Add(answer.Last);
            Interlocked.Decrement(ref atOnce);
            return new BakeCheck(answer.Last == 13 ? "だめです。" : null, [], [$"{answer.Last}まで", $"{answer.Models.Length}体"]);
        }));
        Settle(form);
        Assert.Equal((true, true), (form.NoteList.Text.Contains("1800まで"), form.NoteList.Text.Contains("2体")));

        // What was said about the last choice allows nothing for this one. The window goes on while something is looked at, and after a while says that it waits.
        goesOn.Reset();
        form.Last.Text = "11";
        Assert.False(form.CanAccept);
        Assert.Contains("1800まで", form.NoteList.Text);
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                Application.DoEvents();
                return form.NoteList.Text == Texts.BakeLooks;
            },
            TimeSpan.FromSeconds(30)));
        Assert.False(form.CanAccept);
        form.Last.Text = "12";
        form.Last.Text = "13";
        goesOn.Set();
        Settle(form);
        Assert.Equal(("だめです。", false, true), (form.Problem, form.CanAccept, form.NoteList.Text.Contains("13まで")));
        form.Models[0].Checked = false;
        form.Last.Text = "14";
        Settle(form);
        Assert.Equal(("", true, true, true), (form.Problem, form.CanAccept, form.NoteList.Text.Contains("14まで"), form.NoteList.Text.Contains("1体")));
        Assert.Equal([1800, 11, 13, 14], asked.Distinct());
        Assert.Equal(1, most);
    });

    /// <summary>A long reason makes the window higher. The models that the user looks at stay where they are.</summary>
    [Fact]
    public void Form_LongRefusal_KeepsThePlaceInTheList() => InWindow(() =>
    {
        BakeChoice[] many = [.. Enumerable.Range(0, 30).Select(i => new BakeChoice(i, $"m{i}", 1, null))];
        var refusal = Texts.BakeMotionTooLarge([.. Enumerable.Repeat(LongName, 9)], 9_999_999_999, 2_147_483_647);
        using var form = new BakeForm(new BakeQuestion([.. many], 10, 10) { Check = answer => new BakeCheck(answer.Models.Contains(20) ? null : refusal, [], []) })
        {
            // Beside all screens: only a window that is open can be scrolled.
            StartPosition = FormStartPosition.Manual, Location = new(SystemInformation.VirtualScreen.Right + 200, 0),
        };
        form.Show();
        Settle(form);
        var (list, height) = ((ScrollableControl)form.Models[0].Parent!, form.ClientSize.Height);
        list.AutoScrollPosition = new System.Drawing.Point(0, form.Models[20].Top);
        var (place, top) = (list.AutoScrollPosition, form.Models[20].Top);
        Assert.True(place.Y < 0);
        form.Models[20].Checked = false;
        Settle(form);
        Assert.Equal(refusal, form.Problem);
        Assert.True(form.ClientSize.Height > height);
        Assert.Equal((place, top), (list.AutoScrollPosition, form.Models[20].Top));

        // All of it is larger on another screen, and so is what lies above that place.
        form.Rescale(2 * form.DeviceDpi);
        Assert.InRange(list.AutoScrollPosition.Y, 2.2 * place.Y, 1.8 * place.Y);
    });

    /// <summary>What goes wrong there without a name for it is not hidden, but ends the program as everything else.</summary>
    [Fact]
    public void Form_FaultWhileLooking_ComesOut() => InWindow(() =>
    {
        using var form = new BakeForm(Question(_ => throw new InvalidOperationException("In English.")));
        Assert.Equal("In English.", Assert.Throws<InvalidOperationException>(() => Settle(form)).Message);
    });

    [Theory]
    [InlineData(Language.Japanese, 96)]
    [InlineData(Language.Japanese, 144)]
    [InlineData(Language.English, 96)]
    [InlineData(Language.English, 144)]
    public void Form_NothingIsCutOff(Language language, int dpi) => InWindow(() => Speech.In(language, () =>
    {
        // The longest reason that there can be is in it too.
        var refusal = Texts.BakeMotionTooLarge([LongName, "初音ミク"], 9_999_999_999, 2_147_483_647);
        using var form = new BakeForm(Question(_ => new BakeCheck(refusal, [], [.. Enumerable.Repeat(Texts.BakeOthersChange, 20)])));
        Settle(form);
        form.Rescale(dpi);
        Assert.Equal(refusal, form.Problem);
        Assert.Equal(ScrollBars.Vertical, form.NoteList.ScrollBars);
        var list = form.Models[0].Parent!;
        var rows = form.Models.Zip(form.Reasons).ToArray();
        foreach (var part in form.Controls.Cast<Control>())
        {
            Assert.True(form.ClientRectangle.Contains(part.Bounds), $"{part.Text} {part.Bounds}");
            Assert.All(form.Controls.Cast<Control>().Where(other => other != part), other => Assert.False(other.Bounds.IntersectsWith(part.Bounds), $"'{part.Text}' lies on '{other.Text}'"));
            HasRoom(part);
        }

        for (var i = 0; i < rows.Length; i++)
        {
            var (box, reason) = rows[i];
            HasRoom(box);
            HasRoom(reason);
            Assert.True(box.GetPreferredSize(new System.Drawing.Size(box.Width, 0)).Height <= box.Height, $"{dpi}: '{box.Text}' {box.GetPreferredSize(new System.Drawing.Size(box.Width, 0))} {box.Size}");

            // All of the name, whatever lines it has.
            Assert.Equal(form.Models[i].AccessibleName, box.Text.ReplaceLineEndings(""));
            Assert.True(box.Right <= reason.Left && reason.Right <= list.ClientSize.Width, $"{box.Bounds} {reason.Bounds} {list.ClientSize}");
            Assert.True(i == 0 || Math.Max(rows[i - 1].First.Bottom, rows[i - 1].Second.Bottom) <= Math.Min(box.Top, reason.Top));
        }

        return true;

        void HasRoom(Control part)
        {
            if (part is not (Label or ButtonBase))
            {
                return;
            }

            var mark = part is CheckBox or RadioButton ? 16 * dpi / 96 : 0;
            var needs = TextRenderer.MeasureText(part.Text, part.Font, new System.Drawing.Size(part.Width - mark, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            Assert.True(needs.Width + mark <= part.Width + 1 && needs.Height <= part.Height + 1, $"{dpi}: '{part.Text}' needs {needs} and has {part.Size}");
        }
    }));

    /// <summary>A box of Windows would be higher than the screen; here all can be read, and both buttons do what they say.</summary>
    [Fact]
    public void LongText_CanBeReadWhole() => InWindow(() =>
    {
        string[] warnings = [.. Enumerable.Range(0, 60).Select(i => $"モデル{i}の{Texts.BakeOthersChange}")];
        var text = Texts.BakeIsDone(["作品_ベイク.pmm", "作品_ベイク.emm"], warnings);
        Assert.True(LongTextForm.IsNeededFor(text));
        Assert.False(LongTextForm.IsNeededFor(Texts.BakeIsDone(["作品_ベイク.pmm"], [])));
        Assert.All(warnings, warning => Assert.Contains(warning, text));
        Assert.Contains(Texts.BakeIsDone([], []).Split(Environment.NewLine)[0], text);
        Assert.Null(LongTextForm.InPlaceOfBox("見出し", Texts.BakeIsDone(["作品_ベイク.pmm"], []), true, ["する"]));
        using (var routed = LongTextForm.InPlaceOfBox("見出し", text, false, ["する", "しない"]))
        {
            Assert.Equal((text, "しない"), (routed!.Content.Text, routed.ActiveControl!.Text));
            Assert.Equal(["見出し", "する", "しない"], routed.Controls.Cast<Control>().Where(part => part is not TextBox).Select(part => part.Text));
        }

        foreach (var (isFirst, press, chosen) in new[] { (true, "AcceptButton", 0), (true, "CancelButton", 1), (false, "AcceptButton", 1) })
        {
            using var form = new LongTextForm("見出し", text, isFirst, ["する", "しない"]);
            Assert.Equal((text, ScrollBars.Vertical, true), (form.Content.Text, form.Content.ScrollBars, form.Content.ReadOnly));
            Assert.Equal(1, form.Chosen);
            Assert.Same(press == "CancelButton" ? form.CancelButton : form.ActiveControl, form.Controls.OfType<Button>().ElementAt(chosen));
        }
    });

    [Fact]
    public void Progress_SaysWhatIsDone() => InWindow(() =>
    {
        var now = TimeSpan.Zero;
        var running = new RunningExport(@"C:\作品\踊り_ベイク.pmm", 200, () => now);
        using var form = new ExportProgressForm(running, isBake: true);
        Assert.Equal(Texts.BakeRuns, form.Text);
        Assert.Equal(["揺れを計算しています: 0 / 100フレーム", "過ぎた時間: 0:00", "残り時間: 計算中"], Shown());
        running.Tell(new FilmProgress(50, 200));
        now = TimeSpan.FromSeconds(50);
        running.Tell(new FilmProgress(150, 200));
        Assert.Equal(["できた動きを確かめています: 50 / 100フレーム", "過ぎた時間: 0:50", "残り時間: 約0:25"], Shown());
        running.Tell(new FilmProgress(200, 200));
        Assert.Equal(["ファイルに書いています…", "過ぎた時間: 0:50"], Shown());

        string[] Shown()
        {
            form.ShowState();
            return form.State.Split(Environment.NewLine);
        }
    });
}
