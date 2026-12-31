using System.Numerics;
using System.Text;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using FacetStage.Viewer;
using Xunit;

namespace FacetStage.Tests;

/// <summary>What a project says about its models when they are not what they were.</summary>
public sealed partial class LanguageTests
{
    private const string LongBone = "とても長い名前のボーン・左の指先", Chinese = "头发";

    /// <summary>A model that has changed since the project was made, one that is not there any more, and what hangs on them. All of it is in the list in the language of the window, and turns with it.</summary>
    [Fact]
    public void English_NoticesOfModels_Turn()
    {
        var file = Changed();
        using var window = Opened();
        window.Dialogs.Project = file;
        window.Run(Command.Open);
        window.WaitUntil(form => !form.Notice.IsWaiting && form.WarningList.Text.Contains("見分けられない"));
        var japanese = Lines();
        string[] expected =
        [
            "・モデル「人形」のファイルに、動きのあるボーン「なくなる」がありません。その動きは使いません。",
            "・モデル「人形」のファイルに、動きのあるモーフ「なくなる顔」がありません。その動きは使いません。",
            $"・モデル「人形」のファイルが、作品を作ったときと違います。作品で使っているボーン「{Chinese}」とモーフ「笑い简」は、作品の中の名前だけでは見分けられないので、数や場所で合わせました。別の物に付いていないか、確かめてください。元のモデルのファイルに戻せば、正しく合います。",
            $"・モデル「人形」のファイルが、作品を作ったときと違います。カメラの追従先になるボーン「{Chinese}」は、作品の中の名前だけでは見分けられないので、数や場所で合わせました。別の物に付いていないか、確かめてください。元のモデルのファイルに戻せば、正しく合います。",
            "・モデル「小物」の外部親になるモデル（番号 77）かボーンがありません。その間は、親なしで動かします。",
        ];
        Assert.All(expected, line => Assert.Contains(line, japanese));

        window.Run(Command.EnglishMode);
        var english = Lines();
        Assert.Equal(japanese.Length, english.Length);
        string[] translated =
        [
            "- The file of the model \"Doll\" does not have this bone, which the project moves: \"なくなる\". Its motion is not used.",
            "- The file of the model \"Doll\" does not have this facial expression, which the project moves: \"なくなる顔\". Its motion is not used.",
            "- The file of the model \"Doll\" is not the one with which the project was made. The names in the project are not enough to tell these apart: the bone \"Hair\" and the facial expression \"Smile\" that the project uses. They were matched by their number or place. "
                + "Please check that nothing is on the wrong one. With the earlier file of the model everything is right again.",
            "- The file of the model \"Doll\" is not the one with which the project was made. The names in the project are not enough to tell this apart: the bone \"Hair\", which the camera follows. It was matched by its number or place. "
                + "Please check that nothing is on the wrong one. With the earlier file of the model everything is right again.",
            "- The outside parent of the model \"Prop\" is a model (number 77) or a bone that is not there. As long as that is so, it moves without a parent.",
        ];
        Assert.All(translated, line => Assert.Contains(line, english));
        Assert.DoesNotContain(english, line => Speech.HasJapanese(line) || line.Contains(Heading));

        window.Run(Command.EnglishMode);
        Assert.Equal(japanese, Lines());

        string[] Lines() => window.Get(form => form.WarningList.Text).Split(Environment.NewLine);
    }

