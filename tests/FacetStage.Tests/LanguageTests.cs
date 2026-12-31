using System.Collections;
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Viewer;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestPipelineStartup(typeof(FacetStage.Tests.SpeakJapanese))]

namespace FacetStage.Tests;

/// <summary>The language belongs to the whole program, so while these run no other test does.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LanguageCollection : ICollectionFixture<GpuFixture>
{
    public const string Name = "language";
}

/// <summary>All other tests speak of the Japanese window, whatever Windows speaks on this PC. The programs that they start hear it from <see cref="StartupHook"/>.</summary>
public sealed class SpeakJapanese : ITestPipelineStartup
{
    public ValueTask StartAsync(IMessageSink diagnosticMessageSink)
    {
        Speech.Current = Language.Japanese;
        return default;
    }

    public ValueTask StopAsync() => default;
}

/// <summary>The English window: that everything in it is English, has its room and turns at once, and that nothing of it gets into a file.</summary>
[Collection(LanguageCollection.Name)]
public sealed partial class LanguageTests : IDisposable
{
    /// <summary>What has Japanese letters in the English window too, and why.</summary>
    private static readonly Dictionary<string, string> InBoth = new()
    {
        ["Texts.CentreBone"] = "The name of the bone as it stands in the files of models; it is compared and never shown.",
        ["Texts.CannotBlink"] = "It names the expression that the model needs, as it stands in the files of models. What it means stands beside it.",
    };

    /// <summary>What does not say the same things in both, and why.</summary>
    private static readonly Dictionary<string, string> OnlyInOne = new()
    {
        ["DraftTexts.NameRefused"] = "Only the English window has it. The Japanese one has other sentences there.",
        ["Texts.OddSize"] = "It is told the Japanese sentence.",
        ["SaveTexts.OfWindows"] = "What Windows says in English is of no use in the Japanese window.",
        ["Texts.Upright"] = "In Japanese each letter stands on a line of its own.",
        ["Texts.NotPasted"] = "It is told the words for each language, and uses those of the one.",
    };

    /// <summary>Marks on buttons, which are no words. They are the same in both.</summary>
    private const string Marks = "－＋＜＞";

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public LanguageTests(GpuFixture gpu)
    {
        _gpu = gpu;
        Speech.Current = Language.Japanese;
    }

    public void Dispose()
    {
        Speech.Current = Language.Japanese;
        _folder.Dispose();
    }

    private static Type[] Tables => [.. new[] { typeof(Texts).Assembly, typeof(Speech).Assembly }.SelectMany(a => a.GetTypes()).Where(t => t is { IsClass: true, IsAbstract: true, IsSealed: true } && TableName().IsMatch(t.Name))];

