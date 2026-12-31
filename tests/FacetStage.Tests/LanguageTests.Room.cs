using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>What comes and goes: opened menus, the boxes of Windows with their questions, and what the notice bar says.</summary>
public sealed partial class LanguageTests
{
    private delegate bool Visit(nint window, nint parameter);

    /// <summary>What Windows itself puts onto the screen, in both languages. In a process of its own on a desktop that is never shown: nobody sees or hears it, and the looks of Windows, which these
    /// boxes need, hold for a whole process and from its start.</summary>
    [Fact]
    public void English_WhatWindowsShows_HasRoom()
    {
        const string variable = "FACETSTAGE_TEST_ALONE";
        if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } result)
        {
            var file = Path.Combine(_folder.Path, "result.txt");
            var program = Path.ChangeExtension(typeof(LanguageTests).Assembly.Location, ".exe");
            var code = ViewerProgram.RunUnseen(program, ["-method", $"{typeof(LanguageTests).FullName}.{nameof(English_WhatWindowsShows_HasRoom)}"], new() { [variable] = file });
            Assert.True(File.Exists(file), $"It has written nothing and ended with {code}.");
            Assert.Equal("", File.ReadAllText(file));
            Assert.Equal(0, code);
            return;
        }

        var error = Record(() =>
        {
            Application.EnableVisualStyles();
            None(new[] { Language.English, Language.Japanese }.SelectMany(language => Menus(language).Concat(Questions(language)).Select(problem => $"{language} {problem}")));
        });
        File.WriteAllText(result, error?.ToString() ?? "");
    }

    /// <summary>Each opened menu has room for each of its lines, and stands whole on a small screen.</summary>
    private static List<string> Menus(Language language) => Speech.In(language, () =>
    {
        var problems = new List<string>();
        using var form = new Form { ClientSize = new Size(1280, 800), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
        using var menu = new FacetStage.Viewer.MainMenu(new CommandTable(), () => null, _ => true);
        form.Controls.Add(menu);
        form.Show();
        Application.DoEvents();
        Assert.All(menu.Items.Cast<ToolStripItem>(), item => Assert.Equal(ToolStripItemPlacement.Main, item.Placement));
        var opened = 0;
        foreach (var top in menu.Items.OfType<ToolStripMenuItem>())
        {
            Open(top, top.Text!);
            top.HideDropDown();
        }

        Assert.True(opened >= menu.Items.Count, $"{opened}");

        // The narrowest window: what has no place is behind the arrow, and none is halfway.
        form.ClientSize = new Size(480, 400);
        Application.DoEvents();
        foreach (var item in menu.Items.Cast<ToolStripItem>().Where(item => item.Placement == ToolStripItemPlacement.Main))
        {
            if (!menu.ClientRectangle.Contains(item.Bounds) || TextRenderer.MeasureText(item.Text, item.Font).Width > item.Width + 8)
            {
                problems.Add($"narrow: '{item.Text}' {item.Bounds} in {menu.ClientRectangle}");
            }
        }

        Assert.Contains(menu.Items.Cast<ToolStripItem>(), item => item.Placement == ToolStripItemPlacement.Overflow);
        return problems;

        void Open(ToolStripMenuItem owner, string where)
        {
            owner.ShowDropDown();
            Application.DoEvents();
            var list = owner.DropDown;
            Assert.True(list.Visible, where);
            opened++;
            if (list.Height > 1040)
            {
                problems.Add($"{where}: {list.Height} high");
            }

            foreach (var item in list.Items.OfType<ToolStripMenuItem>())
            {
                // The mark of what is on stands before it, the keys or the arrow behind it.
                var keys = item.ShortcutKeyDisplayString is { Length: > 0 } text ? TextRenderer.MeasureText(text, item.Font).Width : 0;
                var needs = TextRenderer.MeasureText(item.Text, item.Font).Width + keys + 20;
                if (!list.ClientRectangle.Contains(item.Bounds) || needs > item.Width)
                {
                    problems.Add($"{where}: '{item.Text}' {item.Bounds} needs {needs} in {list.ClientRectangle}");
                }

                // A single & would only underline what follows it.
                if (item.Text!.Replace("&&", "").Contains("& "))
                {
                    problems.Add($"{where}: '{item.Text}' does not show its &");
                }

                if (item.HasDropDownItems)
                {
                    Open(item, $"{where} {item.Text}");
                }
            }
        }
    });

    /// <summary>The real boxes with their questions, as Windows draws them: whole on the screen, and each button has room for what it says.</summary>
    private static List<string> Questions(Language language) => Speech.In(language, () =>
    {
        var problems = new List<string>();
        var dialogs = new MainDialogs();
        const string file = @"C:\Users\somebody\Documents\MikuMikuDance\UserFile\Project\a dance with a rather long name.pmm";
        var name = Path.GetFileName(file);
        var time = new DateTime(2026, 12, 31, 23, 58, 0);
        var many = Enumerable.Range(1, 5).Select(i => $"a rather long name of a picture {i}.png").ToArray();
        using var form = new Form { ClientSize = new Size(1280, 800), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
        form.Show();
        (string What, Action Ask)[] questions =
        [
            ("save", () => dialogs.AskSave(form, name, isRestored: false)),
            ("save_restored", () => dialogs.AskSave(form, name, isRestored: true)),
            ("lost_work", () => dialogs.AskLostWork(form, new LostWork(file, file, time))),
            ("lost_work_without_name", () => dialogs.AskLostWork(form, new LostWork(null, file, time))),
            ("overwrite", () => dialogs.Ask(form, Texts.AskOverwriting([Texts.AskOverwritingOther(name)]), Texts.OverwriteButton)),
            ("overwrite_other", () => dialogs.Ask(form, Texts.AskOverwritingOther(name), Texts.OverwriteButton)),
            ("overwrite_newer", () => dialogs.Ask(form, Texts.AskOverwritingNewer(file, time), Texts.OverwriteButton)),
            ("overwrite_outside", () => dialogs.Ask(form, Texts.AskOverwritingOutside(name), Texts.OverwriteButton)),
            ("backup", () => dialogs.Ask(form, Texts.AskBackup(file), Texts.OpenBackupButton)),
            ("remove_model", () => dialogs.Ask(form, Texts.AskRemovingModel("Hatsune Miku"), Texts.RemoveButton)),
            ("remove_accessory", () => dialogs.Ask(form, Texts.AskRemovingAccessory("negi"), Texts.RemoveButton)),
            ("remove_lips", () => dialogs.Ask(form, Texts.AskRemovingMorphs(Texts.Lips), Texts.AcceptButton)),
            ("save_model", () => dialogs.AskChoice(form, Texts.AskSavingModel("Hatsune Miku"), Texts.AboutSavingModel, [Texts.SaveModelButton, Texts.LeaveModelButton, Texts.StayButton])),
            ("use_model", () => dialogs.AskChoice(form, Texts.AskUsingModel(name), Texts.AboutUsingModel, [Texts.UseButton, Texts.KeepOldModelButton])),
            ("pictures", () => dialogs.AskChoice(form, Texts.PicturesElsewhere, Texts.AboutPictures(many, many), [Texts.CopyButton, Texts.WithoutCopyButton, Texts.CancelButton])),
            ("pictures_only_others", () => dialogs.AskChoice(form, Texts.PicturesElsewhere, Texts.AboutPictures([], many), [Texts.SaveSoButton, Texts.CancelButton])),
            ("motion_of_another", () => dialogs.Ask(form, Texts.AskMotionOfAnother("Hatsune Miku"), Texts.OkButton)),
            ("keep_part", () => dialogs.AskKeep(form, Texts.ExportCancelled, Texts.AskKeepingPart(1200, 3000, hasReplaced: true))),
            ("keep_broken", () => dialogs.AskKeep(form, Texts.NotExported, Texts.AskKeepingBroken)),
            ("export_all_the_same", () => dialogs.Ask(form, Texts.AskExportAllTheSame, Texts.StartExport)),
            ("exported", () => dialogs.TellExported(form, Texts.FilmIsWritten("dance.mp4", 3000), file)),
        ];
        foreach (var (what, ask) in questions)
        {
            var isSeen = false;
            var turns = 0;
            using var timer = new System.Windows.Forms.Timer { Interval = 50 };
            timer.Tick += (_, _) =>
            {
                var box = Boxes().FirstOrDefault();
                if (box != 0 && ++turns >= 3)
                {
                    timer.Stop();
                    isSeen = true;
                    Look(box, what);

                    // As Esc and the cross do: it changes nothing.
                    PostMessageW(box, 0x10, 0, 0);
                }
            };
            timer.Start();
            ask();
            Assert.True(isSeen, what);
        }

        return problems;

        void Look(nint box, string what)
        {
            GetWindowRect(box, out var place);
            if (place.Right - place.Left > 1000 || place.Bottom - place.Top > 700)
            {
                problems.Add($"{what}: {place.Right - place.Left} x {place.Bottom - place.Top}");
            }

            var buttons = 0;
            EnumChildWindows(box, (child, _) =>
            {
                if (IsWindowVisible(child) && TextOf(child, isClass: true) == "Button" && TextOf(child, isClass: false) is { Length: > 0 } text)
                {
                    buttons++;
                    if (language == Language.English && Speech.HasJapanese(text))
                    {
                        problems.Add($"{what}: '{text}' is Japanese");
                    }

                    GetWindowRect(child, out var own);
                    using var font = Font.FromHfont(SendMessageW(child, 0x31, 0, 0));
                    var needs = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding);
                    if (needs.Width + 6 > own.Right - own.Left || needs.Height > own.Bottom - own.Top || own.Left < place.Left || own.Right > place.Right || own.Bottom > place.Bottom)
                    {
                        problems.Add($"{what}: '{text}' needs {needs} and has {own.Right - own.Left} x {own.Bottom - own.Top}");
                    }
                }

                return true;
            }, 0);
            if (buttons < 2)
            {
                problems.Add($"{what}: {buttons} buttons were seen");
            }
        }

        static List<nint> Boxes()
        {
            var found = new List<nint>();
            EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
            {
                if (IsWindowVisible(window) && TextOf(window, isClass: true) == "#32770")
                {
                    found.Add(window);
                }

                return true;
            }, 0);
            return found;
        }

        static string TextOf(nint window, bool isClass)
        {
            var text = new StringBuilder(200);
            _ = isClass ? GetClassNameW(window, text, text.Capacity) : GetWindowTextW(window, text, text.Capacity);
            return text.ToString();
        }
    });

    /// <summary>All that the program says, in the bar of a usual window and of the narrowest: it is seen whole, or can be scrolled.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Japanese)]
    public void English_Notices_HaveRoom(Language language)
    {
        var problems = new List<string>();
        var scrolled = 0;
        var error = Record(() => Speech.In(language, () =>
        {
            foreach (var (width, scale) in new[] { (1280, 1f), (720, 1.5f) })
            {
                using var bar = new NoticeBar { Font = new Font(Control.DefaultFont.FontFamily, Control.DefaultFont.Size * scale) };
                bar.Rescale(scale);
                bar.CreateControl();
                var box = bar.Controls.OfType<TextBox>().Single();
                foreach (var isWaiting in new[] { false, true })
                {
                    // A line of the log has a tab in it and stands only in the window of the log.
                    foreach (var (name, _, text) in All(language).Where(text => text.Text.Length > 0 && text.Name != "Texts.LogLine").DistinctBy(text => text.Text))
                    {
                        if (isWaiting)
                        {
                            bar.Wait(Wording.Same(text));
                        }
                        else
                        {
                            bar.Tell(Wording.Same(text));
                        }

                        bar.Size = new Size(width, bar.HeightFor(width));
                        bar.PerformLayout();
                        _ = box.Handle;
                        var end = box.GetPositionFromCharIndex(Math.Max(box.TextLength - 1, 0)).Y + box.Font.Height;
                        var isScrolled = box.ScrollBars == ScrollBars.Vertical;
                        scrolled += isScrolled ? 1 : 0;
                        if ((!isScrolled && end > box.ClientSize.Height + 2) || box.Bottom > bar.Height || box.Right > bar.Button.Left || bar.Button.Bottom > bar.Height
                            || TextRenderer.MeasureText(bar.Button.Text, bar.Button.Font).Width > bar.Button.Width)
                        {
                            problems.Add($"{width} {name}: ends at {end} of {box.Bounds} in {bar.Size}, button {bar.Button.Bounds} '{bar.Button.Text}'");
                        }
                    }
                }
            }

            return true;
        }));
        Assert.True(error is null, error?.ToString());
        None(problems);
        Assert.True(scrolled > 0, "None was long.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint thread, Visit visit, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint window, Visit visit, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Place place);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, StringBuilder text, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint window, StringBuilder text, int size);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, int message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint window, int message, nint w, nint l);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