    /// <summary>In lists and steps a model and its parts are called as its file calls them: the letters that a project cannot have, and what it cuts off, are there. The English window has the English names, and those where there is none.</summary>
    [Fact]
    public void Names_AreThoseOfTheFile_InBoth()
    {
        var data = Doll([(LongBone, ""), (Chinese, "Hair")], [("笑い简", "")]);
        (data.Name, data.NameEnglish) = ("模型简体", "");
        var model = ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", data).Models[0];
        var step = Texts.Registering(Wording.Of(() => SpokenNames.OfBone(model, 0)));
        foreach (var (language, hair) in new[] { (Language.Japanese, Chinese), (Language.English, "Hair") })
        {
            Speech.Current = language;
            Assert.Equal("模型简体", SpokenNames.Of(model));
            Assert.Equal([LongBone, hair], SpokenNames.OfBones(model));
            Assert.Equal(["笑い简"], SpokenNames.OfMorphs(model));
            Assert.Contains(LongBone, step.ToString());

            // Without the file there is only what the project has.
            var gone = model with { Data = null };
            Assert.Equal("a.pmx", SpokenNames.Of(gone));
            Assert.Equal(ListedNames.Bones(gone), SpokenNames.OfBones(gone));
            Assert.Equal(language == Language.Japanese ? "（名前なし）" : "(no name)", SpokenNames.OfBones(gone)[1]);
        }
    }

    /// <summary>What the camera follows and what an accessory hangs on: their lists have the new English names at once, and the earlier ones when that is taken back.</summary>
    [Fact]
    public void English_NamesOfBones_AreNewInTheChoosers()
    {
        using var window = Opened();
        window.Run(Command.EnglishMode);
        var hat = _folder.Write("hat.x", Encoding.ASCII.GetBytes("xof 0303txt 0032\nMesh { 3; 0;0;0;, 1;0;0;, 0;1;0;; 1; 3;0,1,2;; }"));

        // In their keys as well: what is in none goes when the window turns to something else.
        window.Do(form =>
        {
            form.Editor.WorkOn(null);
            form.Editor.Do("x", (PmmDocument document) => ModelEdits.AddAccessory(document, hat));
        });
        Ready(window);
        window.Do(form => form.Editor.Do("y", (PmmDocument document) =>
        {
            var (bone, accessory) = (new PmmBoneRef(document.Models[0].Number, 1), document.Accessories[0]);
            return SceneEdits.Follow(document, bone, default) with
            {
                Camera = [document.Camera[0] with { Follow = bone }],
                Accessories = [accessory with { Now = accessory.Now with { Parent = bone }, Keys = [accessory.Keys[0] with { Parent = bone }] }],
            };
        }));
        Ready(window);
        var before = Shown();
        Assert.All(before, list => Assert.True(list.Length > 1 && list[0].Length > 0));
        window.Dialogs.Names = question => question.Names with { Bones = question.Names.Bones.SetItem(1, "center E").SetItem(2, "") };
        window.Do(form => form.Editor.WorkOn(0));
        window.Run(Command.EnglishNames);
        Ready(window);
        var after = Shown();

        // To turn to the camera is a step as well.
        for (var i = 0; i < 2; i++)
        {
            window.Run(Command.Undo);
            Ready(window);
        }

        Assert.NotEqual("center E", window.Get(form => form.Editor.Edit!.Document.Models[0].Data!.Bones[1].NameEnglish));
        Assert.Equal(before, Shown());
        foreach (var (was, now) in before.Zip(after))
        {
            Assert.Equal((was.Length, "center E"), (now.Length, now[0]));
            Assert.Equal(was.Skip(1).Index().Where(name => name.Index is not (1 or 2)), now.Skip(1).Index().Where(name => name.Index is not (1 or 2)));
            Assert.Equal((window.Get(form => form.Editor.Edit!.Document.Models[0].Data!.Bones[2].Name), "center E"), (now[3], now[2]));
        }

        // What is chosen, and all names, for the camera and for the accessory.
        string[][] Shown()
        {
            window.Do(form => form.Editor.WorkOn(null));
            Ready(window);
            return window.Get(form => new[] { form.Panels.Camera.Bones, form.Panels.Accessory.Bones }.Select(list => (string[])[list.Text, .. list.Items.Cast<string>()]).ToArray());
        }
    }