    /// <summary>Every text of the tables with every kind of argument, in this language: which one it is, and what it says.</summary>
    private static List<(string Name, string Case, string Text)> All(Language language) => Speech.In(language, () =>
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var said = new List<(string, string, string)>();

        // SlowCard is told a graphics card, of which there is only the real one here; it was read instead.
        foreach (var table in Tables)
        {
            foreach (var property in table.GetProperties(all))
            {
                Add(property.Name, "", property.GetValue(null));
            }

            foreach (var field in table.GetFields(all).Where(field => !field.Name.Contains('<')))
            {
                Add(field.Name, "", field.GetValue(null));
            }

            foreach (var method in table.GetMethods(all).Where(method => !method.IsSpecialName && !method.Name.Contains('<') && method.Name != nameof(Texts.SlowCard)))
            {
                foreach (var (i, arguments) in Arguments(method).Index())
                {
                    Add(method.Name, $"{i}", method.Invoke(null, arguments));
                }
            }

            void Add(string name, string which, object? value)
            {
                foreach (var (i, text) in (value switch
                {
                    string one => [one],
                    Wording wording => [wording.ToString()],
                    IEnumerable<string> several => several,
                    ITuple tuple => Enumerable.Range(0, tuple.Length).Select(i => tuple[i]).OfType<string>(),
                    _ => Array.Empty<string>(),
                }).Index())
                {
                    said.Add(($"{table.Name}.{name}", $"{which}/{i}", text));
                }
            }
        }

        return said;
    });

    /// <summary>All of a kind for a switch, and else two or three that differ: the first of each together, then one after the other changed.</summary>
    private static IEnumerable<object?[]> Arguments(MethodInfo method)
    {
        var offered = method.GetParameters().Select((parameter, i) => ValuesOf(parameter.ParameterType, i + 1, new NullabilityInfoContext().Create(parameter).WriteState == NullabilityState.Nullable)).ToArray();
        yield return [.. offered.Select(values => values[0])];
        for (var i = 0; i < offered.Length; i++)
        {
            foreach (var other in offered[i].Skip(1))
            {
                yield return [.. offered.Select((values, k) => k == i ? other : values[0])];
            }
        }
    }

    private static object?[] ValuesOf(Type type, int place, bool canBeNull)
    {
        var bare = Nullable.GetUnderlyingType(type) ?? type;
        var word = $"word{place}";
        object?[] values = bare switch
        {
            _ when bare == typeof(string) => [word],
            _ when bare == typeof(int) => [7300 + place, 1, 0],
            _ when bare == typeof(long) => [7_300_000_000L + place, 73L],
            _ when bare == typeof(float) => [7300f + place],
            _ when bare == typeof(double) => [7300.5 + place],
            _ when bare == typeof(decimal) => [7300m + place],
            _ when bare == typeof(bool) => [true, false],
            _ when bare == typeof(char) => ['X'],
            _ when bare == typeof(DateTime) => [new DateTime(2024, 5, 6, 7, 8, 9)],
            _ when bare == typeof(TimeSpan) => [new TimeSpan(1, 2, 3)],
            _ when bare == typeof(Wording) => [new Wording(word, word)],
            _ when bare == typeof(string[]) => [new[] { word, word + "b" }, new[] { word }, Enumerable.Range(0, 40).Select(i => $"{word}n{i}").ToArray()],
            _ when bare == typeof(int[]) => [new[] { 7300 + place, 7400 + place }, new[] { 7300 + place }],
            _ when bare.IsAssignableFrom(typeof(string[])) && bare != typeof(object) => [new[] { word, word + "b" }, new[] { word }, Enumerable.Range(0, 40).Select(i => $"{word}n{i}").ToArray()],
            _ when bare.IsAssignableFrom(typeof((string, int)[])) => [new[] { (word, 7300 + place) }],
            _ when bare.IsEnum => [.. Enum.GetValues(bare)],
            _ when bare == typeof(Exception) => [new InvalidOperationException(word), new EditException(word), new IOException(word)],
            _ when bare == typeof(EditException) => [new EditException(word) { Reason = word }],
            _ when bare == typeof(LostWork) => [Made(typeof(LostWork))],
            _ when bare == typeof(EffectNote) => [new EffectNote(word, 7, "reason")],
            _ when bare == typeof(EffectLogEntry) => [new EffectLogEntry(new DateTime(2024, 5, 6), new EffectNote(word, 7, "reason"), 3)],
            _ when bare == typeof(ReadOnlySpan<string>) => throw new NotSupportedException(),
            _ when bare.GetInterfaces().Append(bare).Any(i => i == typeof(IEnumerable)) => [Empty(bare)],
            _ => [Made(bare)],
        };
        return canBeNull || bare != type ? [.. values, null] : values;

        static object Empty(Type list) => Array.CreateInstance(list.IsArray ? list.GetElementType()! : list.GetGenericArguments()[0], 0);

        // Its values do not matter for what stands around them.
        object Made(Type type)
        {
            if (type.GetConstructors().OrderBy(c => c.GetParameters().Length).FirstOrDefault() is { } constructor && type.Namespace!.StartsWith("FacetStage", StringComparison.Ordinal) && type != typeof(Gpu))
            {
                return constructor.Invoke([.. constructor.GetParameters().Select((parameter, i) => ValuesOf(parameter.ParameterType, i + 1, false)[0])]);
            }

            throw new NotSupportedException($"{type}");
        }
    }

    [Fact]
    public void Texts_AllHaveEnglish()
    {
        Assert.Contains(typeof(Texts), Tables);
        Assert.True(Tables.Length >= 6);
        var (japanese, english) = (All(Language.Japanese), All(Language.English));
        Assert.True(japanese.Count > 900, $"{japanese.Count}");
        None(english.Where(item => !InBoth.ContainsKey(item.Name) && Japanese().IsMatch(item.Text.TrimEnd([.. Marks]))).Select(item => $"{item.Name} {item.Case}: {item.Text}"));
        None(english.Where(item => item.Text.Contains("  ") && !item.Name.EndsWith("MaterialRow") && !item.Name.EndsWith("ExportFacts")).Select(item => $"{item.Name}: {item.Text}"));

        // Whoever is excused still has such letters, and is there.
        Assert.All(InBoth.Keys, name => Assert.Contains(english, item => item.Name == name && Japanese().IsMatch(item.Text)));
    }

    /// <summary>What the edits say stands beside them. Each sentence there is in both languages, but for the names that files have.</summary>
    [Fact]
    public void Edits_AllHaveEnglish()
    {
        Dictionary<string, string> others = new()
        {
            ["Blink.cs"] = "\"まばたき\"", ["LipSync.cs"] = "\"あ\", \"い\", \"う\", \"お\"", ["KeyCorrections.cs"] = "\"センター\" or \"左足ＩＫ\" or \"右足ＩＫ\"", ["MotionFiles.cs"] = "\"カメラ・照明\"", ["Speech.cs"] = "「[^」]*」",
            ["PoseCopy.cs"] = "'左'", ["EditSession.cs"] = "InvalidOperationException(",
        };
        var left = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Path.GetDirectoryName(TestPaths.Scenes)!, "src", "FacetStage.Edit"), "*.cs"))
        {
            var code = string.Join('\n', File.ReadLines(file).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            foreach (var start in new[] { "Say(", "= new(" })
            {
                for (var at = code.IndexOf(start, StringComparison.Ordinal); at >= 0; at = code.IndexOf(start, at + start.Length, StringComparison.Ordinal))
                {
                    var end = EndOf(code, at + start.Length);
                    code = code[..(at + start.Length)] + code[end..];
                }
            }

            left.AddRange(code.Split('\n').Where(line => Japanese().IsMatch(line) && !(others.TryGetValue(Path.GetFileName(file), out var name) && line.Contains(name, StringComparison.Ordinal))).Select(line => $"{Path.GetFileName(file)}: {line.Trim()}"));
        }

        Assert.Empty(left);

        // Behind the bracket that closes it. A bracket in a text is closed in the same one.
        static int EndOf(string code, int from)
        {
            for (var (depth, i) = (1, from); i < code.Length; i++)
            {
                depth += code[i] switch { '(' => 1, ')' => -1, _ => 0 };
                if (depth == 0)
                {
                    return i;
                }
            }

            return code.Length;
        }
    }

    /// <summary>What a text is given stands in both languages, equally often.</summary>
    [Fact]
    public void Texts_SamePlaceholders()
    {
        var (japanese, english) = (All(Language.Japanese), All(Language.English));
        Assert.Equal(japanese.Select(item => (item.Name, item.Case)), english.Select(item => (item.Name, item.Case)));
        var pairs = japanese.Zip(english).ToArray();
        Assert.True(pairs.Count(pair => Given(pair.First.Text).Length > 0) > 150);
        None(pairs.Where(pair => !OnlyInOne.ContainsKey(pair.First.Name) && !Given(pair.First.Text).SequenceEqual(Given(pair.Second.Text))).Select(pair => $"{pair.First.Name} {pair.First.Case}: {pair.First.Text} / {pair.Second.Text}"));

        static string[] Given(string text) => [.. GivenThings().Matches(text).Select(match => match.Value.Replace(",", "")).Order(StringComparer.Ordinal)];
    }

    /// <summary>A model, a bone or an expression has its English name; without one it keeps the Japanese one. What the project itself has is the same all the time.</summary>
    [Fact]
    public void English_NamesOfBones()
    {
        using var window = Opened();
        window.Dialogs.Names = question => question.Names with { Model = "Miku E", Bones = question.Names.Bones.SetItem(0, "root E").SetItem(1, "center E").SetItem(2, "") };
        window.Run(Command.EnglishNames);
        Ready(window);
        window.Do(form => form.Editor.WorkOn(0));
        var document = window.Get(form => form.Editor.Edit!.Document);
        var (model, data) = (document.Models[0], document.Models[0].Data!);
        string[] inFile = [.. data.Bones.Take(3).Select(bone => bone.Name)];
        var (before, morph) = (Shown(), data.Morphs.First(m => m.Panel == 1));
        Assert.Contains(model.Name.Text, before);
        Assert.Contains(inFile[1], before);
        Assert.Contains(morph.Name, before);

        window.Run(Command.EnglishMode);
        var after = Shown();
        Assert.Contains("Miku E", after);
        Assert.DoesNotContain(model.Name.Text, after);
        Assert.Contains("center E", after);
        Assert.DoesNotContain(inFile[1], after);
        Assert.Contains(inFile[2], after);
        Assert.Contains(morph.NameEnglish, after);
        Assert.DoesNotContain(morph.Name, after);

        // Where the camera and an accessory have the bones, too.
        window.Do(form =>
        {
            form.Editor.WorkOn(null);
            form.Editor.Do("x", (PmmDocument document) => SceneEdits.Follow(document, new PmmBoneRef(model.Number, 1), default));
        });
        Ready(window);
        window.Do(form =>
        {
            Assert.Equal(("Miku E", "center E"), (form.Panels.Camera.Models.Text, form.Panels.Camera.Bones.Text));
            Assert.Equal(model.BoneNames, form.Editor.Edit!.Document.Models[0].BoneNames);
            Assert.Equal(model.Name, form.Editor.Edit.Document.Models[0].Name);
            form.Editor.WorkOn(0);
        });
        Ready(window);
        window.Run(Command.EnglishMode);
        Assert.Equal(before, Shown());

        string[] Shown() => window.Get(form => (string[])
        [
            .. form.Side.Timeline.View.Rows.Select(row => row.Name), .. form.Panels.Boxes.Where(box => box.Kind != PanelKind.Camera).SelectMany(Parts).OfType<PanelCombo>().SelectMany(list => list.Items.Cast<string>()), .. form.Side.Timeline.Buttons.Target.Items.Cast<string>(),
            .. Parts(form.Head).OfType<Label>().Select(label => label.Text),
        ]);
    }

    /// <summary>All kinds of files that the program writes, made with the same steps in both languages.</summary>
    [Fact]
    public void English_SavesTheSameFiles()
    {
        var japanese = Written(Language.Japanese);
        var english = Written(Language.English);

        Assert.Equal(japanese.Keys.Order(StringComparer.Ordinal), english.Keys.Order(StringComparer.Ordinal));
        foreach (var ending in new[] { ".pmm", ".emm", ".emd", ".vmd", ".vpd", ".pmd", ".json", ".models" })
        {
            Assert.Contains(japanese.Keys, file => file.EndsWith(ending, StringComparison.Ordinal));
        }

        Assert.Empty(japanese.Where(file => !file.Value.AsSpan().SequenceEqual(english[file.Key])).Select(file => file.Key));
    }

    private Dictionary<string, byte[]> Written(Language language)
    {
        foreach (var folder in Directory.GetDirectories(_folder.Path))
        {
            Directory.Delete(folder, true);
        }

        Directory.CreateDirectory(Path.Combine(_folder.Path, "書いた物"));
        Speech.Current = language;
        using (var window = Opened())
        {
            window.Do(form => form.Editor.WorkOn(0));
            window.Dialogs.Names = question => question.Names with { Model = "Miku E", Bones = question.Names.Bones.SetItem(1, "center E") };
            window.Run(Command.EnglishNames);
            Ready(window);
            window.Do(form =>
            {
                var editor = form.Editor;
                editor.Do(Texts.MovingBones, document => PoseEdits.SetBone(document, 0, 1, new Vector3(1, 2, 3), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f)));
                editor.Do(Texts.ChangingMorph, document => PoseEdits.SetMorph(document, 0, 3, 0.5f));
                editor.Do(Texts.RegisteringMorphs, document => MorphEdits.RegisterAll(document, 0, new RegisterOptions(SetsCurves: true, WithPhysics: true)));
                editor.Do(Texts.AddingBlinks, document => Blink.Apply(document, 0, new BlinkOptions(100, 900, Seed: 5)));
                editor.GoTo(10);
                editor.Select(document => document with { Models = document.Models.SetItem(0, document.Models[0] with { Now = document.Models[0].Now with { Bones = [.. document.Models[0].Now.Bones.Select((bone, i) => bone with { IsSelected = i is 1 or 5 })] } }) });
            });
            window.Run(Command.Register);
            window.Run(Command.RegisterDisplay);
            window.Run(Command.CopyPose);
            window.Run(Command.PastePoseMirrored);
            window.Do(form => form.Editor.Select(document => KeyRanges.SelectAll(document, _ => true)));
            Save(Command.SavePose, "姿.vpd");
            Save(Command.SaveMotion, "動き.vmd");
            window.Do(form => form.Editor.WorkOn(null));
            window.Run(Command.RegisterCamera);
            window.Run(Command.RegisterLight);
            window.Run(Command.RegisterSelfShadow);
            window.Do(form => form.Editor.Select(document => KeyRanges.SelectAll(document, _ => true)));
            Save(Command.SaveMotion, "カメラ.vmd");
            window.Do(form => form.Editor.WorkOn(0));
            var effects = EffectFormTests.Show(window);
            _folder.Write(@"書いた物\a.fx", System.Text.Encoding.UTF8.GetBytes(EffectEditTests.Fills("1, 0, 0")));
            window.Dialogs.File = Path.Combine(_folder.Path, @"書いた物\a.fx");
            window.Do(_ => effects.ChooseRows([1]));
            window.Do(_ => effects.Do(EffectAction.ChooseFile));
            window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Effects is not null);
            Ready(window);
            window.Dialogs.SaveFile = Path.Combine(_folder.Path, @"書いた物\割り当て.emm");
            window.Do(_ => effects.Do(EffectAction.SaveAll));
            window.Dialogs.SaveFile = Path.Combine(_folder.Path, @"書いた物\ミク.emd");
            window.Do(_ =>
            {
                effects.ChooseRows([1]);
                effects.Do(EffectAction.SaveObject);
                effects.Close();
            });

            // The copies that the program makes by itself, with what is changed of the models.
            window.Do(form =>
            {
                using var auto = new AutoSave(Path.Combine(_folder.Path, @"書いた物\控え"), TimeSpan.FromDays(1), TimeProvider.System);
                var edit = form.Editor.Edit!;
                auto.Offer(_project, edit.Document, edit.Effects, null, edit.Content.Drafts);
                auto.WriteNow();
                Assert.Null(auto.Problem);
                foreach (var copy in Directory.GetFiles(Path.Combine(_folder.Path, @"書いた物\控え"), "*", SearchOption.AllDirectories).Where(copy => !copy.EndsWith(".lock", StringComparison.Ordinal)))
                {
                    // Before it goes with its AutoSave, and without the names that are given by chance, and the time.
                    var to = Path.Combine(_folder.Path, "書いた物", "copy" + Path.GetExtension(copy));
                    File.Copy(copy, to, true);
                    if (JsonOf(to) is { } note)
                    {
                        Assert.True(note.Remove("time"));
                        File.WriteAllText(to, note.ToJsonString());
                    }
                }
            });
            (window.Dialogs.Yes, window.Dialogs.Choice) = (true, (_, choices) => Array.IndexOf(choices, Texts.UseButton) is >= 0 and var use ? use : 0);
            Save(Command.SaveExtendedModel, "拡張.pmd");
            Ready(window);
            window.Dialogs.SaveAs = Path.Combine(_folder.Path, @"書いた物\作品.pmm");
            window.Run(Command.SaveAs);
            window.WaitUntil(form => File.Exists(window.Dialogs.SaveAs) && !form.Editor.Project!.IsUnsaved);
            window.Run(Command.Antialiasing);

            void Save(Command command, string name)
            {
                window.Dialogs.SaveFile = Path.Combine(_folder.Path, "書いた物", name);
                Assert.True(window.Get(form => form.Commands.CanRun(command)), $"{command}");
                window.Run(command);
                Ready(window);
                Assert.True(File.Exists(window.Dialogs.SaveFile), $"{command}: {window.Get(form => form.Notice.Message)}");
            }
        }

        Speech.Current = Language.Japanese;
        var files = Directory.GetFiles(Path.Combine(_folder.Path, "書いた物"), "*").ToDictionary(file => Path.GetFileName(file)!, File.ReadAllBytes);

        // Of the settings only the language itself, which this has not switched.
        files["settings.json"] = File.ReadAllBytes(Path.Combine(_folder.Path, "設定", "settings.json"));
        return files;
    }

    private static JsonObject? JsonOf(string file) => file.EndsWith(".json", StringComparison.Ordinal) ? JsonNode.Parse(File.ReadAllBytes(file))!.AsObject() : null;

    /// <summary>What was open says all in English at once, and then in Japanese as before: each text, and each place to the pixel.</summary>
    [Fact]
    public void English_SwitchesOpenWindows()
    {
        using var window = Opened();
        window.Run(Command.AssignEffects);
        window.Run(Command.EffectLog);
        window.Run(Command.OtherWindow);
        window.Do(form =>
        {
            form.Panels[PanelKind.Morph].Fold(true);
            form.Editor.Do(Texts.MovingBones, document => PoseEdits.SetBone(document, 0, 1, Vector3.One, Quaternion.Identity));
            form.PerformLayout();
        });
        Ready(window);
        var before = Said();
        Assert.Contains(before, line => line.Contains("元に戻す: ボーンの移動"));

        window.Run(Command.EnglishMode);
        Assert.Equal(Language.English, new PlayerSettings(Settings).Language);
        var english = Said();
        var names = window.Get(form => form.Editor.Edit!.Document.Models[0] is var model ? model.BoneNames.Concat(model.MorphNames).Select(name => name.Text).Append(model.Name.Text).ToHashSet() : null)!;
        Assert.DoesNotContain(english, line => line.Split('\t') is var parts && Japanese().IsMatch(parts[1]) && !names.Contains(parts[1]) && !parts[1].Contains("作品.pmm") && !parts[1].Contains(_folder.Path) && !Marks.Contains(parts[1]));
        Assert.Contains(english, line => line.Contains("undo: move bones"));

        window.Run(Command.EnglishMode);
        Assert.Equal(Language.Japanese, new PlayerSettings(Settings).Language);
        Assert.Equal(before, Said());

        // Where a text stands, what it says, and its place.
        string[] Said() => window.Get(form => form.Home.Windows.Concat(form.OwnedForms).SelectMany(each => Parts(each).Prepend(each)).Where(part => part is not StageView).SelectMany(part => (string[])
        [
            $"{part.GetType().Name} {part.Name}\t{(part is NumberBox or ValueBox ? "" : part.Text)}\t{part.Bounds}", $"{part.Name} heard\t{part.AccessibleName}", $"{part.Name} described\t{part.AccessibleDescription}",
            $"{part.Name} tip\t{TipOf(part)}", .. part is ToolStrip strip ? Items(strip.Items).Select(item => $"item\t{item.Text}") : [], .. part is ListView list ? list.Columns.Cast<ColumnHeader>().Select(column => $"column\t{column.Text}") : [],
            .. part is PanelCombo combo ? combo.Items.Cast<string>().Select(item => $"list\t{item}") : [],
        ]).Where(line => !line.EndsWith('\t') && !line.Contains(" fps")).ToArray());
    }

    private static string TipOf(Control part)
    {
        for (var owner = part; owner is not null; owner = owner.Parent)
        {
            if (owner.GetType().GetField("_tips", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(owner) is ToolTip tips && tips.GetToolTip(part) is { Length: > 0 } tip)
            {
                return tip;
            }
        }

        return "";
    }

    /// <summary>Each window and each small one that asks something: every text has its room, and nothing lies on anything else.</summary>
    [Theory]
    [InlineData(Language.English, 96)]
    [InlineData(Language.English, 144)]
    [InlineData(Language.Japanese, 96)]
    [InlineData(Language.Japanese, 144)]
    [InlineData(Language.English, 120)]
    [InlineData(Language.English, 192)]
    [InlineData(Language.English, 288)]
    [InlineData(Language.Japanese, 288)]
    public void English_NothingIsCutOff(Language language, int dpi)
    {
        var problems = new List<string>();
        var names = PmmFiles.UserFile(@"Accessory\negi.x");
        using var window = Opened();
        if (language == Language.English)
        {
            window.Run(Command.EnglishMode);
        }

        // With all that has a row or a list of its own.
        window.Dialogs.File = names;
        window.Do(form => form.Editor.WorkOn(null));
        window.Run(Command.LoadAccessory);
        Ready(window);
        Assert.Single(window.Get(form => form.Editor.Edit!.Document.Accessories));
        window.Run(Command.AssignEffects);
        window.Run(Command.EffectLog);
        foreach (var isCamera in new[] { false, true })
        {
            window.Do(form =>
            {
                form.Editor.WorkOn(isCamera ? null : 0);
                form.Rescale(dpi);
            });
            window.ResizeBeyondTheScreen(1290 * dpi / 96, 900 * dpi / 96);
            window.Do(form =>
            {
                // Windows makes no window much larger than the screens; at 300 % the panels scroll then.
                Assert.False(dpi < 288 && (form.Panels.HorizontalScroll.Visible || form.Panels.VerticalScroll.Visible || form.Side.VerticalScroll.Visible || form.Values.HorizontalScroll.Visible));
                Look(form, isCamera ? "main_camera" : "main_model", isWhole: false);
                foreach (var box in form.Panels.Boxes.Where(box => box.CanFold))
                {
                    box.Fold(true);
                }

                form.PerformLayout();
                Look(form, isCamera ? "main_camera_folded" : "main_model_folded", isWhole: false);
                foreach (var box in form.Panels.Boxes)
                {
                    box.Fold(false);
                }
            });

            // The narrowest window that there can be.
            window.ResizeBeyondTheScreen(480 * dpi / 96, 400 * dpi / 96);
            window.Do(form =>
            {
                Look(form, isCamera ? "main_camera_narrow" : "main_model_narrow", isWhole: false);
                Assert.All(form.Head.Controls.Cast<Control>().Concat(form.Bar.Controls.Cast<Control>()).Where(part => part.Visible), part => Assert.True(part.Parent!.ClientRectangle.Contains(part.Bounds), $"'{part.Text}' {part.Bounds} is not in {part.Parent.ClientRectangle}"));
            });
        }

        window.Do(form =>
        {
            foreach (var each in form.OwnedForms.Cast<BesideForm>())
            {
                each.Rescale(dpi);
                each.Size = each.MinimumSize;
                Look(each, each.GetType().Name);
            }
        });

        // What asks for numbers does so with what the program itself puts into it.
        var asked = new Dictionary<Command, NumbersQuestion>();
        Command[] asking =
        [
            Command.EnterValues, Command.CorrectCameraKeys, Command.CorrectBoneKeys, Command.CorrectMorphKeys, Command.AddCentreBias, Command.ScaleRange, Command.OutputSize, Command.GroundShadowColor, Command.EdgeSize,
            Command.EdgeColor, Command.ShiftLipKeys, Command.Blink, Command.GravitySettings, Command.ConvertPhysicsKeys,
        ];
        var (first, parent, order, toons, english) = ((FileQuestion?)null, (ParentQuestion?)null, new List<OrderQuestion>(), (ToonQuestion?)null, (EnglishNamesQuestion?)null);
        window.Dialogs.Parent = question => { parent = question; return null; };
        window.Dialogs.Order = question => { order.Add(question); return null; };
        window.Dialogs.Toons = question => { toons = question; return null; };
        window.Dialogs.Names = question => { english = question; return null; };
        window.Do(form => form.Editor.GoTo(10));
        window.Do(form => form.Editor.Do("x", document => MorphEdits.RegisterAll(PoseEdits.SetMorph(Moved(document), 0, document.Models[0].Data!.Morphs.ToList().FindIndex(m => m.Panel == 3), 0.5f), 0, new RegisterOptions(SetsCurves: true, WithPhysics: true))));
        window.Run(Command.RegisterLips);
        foreach (var isCamera in new[] { false, true })
        {
            window.Do(form =>
            {
                form.Editor.WorkOn(isCamera ? null : 0);
                form.Editor.Select(document => KeyRanges.SelectAll(Moved(document), _ => true));
            });
            foreach (var command in asking.Where(command => !asked.ContainsKey(command) && window.Get(form => form.Commands.CanRun(command))))
            {
                window.Dialogs.Numbers = question => { asked[command] = question; return null; };
                window.Run(command);
            }

            foreach (var command in new[] { Command.OuterParent, Command.DrawOrder, Command.CalculationOrder, Command.EditAccessories, Command.ToonTextures, Command.EnglishNames }.Where(command => window.Get(form => form.Commands.CanRun(command))))
            {
                window.Run(command);
            }
        }

        Assert.Empty(asking.Except(asked.Keys));
        Assert.True((parent, toons, english, order.Count) is ({ }, { }, { }, >= 3), $"{parent} {toons} {english} {order.Count}");
        var singing = Speech.In(language, () => new NumbersQuestion(Texts.VoiceTitle, []) { Choice = new(Texts.VoiceName, ["a", "b"]), Note = Texts.VoiceNote });
        var error = Record(() =>
        {
            foreach (var (command, question) in asked.Append(new(Command.LipSync, singing)))
            {
                using var form = new NumbersForm(question);
                form.Rescale(dpi);
                Look(form, $"numbers_{command}");
            }

            foreach (var (i, question) in order.Index())
            {
                using var form = new OrderForm(question);
                form.Rescale(dpi);
                Look(form, $"order_{i}");
            }

            using var parents = new ParentForm(parent!);
            using var toon = new ToonForm(toons!);
            using var name = new EnglishNamesForm(english!);
            using var comment = new CommentForm("Miku", "a comment");
            using var folder = new MmdFolderForm(null);
            using var progress = new ExportProgressForm(new RunningExport(@"C:\films\dance.avi", 100_000));
            var plan = new FilmPlan(0, 99_999, 60, 1920, 1080, true, true);
            using var baking = new ExportProgressForm(new RunningExport(@"C:\films\dance_baked.pmm", 100_000), isBake: true);
            using var bake = new BakeForm(BakeFormTests.Question());
            using var many = new LongTextForm(Texts.NotBaked, string.Join(Environment.NewLine, Enumerable.Repeat(Texts.BakeAbout, 30)), isFirstUsual: true, [Texts.OpenFolderButton, Texts.OkButton]);
            using var film = new ExportForm(ExportQuestion.For(@"C:\films\dance.avi", plan, new ExportOptions(), ExportFormTests.Codecs(), p => p.Count * p.PictureSize));
            using var mp4 = new ExportForm(ExportQuestion.For(@"C:\films\dance.mp4", plan, new ExportOptions(), ExportFormTests.Codecs(), _ => 1));
            using var pictures = new ExportForm(ExportQuestion.For(@"C:\films\dance.avi", plan, new ExportOptions(), ExportFormTests.Codecs(), _ => 1));
            pictures.Kinds.SelectedIndex = pictures.Kinds.Items.Count - 1;
            using var odd = new ExportForm(ExportQuestion.For(@"C:\films\dance.mp4", plan with { Width = 16383, Height = 16383 }, new ExportOptions(), ExportFormTests.Codecs() with { Mp4ProblemOf = Mp4Film.ProblemOf }, _ => 1));
            parents.Rescale(dpi);
            toon.Rescale(dpi);
            name.Rescale(dpi);
            comment.Rescale(dpi);
            folder.Rescale(dpi);
            progress.Rescale(dpi);
            baking.Rescale(dpi);
            BakeFormTests.Settle(bake);
            bake.Rescale(dpi);
            many.Rescale(dpi);
            film.Rescale(dpi);
            mp4.Rescale(dpi);
            pictures.Rescale(dpi);
            odd.Rescale(dpi);
            foreach (var (form, what) in new (Form, string)[]
                { (parents, "parent"), (toon, "toons"), (name, "english_names"), (comment, "comment"), (folder, "mmd_folder"), (progress, "export_progress"), (baking, "bake_progress"), (bake, "bake"), (many, "long_text"), (film, "export_avi"), (mp4, "export_mp4"), (pictures, "export_pictures"), (odd, "export_odd") })
            {
                Look(form, what);
            }
        });
        Assert.True(error is null, error?.ToString());
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Distinct()));

        // A bone and an expression at frame 0 with something to correct.
        static PmmDocument Moved(PmmDocument document) => PoseEdits.SetBone(document, 0, 1, new Vector3(1, 2, 3), Quaternion.Identity);

        void Look(Form form, string what, bool isWhole = true)
        {
            Inside(problems, dpi, form, what, isWhole);
        }
    }

    /// <summary>Whatever the screen: with all that has a row or a list, the window comes to every scaling of Windows, also from one far away. Nothing is thrown, and each name can be read in the open list.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Japanese)]
    public void English_EveryScaling_IsReached(Language language)
    {
        using var window = Opened();
        if (language == Language.English)
        {
            window.Run(Command.EnglishMode);
        }

        window.Dialogs.File = PmmFiles.UserFile(@"Accessory\negi.x");
        window.Do(form => form.Editor.WorkOn(null));
        window.Run(Command.LoadAccessory);
        Ready(window);
        var problems = new List<string>();
        foreach (var dpi in new[] { 288, 96, 480, 96, 120, 384, 336 })
        {
            foreach (var place in new int?[] { null, 0 })
            {
                window.Do(form =>
                {
                    try
                    {
                        form.Editor.WorkOn(place);
                        form.Rescale(dpi);
                    }
                    catch (ArgumentException error)
                    {
                        problems.Add($"{dpi} {place}: {error}");
                    }

                    // Windows opens a list at least as wide as it is when closed.
                    problems.AddRange(Parts(form).OfType<PanelCombo>().SelectMany(combo => combo.Items.Cast<string>().Where(name => TextRenderer.MeasureText(name, combo.Font).Width > Math.Max(combo.DropDownWidth, combo.Width))
                        .Select(name => $"{dpi} {combo.Name}: '{name}' has {combo.DropDownWidth} of {combo.Width}")));
                });
            }
        }

        None(problems);
    }

    /// <summary>In English the panel is wider, and its list at 300 % wider than what a long name usually gets.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Japanese)]
    public void English_AccessoryAt300Percent_ComesIntoTheList(Language language)
    {
        using var window = Opened();
        if (language == Language.English)
        {
            window.Run(Command.EnglishMode);
        }

        window.Dialogs.File = PmmFiles.UserFile(@"Accessory\negi.x");
        window.Do(form => form.Editor.WorkOn(null));
        window.Do(form => form.Rescale(288));
        window.Run(Command.LoadAccessory);
        Ready(window);
        window.Do(form => Assert.Contains(Parts(form).OfType<PanelCombo>(), combo => combo.Items.Contains("negi.x")));
    }

    /// <summary>Each text that has no room, and all that lies on something else.</summary>
    /// <param name="isWhole">Whether all has to lie within the window; else it can be scrolled.</param>
    private static void Inside(List<string> problems, int dpi, Control parent, string where, bool isWhole)
    {
        var parts = parent.Controls.Cast<Control>().Where(part => part.Visible || isWhole && !parent.Visible).Where(part => part is not (StageView or MenuStrip or MdiClient)).ToArray();
        foreach (var part in parts)
        {
            var here = $"{where} {part.GetType().Name} '{part.Name}' '{part.Text}' {part.Bounds}";
            // What a tab shows is no part of it here, but stands on it.
            var isPage = part is TabControl or EffectListView;
            problems.AddRange(parts.Where(other => other != part && !isPage && other is not TabControl && other.Bounds.IntersectsWith(part.Bounds)).Select(other => $"{here} lies on '{other.Text}' {other.Bounds}"));
            if (isWhole && parent is Form && !parent.ClientRectangle.Contains(part.Bounds))
            {
                problems.Add($"{here} is not in {parent.ClientRectangle}");
            }

            if (part.Text.Length > 0 && part is Label { AutoEllipsis: false } or ButtonBase or PanelCombo)
            {
                // The mark of a check box, or the arrow of a list, has its room too.
                var beside = part is CheckBox { Appearance: Appearance.Normal } or RadioButton { Appearance: Appearance.Normal } ? 16 * dpi / 96 : part is PanelCombo ? SystemInformation.VerticalScrollBarWidth * dpi / 96 : 0;
                var isLong = part is Label and not TurnedLabel { IsTurned: true } && part.Height > 1.8f * part.Font.Height;
                var needs = isLong ? TextRenderer.MeasureText(part.Text, part.Font, new System.Drawing.Size(part.Width, 0), TextFormatFlags.WordBreak) : TextRenderer.MeasureText(part.Text, part.Font);
                if (part is TurnedLabel { IsTurned: true })
                {
                    needs = new System.Drawing.Size(needs.Height, needs.Width);
                }

                // A label begins a second line earlier than its measure says; it likes to have some space around, which does not count.
                if (needs.Width + beside > part.Width + 1 || part is Label and not TurnedLabel && part.GetPreferredSize(new System.Drawing.Size(part.Width, 0)).Height > part.Height + (part.Font.Height / 2) || needs.Height > part.Height + 1 && part is not PanelCombo)
                {
                    problems.Add($"{here} needs {needs} and {beside}");
                }
            }

            if (part is ListView { View: System.Windows.Forms.View.Details, HeaderStyle: not ColumnHeaderStyle.None } list)
            {
                problems.AddRange(list.Columns.Cast<ColumnHeader>().Where(column => TextRenderer.MeasureText(column.Text, list.Font).Width > column.Width).Select(column => $"{here} column '{column.Text}' has {column.Width}"));
            }

            if (part is PanelCombo combo)
            {
                // Closed, those with names out of a model may be cut; the kinds of curve are ours.
                var room = combo.Name == "曲線の種類" ? combo.Width - (SystemInformation.VerticalScrollBarWidth * dpi / 96) + 1 : int.MaxValue;
                problems.AddRange(combo.Items.Cast<object>().Where(item => TextRenderer.MeasureText(combo.GetItemText(item), combo.Font).Width > room).Select(item => $"{here} closed '{item}' has {room}"));
                problems.AddRange(combo.Items.Cast<object>().Where(item => TextRenderer.MeasureText(combo.GetItemText(item), combo.Font).Width > Math.Max(combo.DropDownWidth, combo.Width)).Select(item => $"{here} list '{item}' has {combo.DropDownWidth}"));
            }

            Inside(problems, dpi, part, where, isWhole: false);
        }
    }

    /// <summary>What lasts turns with the window, and still goes when it is over, however often the language was switched meanwhile.</summary>
    [Fact]
    public void English_WhatLasts_TurnsAndEnds()
    {
        using var window = Opened();
        window.Run(Command.HideModel);
        window.Do(form => Assert.Contains("「モデル非表示」がオン", form.Notice.Message));
        window.Run(Command.EnglishMode);
        window.Do(form => Assert.False(Japanese().IsMatch(form.Notice.Message), form.Notice.Message));
        window.Do(form => Assert.True(form.Notice.Message.Length > 0));
        window.Run(Command.HideModel);
        window.Do(form => Assert.Equal("", form.Notice.Message));

        // A file that is still being read when the language is switched, twice, from the one to the other.
        for (var i = 0; i < 2; i++)
        {
            using var goes = new ManualResetEventSlim();
            window.Do(form =>
            {
                form.Editor.Reading = () => goes.Wait(PlayerWindow.Patience);
                window.Dialogs.File = _model;
                form.Commands.Run(Command.LoadModel);
                var waits = form.Notice.Message;
                form.Commands.Run(Command.EnglishMode);
                Assert.True(form.Notice.IsWaiting);
                Assert.NotEqual(waits, form.Notice.Message);
                Assert.Equal(Speech.IsEnglish, !Speech.HasJapanese(form.Notice.Message));
                form.Editor.Reading = null;
            });
            goes.Set();
            window.WaitUntil(form => !form.Editor.IsReading && form.Editor.CanEdit && !form.Notice.IsWaiting);
            Assert.Equal("", window.Get(form => form.Notice.Message));
        }
    }

    /// <summary>Another thread writes a film, and has something to say, while the language goes to and fro.</summary>
    [Fact]
    public void English_SwitchedWhileAFilmIsWritten()
    {
        using var window = Opened();
        window.Dialogs.SaveFile = Path.Combine(_folder.Path, "a.avi");
        window.Dialogs.Export = question =>
        {
            using var form = new ExportForm(question);
            (form.First.Text, form.Last.Text) = ("0", "40");
            return form.Answer;
        };
        var (begun, switched, mixed, unanswered) = (0, 0, 0, 0);

        // The film is quicker than the window on a PC that has much to do. So some of its pictures wait until a switch has begun, and are then drawn and written while the window turns.
        const int between = 8, times = 5;
        window.Session.DrawingFilm = (picture, _) =>
        {
            if (!SpinWait.SpinUntil(() => Volatile.Read(ref begun) >= picture / between, PlayerWindow.Patience))
            {
                unanswered++;
            }
        };
        window.Dialogs.WhileExporting = (form, _) =>
        {
            Interlocked.Increment(ref begun);
            form.SwitchLanguage();
            switched++;
            Speak(1000);
        };
        window.Dialogs.HasRealProgress = true;

        // As the threads that write and draw do when something is wrong: a text in both languages is made while the window turns.
        using var isOver = new ManualResetEventSlim();
        var speaking = new Thread(() =>
        {
            while (!isOver.IsSet)
            {
                Speak(1);
            }
        }) { IsBackground = true };
        speaking.Start();
        try
        {
            window.Run(Command.ExportFilm);
            window.WaitUntil(form => !form.Editor.IsExporting);
        }
        finally
        {
            isOver.Set();
        }

        Assert.True(speaking.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, mixed);
        Assert.Equal(switched % 2 == 0 ? Language.Japanese : Language.English, Speech.Current);
        Assert.Equal(Speech.In(Speech.Current, () => Texts.PlainName(Command.Save)), window.Get(form => form.Menu.ItemOf(Command.Save).Text!.Split('(')[0]));
        Assert.Equal(0, unanswered);
        Assert.True(switched >= times && File.Exists(window.Dialogs.SaveFile), $"{switched} {window.Get(form => form.Notice.Message)}");
        Assert.Single(window.Dialogs.Exported);
        Assert.Null(window.Session.Failure);

        void Speak(int times)
        {
            for (var i = 0; i < times; i++)
            {
                var text = Wording.Of(() => Texts.NotExported);
                if (!Speech.HasJapanese(text.In(Language.Japanese)) || Speech.HasJapanese(text.In(Language.English)))
                {
                    Interlocked.Increment(ref mixed);
                }
            }
        }
    }

    /// <summary>Who has never chosen gets the language of Windows. Then what was chosen counts, and is there again; what is no language counts as nothing.</summary>
    [Theory]
    [InlineData("", "ja", Language.Japanese)]
    [InlineData("", "en", Language.English)]
    [InlineData("", "de", Language.English)]
    [InlineData("\"language\": \"Japanese\"", "en", Language.Japanese)]
    [InlineData("\"language\": \"English\"", "ja", Language.English)]
    [InlineData("\"language\": \"Klingon\"", "ja", Language.Japanese)]
    [InlineData("\"language\": 1", "ja", Language.Japanese)]
    public void Start_FollowsWindows(string written, string windows, Language expected)
    {
        var file = _folder.Write("settings.json", System.Text.Encoding.UTF8.GetBytes($$"""{ {{written}} }"""));
        Assert.Equal(expected, Speech.AtStart(new PlayerSettings(file).Language, windows));
        var settings = new PlayerSettings(file);
        Assert.Null(settings.Keep(Language.English));
        Assert.Equal((Language.English, Language.English), (settings.Language!.Value, new PlayerSettings(file).Language!.Value));
        Assert.Equal("English", (string?)JsonNode.Parse(File.ReadAllText(file))!["language"]);
    }

    /// <summary>In no menu two items have the same letter for the keyboard.</summary>
    [Theory]
    [InlineData(Language.Japanese)]
    [InlineData(Language.English)]
    public void Access_KeysAreUnique(Language language)
    {
        var error = Record(() =>
        {
            Speech.Current = language;
            using var menu = new FacetStage.Viewer.MainMenu(new CommandTable(), () => null, _ => false);
            var twice = new List<string>();
            Look("", menu.Items);
            Assert.Empty(twice);

            void Look(string name, ToolStripItemCollection items)
            {
                var keys = items.OfType<ToolStripMenuItem>().Select(item => (item.Text, Key: AccessKey().Match(item.Text!.Replace("&&", "")).Groups[1].Value.ToUpperInvariant())).ToArray();
                twice.AddRange(keys.Where(item => item.Key.Length > 0).GroupBy(item => item.Key).Where(same => same.Count() > 1).Select(same => $"{name}: {string.Join(", ", same.Select(item => item.Text))}"));
                foreach (var item in items.OfType<ToolStripMenuItem>().Where(item => item.HasDropDownItems))
                {
                    Look(item.Text!, item.DropDownItems);
                }
            }
        });
        Assert.True(error is null, error?.ToString());
    }

    private static void None(IEnumerable<string> found) => Assert.True(!found.Any(), string.Join(Environment.NewLine, found));

    private string Settings => Path.Combine(_folder.Path, "設定", "settings.json");

    private string _model = "", _project = "";

    /// <summary>A model with English names, by the commands of the window and with its real drawing.</summary>
    private PlayerWindow Opened()
    {
        _model = ModelDraftTests.Miku(_folder);
        var document = ModelDraftTests.Project(_model).Document;
        using var stream = new MemoryStream();
        PmmWriter.Write(stream, document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } });
        _project = _folder.Write("作品.pmm", stream.ToArray());
        var window = new PlayerWindow(_gpu.Gpu, Settings, null, PmmFiles.Recording);
        window.Open(_project);
        return window;
    }

    private static void Ready(PlayerWindow window)
    {
        window.WaitUntil(form => form.Editor.CanEdit);
        window.WaitForPictures(2);
    }

    /// <summary>On a thread as that of a window.</summary>
    private static Exception? Record(Action action)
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
        return error;
    }

    private static IEnumerable<Control> Parts(Control parent) => parent.Controls.Cast<Control>().SelectMany(part => Parts(part).Prepend(part));

    private static IEnumerable<ToolStripItem> Items(ToolStripItemCollection items) =>
        items.Cast<ToolStripItem>().SelectMany(item => item is ToolStripMenuItem { HasDropDownItems: true } menu ? Items(menu.DropDownItems).Prepend(item) : [item]);

    [GeneratedRegex("^(Draft|Effect|Motion|Save|Timeline)?Texts$")]
    private static partial Regex TableName();

    [GeneratedRegex(@"[\u3001-\u30ff\u4e00-\u9fff\uff00-\uffef]")]
    private static partial Regex Japanese();

    [GeneratedRegex(@"word\d+(?:b|n\d+)?|7,?[34]0\d")]
    private static partial Regex GivenThings();

    [GeneratedRegex("&(.)")]
    private static partial Regex AccessKey();
}
