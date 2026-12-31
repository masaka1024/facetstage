using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FacetStage.Edit;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <content>What is wrong with a file, which only the Japanese window knows in its own language.</content>
public sealed partial class LanguageTests
{
    private const string Heading = "Details (in Japanese):";

    /// <summary>Files that are broken, by the ways on which the user opens them. In the English window each reason has its heading once, before the first Japanese word.</summary>
    [Fact]
    public void English_BrokenFiles_OneHeading()
    {
        var problems = new List<string>();
        using var window = Opened();
        window.Run(Command.EnglishMode);
        var broken = _folder.Write("broken.fx", Encoding.UTF8.GetBytes(FxScene.Vs + "\nfloat4 ps() : COLOR0 { return nothing; }\ntechnique T < string MMDPass = \"object\"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }\n"
            + "technique Ss < string MMDPass = \"object_ss\"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }"));
        window.Run(Command.AssignEffects);
        window.Run(Command.EffectLog);
        window.WaitUntil(form => form.OwnedForms.Length == 2);
        var (effects, log) = window.Get(form => (form.OwnedForms.OfType<EffectForm>().Single(), form.OwnedForms.OfType<EffectLogForm>().Single()));
        window.Dialogs.File = broken;
        window.Do(_ => { effects.ChooseRows([1]); effects.Do(EffectAction.ChooseFile); });
        window.WaitUntil(_ => effects.LineOf(1).IsBroken && log.Entries.Length > 0);
        Once("an effect", window.Get(_ => effects.About).Replace(broken + Environment.NewLine, "", StringComparison.Ordinal));
        Once("the log", window.Get(_ => log.List.Items[0].SubItems[^1].Text));

        // One after the other from the menus.
        foreach (var (command, name, isCamera) in new[]
            { (Command.LoadModel, "a.pmx", false), (Command.LoadModel, "a.pmd", false), (Command.LoadPose, "a.vpd", false), (Command.LoadMotion, "a.vmd", false), (Command.LipSync, "a.vsq", false), (Command.LoadAccessory, "a.x", true), (Command.LoadSound, "a.wav", true), (Command.LoadPicture, "a.png", true), (Command.LoadFilm, "a.avi", true) })
        {
            window.Dialogs.File = _folder.Write(name, "PMX broken\r\n"u8.ToArray());
            window.Do(form => form.Editor.WorkOn(isCamera ? null : 0));
            window.Do(form => form.Notice.Clear());
            window.Run(command);
            window.WaitUntil(form => form.Editor.CanEdit && !form.Notice.IsWaiting && form.Notice.Message.Length > 0);
            Once(name, window.Get(form => form.Notice.Message));
        }

        // A project that is none, and one with a model that is none, which has a warning.
        window.Dialogs.Project = _folder.Write("a.pmm", "Polygon Movie maker 0002\0"u8.ToArray());
        window.Run(Command.Open);
        window.WaitUntil(form => !form.Notice.IsWaiting && form.Notice.Message.Contains("a.pmm"));
        Once("a.pmm", window.Get(form => form.Notice.Message));
        File.WriteAllBytes(_model, "PMD broken"u8.ToArray());
        window.Dialogs.Project = _project;
        window.Run(Command.Open);
        window.WaitUntil(form => !form.Notice.IsWaiting && form.Warnings.Count > 0);
        Once("a model of a project, in the list", window.Get(form => form.WarningList.Text));
        None(problems);

        void Once(string where, string text) => problems.AddRange(HeadingsIn(where, text));
    }

    /// <summary>All sentences that take in a reason, each with every kind of it.</summary>
    [Fact]
    public void English_EveryReason_OneHeading()
    {
        Speech.Current = Language.English;
        var problems = new List<string>();
        var inner = new IOException("The file cannot be read.");
        Exception[] errors =
        [
            new FormatException("壊れています。"), new IOException("「a.pmx」が途中で切れています。"), new FormatException($"中のファイルが読めません。{inner.Message}", inner), new EditException(Speech.Say("", $"\"a.fx\" cannot be used. {Speech.Details("壊れています。")}")),
            new IOException("Something. 壊れています。", new FormatException("壊れています。")),
        ];
        Dictionary<string, Func<string, string>> sentences = new()
        {
            ["NotLoaded"] = reason => Texts.NotLoaded("a", reason), ["NotOpened"] = reason => Texts.NotOpened("a", reason), ["CannotDraw"] = reason => Texts.CannotDraw("a", reason), ["CannotDrawAnyMore"] = Texts.CannotDrawAnyMore,
            ["OptionsNotKept"] = Texts.OptionsNotKept, ["FolderNotKept"] = Texts.FolderNotKept, ["PartIsNotDeleted"] = reason => Texts.PartIsNotDeleted("a", reason), ["FilmNotInPlace"] = reason => Texts.FilmNotInPlace(reason, "a"),
            ["ProgramEnds"] = Texts.ProgramEnds, ["NotShown"] = Texts.NotShown, ["NotShownAndNotBack"] = Texts.NotShownAndNotBack, ["NotDropped"] = reason => Texts.NotDropped("a", reason),
        };
        foreach (var error in errors)
        {
            foreach (var (name, sentence) in sentences)
            {
                Once(name, sentence(ErrorText.Of(error)));
                Once($"{name} in the list", Texts.ListOf([sentence(ErrorText.Of(error))]));
            }
        }

        None(problems);

        void Once(string where, string text) => problems.AddRange(HeadingsIn(where, text));
    }