    /// <summary>A bone, an expression or an accessory without a name, in what saving and the check of an edit say.</summary>
    [Fact]
    public void English_WithoutAName_SaysSo()
    {
        var document = ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll([("", "")], [("", "")]));
        var model = document.Models[0];
        var said = new[] { model with { Bones = [[]] }, model with { Morphs = [[]] } }.Select(bad => Assert.Throws<WriteException>(() => PmmWriter.Write(new MemoryStream(), document with { Models = [bad] })).Message)
            .Concat(PmmCheck.Problems(document with { Models = [model with { Bones = [[model.Bones[0][0] with { Frame = -1 }]], Morphs = [[model.Morphs[0][0] with { Frame = -1 }]] }] })).ToArray();
        Assert.Equal(4, said.Length);
        Assert.All(said, text => Assert.Contains("「」", text));
        Assert.All(said, text => Assert.Contains("(no name)", Notice.EnglishOf(text)));
        Assert.All(said, text => Assert.DoesNotContain("\"\"", Notice.EnglishOf(text)));
    }

    /// <summary>A name that ends with half a letter, as a project can have it, of a model whose file is not there.</summary>
    [Fact]
    public void HalfALetter_IsNotSeen_InTheNameOfAModel()
    {
        var half = Cp932Text.Of([.. "Doll"u8, 0x83]);
        var model = ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll([("頭", "")], [])).Models[0] with { Data = null, Name = half, NameEnglish = half };
        Assert.True(half.HasOddBytes);
        Assert.Equal(("Doll", "Doll"), (model.ShownName, model.ShownNameEnglish));
    }

    /// <summary>What a list of effects cannot be used for has the heading, as each reason in Japanese.</summary>
    [Fact]
    public void English_RefusedEffects_HaveTheHeading()
    {
        Speech.Current = Language.English;
        var refused = Assert.Throws<EditException>(() => EffectEdits.Guarded<int>(() => throw new WriteException("書けません。")));
        Assert.Equal(Heading + " 書けません。", refused.Message);
        refused = Assert.Throws<EditException>(() => PoseEdits.SetMorph(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", Doll([("頭", "")], [("顔", "Face")])), 0, 0, float.NaN));
        Assert.Contains("The weight of the facial expression \"Face\"", refused.Message);
    }

    /// <summary>Each of the sentences about a model, with one and with many names.</summary>
    [Fact]
    public void English_EveryNoticeOfAModel_IsWhole()
    {
        foreach (var count in new[] { 1, 2, 7 })
        {
            // One of two has no name.
            string[] names = [.. Enumerable.Range(0, count).Select(i => count == 2 && i == 0 ? "" : $"骨{i}")];
            var before = Doll([("頭", ""), .. names.Select(n => (n, ""))], [("顔", ""), .. names.Select(n => (n, ""))]);
            var warnings = new List<string>();
            var model = Moving(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", before)).Models[0];
            _ = new ModelMotion(model, Doll([("頭", "")], [("顔", "")]), _ => OutsideParent.None, warnings);
            Assert.Equal(2, warnings.Count);
            Assert.All(warnings, warning =>
            {
                Assert.Contains(count > 5 ? "など 7 個" : names[^1], warning);
                var english = Speech.In(Language.English, () => Speech.Details(warning));
                Assert.False(Speech.HasJapanese(english), english);
                Assert.Contains(count > 5 ? "and 2 more" : names[^1], english);
                Assert.Contains(count > 1 ? "these" : "this", english);
                Assert.Equal(count == 2, warning.Contains("（名前なし）、「骨1」"));
                Assert.Equal(count == 2, english.Contains(": (no name), \"骨1\". Their"));
            });
        }
    }

    /// <summary>A model whose file has gone while the project is open, two with one number, and a bone that is not there for the camera.</summary>
    [Fact]
    public void English_NoticesOfFilesAndNumbers()
    {
        var file = Changed();
        var project = Project.Load(file, new AssetLocator(PmmFiles.Recording, file));
        var gone = Path.Combine(_folder.Path, "gone.pmx");
        var after = ModelEdits.AddModel(project.Document, gone, Doll([("骨", "")], []));
        after = after with { Camera = [after.Camera[0] with { Follow = new PmmBoneRef(77, 0) }] };
        var said = project.For(after, null).Warnings;
        Both(said, $"モデル「人形」のファイル「{gone}」がなくなっています。読み込んであった形で表示し、キーもそのまま残します。保存しても、次に開くときにはファイルが必要です。",
            $"The file \"{gone}\" of the model \"Doll\" is not there any more. It is shown as it was loaded, and its keys stay. The project can be saved, but needs the file when it is opened again.");
        Both(said, "カメラの追従先になるモデル（番号 77）かボーンがありません。その間は、親なしで動かします。",
            "What the camera follows is a model (number 77) or a bone that is not there. As long as that is so, it moves without a parent.");

        var document = project.Document;
        using var stream = new MemoryStream();
        PmmWriter.Write(stream, document with { Models = document.Models.SetItem(1, document.Models[1] with { Number = document.Models[0].Number }) });
        stream.Position = 0;
        Both(PmmReader.Read(stream, _ => null).Warnings, $"番号 {document.Models[0].Number} のモデルが 2 個あります。外部親とカメラの追従には、最初の「人形」を使います。",
            $"2 models have the number {document.Models[0].Number}. For outside parents and what the camera follows, the first one, \"Doll\", is used.");

        static void Both(IEnumerable<string> said, string japanese, string english)
        {
            Assert.Contains(japanese, said);
            var notice = said.First(text => text == japanese);
            Assert.Equal(english, Speech.In(Language.English, () => Speech.Details(notice)));
            Assert.Same(notice, Speech.In(Language.Japanese, () => Speech.Details(notice)));
        }
    }

    private string Changed()
    {
        var before = Doll([("頭", "Head"), (Chinese, "Hair"), ("なくなる", "")], [("顔", "Face"), ("笑い简", "Smile"), ("なくなる顔", "")]);
        var small = Doll([("小", "")], []);
        (small.Name, small.NameEnglish) = ("小物", "Prop");
        var (doll, prop) = (_folder.Write("doll.pmx", []), _folder.Write("prop.pmx", Motions.SmallPmx.Write(small)));
        var document = ModelEdits.AddModel(ModelEdits.AddModel(ModelEdits.NewProject(), doll, before), prop, small);
        document = Moving(document);
        var key = document.Camera[0] with { Follow = new PmmBoneRef(document.Models[0].Number, 1) };
        document = document with
        {
            Camera = [key, key with { Frame = 5 }],
            Models = document.Models.SetItem(1, document.Models[1] with { Display = [document.Models[1].Display[0] with { Parents = document.Models[1].Display[0].Parents.SetItem(0, new PmmBoneRef(77, 0)) }] }),
        };
        File.WriteAllBytes(doll, Motions.SmallPmx.Write(Doll([("新", "New"), ("頭", "Head"), (Chinese, "Hair")], [("新顔", ""), ("顔", "Face"), ("笑い简", "Smile")])));
        using var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return _folder.Write("changed.pmm", stream.ToArray());
    }

    private static PmmDocument Moving(PmmDocument document) => document with
    {
        Models = [.. document.Models.Select(m => m with
        {
            Bones = [.. m.Bones.Select((keys, i) => keys.Add(keys[0] with { Frame = 10, Move = new Vector3(i + 1, 0, 0) }))],
            Morphs = [.. m.Morphs.Select((keys, i) => keys.Add(keys[0] with { Frame = 10, Weight = (i + 1) / 10f }))],
            LastFrame = 10,
        })],
    };

    private static ModelData Doll((string Name, string English)[] bones, (string Name, string English)[] morphs) => new()
    {
        Name = "人形", NameEnglish = "Doll", Bones = [.. bones.Select(b => new Bone { Name = b.Name, NameEnglish = b.English, Parent = -1 })],
        Morphs = [.. morphs.Select(m => new Morph { Name = m.Name, NameEnglish = m.English, Panel = 1 })],
    };
}