    /// <summary>What is said before there is a window follows the settings too, which were named or not.</summary>
    [Fact]
    public void English_BeforeTheWindow()
    {
        var file = _folder.Write("settings.json", Encoding.UTF8.GetBytes("""{ "language": "English" }"""));
        var said = new List<string>();
        Assert.Equal(0, WindowProgram.Run(["a.txt", "--settings", file], said.Add, (_, notice) => { said.Add(notice!); return null; }));
        Speech.Current = Language.Japanese;
        Assert.Equal(1, WindowProgram.Run(["--settings", file], said.Add, (_, _) => throw new InvalidOperationException("Sequence contains no elements")));
        Assert.Equal(2, said.Count);
        Assert.StartsWith("The program was started with a wrong argument. Details (in Japanese): ", said[0]);
        Assert.False(Speech.HasJapanese(said[1].Replace(_folder.Path, "")), said[1]);
        Assert.EndsWith("FacetStage will close.", said[1]);
    }

    /// <summary>What is wrong as long as it lasts, in the list and in place of the picture, turns with the window.</summary>
    [Fact]
    public void English_WhatIsWrong_Turns()
    {
        using var window = Opened();

        // The settings cannot be written, and so not where MMD is; nor can the copies.
        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Settings)!, "AutoSave"), "");
        File.WriteAllText(Settings, "{}");
        File.SetAttributes(Settings, FileAttributes.ReadOnly);
        try
        {
            window.Dialogs.Mmd = PmmFiles.Recording;
            window.Run(Command.ChooseMmd);
            window.WaitUntil(form => form.Editor.CanEdit && !form.Notice.IsWaiting && form.WarningList.Text.Contains("MMDのフォルダーを保存できませんでした"));
            window.Do(form =>
            {
                form.Editor.Do(Texts.MovingBones, document => PoseEdits.SetBone(document, 0, 1, System.Numerics.Vector3.One, System.Numerics.Quaternion.Identity));
                form.Editor.Offer();
                ((AutoSave)typeof(MainForm).GetField("_auto", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!).WriteNow();
            });
            window.WaitUntil(form => form.WarningList.Text.Contains("自動保存ができませんでした"));
            var before = window.Get(form => form.WarningList.Text);
            window.Run(Command.EnglishMode);
            var english = window.Get(form => form.WarningList.Text.Split(Environment.NewLine));
            Assert.StartsWith("- The MMD folder could not be saved. ", english[0]);
            Assert.StartsWith("- The automatic copy could not be saved. ", english[1]);

            // What Windows itself says is in its own language.
            None(HeadingsIn("the list", string.Join(Environment.NewLine, english)));
            window.Run(Command.EnglishMode);
            Assert.Equal(before, window.Get(form => form.WarningList.Text));
        }
        finally
        {
            File.SetAttributes(Settings, FileAttributes.Normal);
        }

        // The project cannot be drawn any more.
        window.AtNextPicture((_, _) => throw new FormatException("シェーダーが壊れています。"));
        window.WaitUntil(form => form.StartText.Length > 0);
        window.Run(Command.EnglishMode);
        None(HeadingsIn("in place of the picture", window.Get(form => form.StartText)));
        window.Run(Command.EnglishMode);
        Assert.Contains("描けなくなった", window.Get(form => form.StartText));
    }

    /// <summary>The same thing has the same name everywhere. What the menus of MMD call otherwise is theirs.</summary>
    [Fact]
    public void English_OneWordForEach()
    {
        (string Wrong, string Right)[] words = [(@"\bfilms?\b", "video"), ("automatically saved", "automatic copy"), (@"(?<!facial )\bexpressions?\b", "facial expression"), ("Is that all right", "a question that names what is done")];
        None(All(Language.English).SelectMany(text => words.Where(word => Regex.IsMatch(text.Text, word.Wrong, RegexOptions.IgnoreCase)).Select(word => $"{text.Name}: {text.Text} ({word.Right})")).Distinct());
        Assert.DoesNotMatch("^[a-z]", Texts.AskLostWork(new LostWork(null, "x", DateTime.Now)));
    }

    /// <summary>Windows knows more than a number when its language is that of the window.</summary>
    [Theory]
    [InlineData("There is no such thing.", Language.English, "There is no such thing. (number 9)")]
    [InlineData("There is no such thing.", Language.Japanese, "Windowsが書き込みに失敗しました（番号 9）。")]
    [InlineData("そのような物はありません。", Language.English, "Details (in Japanese): そのような物はありません。 (number 9)")]
    [InlineData("そのような物はありません。", Language.Japanese, "そのような物はありません。（番号 9）")]
    public void Reason_OfWindows(string windows, Language language, string expected) => Assert.Equal(expected, Speech.In(language, () => SaveTexts.OfWindows(windows, 9)));

    /// <summary>The lines in which the heading does not stand once, right before the first Japanese.</summary>
    private static IEnumerable<string> HeadingsIn(string where, string text) =>
        (where.Contains("list") ? text.Split(Environment.NewLine).Where(line => line.Contains(Heading) || Speech.HasJapanese(line)) : [text]).Where(line => line.Split(Heading) is not [var before, var after] || Speech.HasJapanese(before) || !Speech.HasJapanese(after)).Select(line => $"{where}: {line}");
}
