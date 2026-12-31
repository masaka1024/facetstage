using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>The names of models, bones and expressions in a project: as MMD writes them, and no key gets lost or lands on another bone for it.</summary>
public sealed class ProjectNameTests : IDisposable
{
    /// <summary>
    /// What a project has of the first two is <see cref="Cut"/>, whose last letter is only the first byte of ー. For a while the program wrote <see cref="CutBefore"/> with 20 bytes, and then
    /// <see cref="Whole"/> with 18.
    /// </summary>
    private const string Long = "とても長い名前のボーンです", Other = "とても長い名前のボーン二", Whole = "とても長い名前のボ", Cut = Whole + "・", CutBefore = "とても長い名前のボー";

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>MMD saved this after it had loaded the model that has all of the hard names.</summary>
    [Fact]
    public void Names_AreTheBytesOfMmd()
    {
        var saved = EditRecordings.Get("model_add").Project("after_2").Models.Single();
        var written = Read(Written(With(saved.File, saved.Data!))).Models.Single();
        Assert.Equal(saved.Name, written.Name);
        Assert.Equal(saved.BoneNames.AsEnumerable(), written.BoneNames);
        Assert.Equal(saved.MorphNames.AsEnumerable(), written.MorphNames);
        Assert.True(BytesOfNames(Written(With(saved.File, saved.Data!))).AsSpan().SequenceEqual(BytesOfNames(EditRecordings.Get("model_add").PathOf("after_2.pmm"))));
    }

    /// <summary>The project of an earlier FacetStage that MMD opened, asked about and saved: saved by this one, it has the names that MMD gave it.</summary>
    [Fact]
    public void EarlierProject_GetsTheNamesOfMmd()
    {
        var recording = EditRecordings.Get("control_names");
        var (old, mmd) = (recording.Before, recording.After);
        Assert.NotEqual(mmd.Models[0].BoneNames.AsEnumerable(), old.Models[0].BoneNames);
        var written = Read(Written(old));
        Assert.Equal(mmd.Models.Select(m => m.Name), written.Models.Select(m => m.Name));
        Assert.Equal(mmd.Models.SelectMany(m => m.BoneNames), written.Models.SelectMany(m => m.BoneNames));
        Assert.Equal(mmd.Models.SelectMany(m => m.MorphNames), written.Models.SelectMany(m => m.MorphNames));
    }

    /// <summary>
    /// 19 bytes, and the first half of a letter that does not fit. MMD was asked with projects that differ in one name: written with 20 bytes (nm_bone20, nm_bone21, nm_morph20, nm_morph21) and with
    /// the 18 of the whole letters (n4_bone20, n4_bone21, n4_morph20, n4_morph21) it takes the name for another one, with 19 for its own (n4_bone20_half, n4_bone_ascii, n4_morph20_half, n4_morph_ascii).
    /// </summary>
    /// <param name="half">The byte behind the whole letters.</param>
    [Theory]
    [InlineData("普通", "普通")]
    [InlineData("a?b", "a?b")]
    [InlineData("é腕", "e腕")]
    [InlineData("左腕简体", "")]
    [InlineData("波\u301C線", "")]
    [InlineData("𠮷野", "")]
    [InlineData("", "")]
    [InlineData("aとても長い名前のＩＫ右", "aとても長い名前のＩ")]
    [InlineData(Long, Whole, 0x81)]
    [InlineData(Whole, Whole)]
    [InlineData(CutBefore, Whole, 0x81)]
    [InlineData("二十バイトちょうどの", "二十バイトちょうど", 0x82)]
    [InlineData("二十バイトちょうどのa", "二十バイトちょうど", 0x82)]
    [InlineData("二十バイトの表情の名", "二十バイトの表情の", 0x96)]
    [InlineData("twenty_bytes_name_ab", "twenty_bytes_name_a")]
    [InlineData("a二十バイトの表情の名", "a二十バイトの表情の")]
    [InlineData("abcdefghijklmnopqrs", "abcdefghijklmnopqrs")]
    [InlineData("abcdefghijklmnopqrst", "abcdefghijklmnopqrs")]
    [InlineData("abcdefghijklmnopqrstu", "abcdefghijklmnopqrs")]
    public void Name_AsInMmd(string name, string expected, int half = -1)
    {
        byte[] bytes = [.. Cp932.Encoding.GetBytes(expected), .. half < 0 ? Array.Empty<byte>() : [(byte)half]];
        Assert.Equal(Cp932Text.Of(bytes), ((Cp932Text)name).AsInMmd());
        Assert.Equal(half >= 0, ((Cp932Text)name).AsInMmd().HasOddBytes);
        Assert.Equal(expected, ((Cp932Text)name).AsInMmd().ToShow());
    }

    /// <summary>Such a one was seen whole in MMD, in the question of control_names: only the letters count.</summary>
    [Fact]
    public void NameOfTheModel_IsNotCut()
    {
        var data = Model(["頭"]);
        data.Name = "とても長い名前のモデルです。まだ続く";
        Assert.Equal(data.Name, Read(Written(With(@"C:\a.pmx", data))).Models[0].Name.Text);
    }

    /// <summary>All keys come back to their bones, also those whose names are the same in the file.</summary>
    [Fact]
    public void Keys_ComeBackToTheirBones()
    {
        var data = Model(["頭", Long, Other, "头发", "飘带", "é", "è", Whole]);
        var document = Keyed(With(@"C:\a.pmx", data));
        AssertKeys(Read(Written(document), data), data);

        // And with MMD's file as well, saved again: not a byte is another.
        var again = Read(Written(document), data);
        Assert.Equal(Written(document), Written(again));
        AssertKeys(Read(Written(again), data), data);
    }

    /// <summary>A project of an earlier FacetStage has "???" and whole names. It opens, and what is saved is as MMD has it.</summary>
    [Fact]
    public void EarlierProject_IsSavedAsMmdDoes()
    {
        var data = Model(["頭", Long, Other, "头发", "飘带", "é", "è", Whole]);
        var now = Keyed(With(@"C:\a.pmx", data));
        var old = AsBefore(now, data);
        Assert.Equal(["頭", Long, Other, "?", "??", "?", "?", Whole], old.Models[0].BoneNames.Select((n, i) => i == 3 ? n.Text[..1] : n.Text));
        var opened = Read(Written(old with { Models = [old.Models[0] with { Data = null }] }), data);
        Assert.Equal(old.Models[0].BoneNames.AsEnumerable(), opened.Models[0].BoneNames);
        AssertKeys(opened, data);

        Assert.Equal(Written(now), Written(opened));
        Assert.Empty(PmmCompare.Differences(opened, Read(Written(opened))));
        AssertKeys(Read(Written(opened), data), data);
    }

    /// <summary>Those of 9c64901, which cut at 20 bytes: MMD does not take them for its own. They are found, and what is saved has 19.</summary>
    [Fact]
    public void ProjectCutAt20_IsSavedWith19()
    {
        var data = Model(["頭", Long, Other, "头发", "abcdefghijklmnopqrstu", CutBefore]);
        var now = Keyed(With(@"C:\a.pmx", data));
        var old = now with { Models = [now.Models[0] with { BoneNames = [.. data.Bones.Select(b => b.NameInFile.AsInMmd(20, isWhole: true))], MorphNames = [.. data.Morphs.Select(m => m.NameInFile.AsInMmd(20, isWhole: true))] }] };
        Assert.Equal(["頭", CutBefore, CutBefore, "", "abcdefghijklmnopqrst", CutBefore], old.Models[0].BoneNames.Select(n => n.Text));
        AssertKeys(old, data);
        Assert.Empty(Told(old.Models[0]));
        Assert.Equal(Written(now), Written(old));
        AssertKeys(Read(Written(old), data), data);
    }

    /// <summary>Those of 623c7ed, which left the half of a letter away: the same.</summary>
    [Fact]
    public void ProjectCutToWholeLetters_IsSavedWithTheHalf()
    {
        var data = Model(["頭", Long, Other, Whole, "二十バイトちょうどの"], ["とても長い表情の名前です", "二十バイトの表情の名"]);
        var now = Keyed(With(@"C:\a.pmx", data));
        var old = now with { Models = [now.Models[0] with { BoneNames = ["頭", Whole, Whole, Whole, "二十バイトちょうど"], MorphNames = ["とても長い表情の名", "二十バイトの表情の"] }] };
        AssertKeys(old, data);
        Assert.Empty(Told(old.Models[0]));
        Assert.NotEqual(Written(now), Written(old with { Models = [old.Models[0] with { Data = null }] }));
        Assert.Equal(Written(now), Written(old));
        AssertKeys(Read(Written(old), data), data);
    }

    /// <summary>The half of a letter is seen nowhere: not in lists and messages, and not in the files that go to others.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HalfALetter_IsNotSeen(bool hasFile)
    {
        var data = Model(["頭", Long, "二十バイトちょうどの"], ["二十バイトの表情の名"]);
        var document = Selected(Keyed(With(@"C:\a.pmx", data)));
        document = document with { Models = [document.Models[0] with { Data = hasFile ? data : null, Morphs = [.. document.Models[0].Morphs.Select(keys => ImmutableArray.CreateRange(keys, k => k with { IsSelected = true }))] }] };
        var model = document.Models[0];
        Assert.True(model.BoneNames[1].HasOddBytes && model.BoneNames[2].HasOddBytes && model.MorphNames[0].HasOddBytes);
        string[] bones = hasFile ? ["頭", Long, "二十バイトちょうどの"] : ["頭", Whole, "二十バイトちょうど"], morphs = [hasFile ? "二十バイトの表情の名" : "二十バイトの表情の"];
        Assert.Equal(bones, ShownNames.Bones(model));
        Assert.Equal(bones, ListedNames.Bones(model));
        Assert.Equal(morphs, ListedNames.Morphs(model));
        Assert.Equal(bones, Enumerable.Range(0, 3).Select(i => ItemNames.OfBones(model)[i]));
        Assert.Equal(morphs[0], ItemNames.OfMorphs(model)[0]);
        Assert.Equal([.. bones, .. morphs], TimelineRows.Each(document, 0).Where(row => row.Track.Kind != TrackKind.Display).OrderBy(row => row.Track.Kind == TrackKind.Morph).ThenBy(row => row.Track.Item).Select(row => row.Name));

        // 15 bytes, as ever, and in a pose as much as is known.
        var motion = MotionFiles.SaveMotion(document, 0);
        Assert.Equal(["頭", "とても長い名前", "二十バイトちょ"], motion.Bones.Select(b => b.Name.Text));
        document = document with { Models = [model with { Now = model.Now with { Bones = [.. model.Now.Bones.Select(b => b with { IsSelected = true })] } }] };
        Assert.Equal(bones, MotionFiles.SavePose(document, 0).Bones.Select(b => b.Name));
    }

    /// <summary>What is read stays with its bytes.</summary>
    [Fact]
    public void ProjectWithHalfALetter_IsKnown()
    {
        var data = Model(["頭", Long, "首", Other]);
        var now = Keyed(With(@"C:\a.pmx", data));
        ImmutableArray<Cp932Text> half = [.. data.Bones.Select(b => b.Name.Length < 5 ? (Cp932Text)b.Name : Cp932Text.Of(Cp932.Encoding.GetBytes(b.Name).AsSpan(0, 19)))];
        Assert.True(half[1].HasOddBytes);
        var read = Read(Written(now with { Models = [now.Models[0] with { BoneNames = half }] }), data);
        Assert.Equal(half.AsEnumerable(), read.Models[0].BoneNames);
        AssertKeys(read, data);
        Assert.Empty(Told(read.Models[0]));
    }

    /// <summary>Without the file of the model nobody knows what a "?" was, and what is there is all that can find the bone again.</summary>
    [Fact]
    public void EarlierProject_WithoutTheModel_StaysAsItIs()
    {
        var data = Model(["頭", Long, "头发"]);
        var old = AsBefore(Keyed(With(@"C:\a.pmx", data)), data);
        var opened = Read(Written(old with { Models = [old.Models[0] with { Data = null }] }));
        Assert.Equal(["頭", Long, "??"], Read(Written(opened)).Models[0].BoneNames.Select(n => n.Text));
    }

    /// <summary>The model has a bone more now: there an empty name says nothing, and the keys would be lost with the next save.</summary>
    [Fact]
    public void EarlierProject_OfAnotherModel_LosesNoKey()
    {
        var (was, now) = (Model(["頭", "头发", Long]), Model(["新", "頭", "头发", Long]));
        var old = AsBefore(Keyed(With(@"C:\a.pmx", was)), was);
        var opened = Read(Written(old with { Models = [old.Models[0] with { Data = null }] }), now);
        Assert.Equal([1, 2, 3], ProjectBones.PlacesInFile(opened.Models[0])!.Value.Bones);
        Assert.Equal([1, 2, 3], ProjectBones.PlacesInFile(Read(Written(opened), now).Models[0])!.Value.Bones);
    }

    [Fact]
    public void Cut_IsFoundInAChangedModel()
    {
        Assert.Equal([1, 2], NameMap.Find(["頭", Cut], ["新", "頭", Long]));
        Assert.Equal([1, 2], NameMap.Find(["頭", Whole], ["新", "頭", Long]));

        // Two that are the same after the cut: by their order as long as both are there, else nobody can say which it is.
        Assert.Equal([1, 2, 3], NameMap.Find(["頭", Cut, Cut], ["新", "頭", Long, Other]));
        Assert.Equal([1, -1, -1], NameMap.Find(["頭", Cut, Cut], ["新", "頭", Other, "首"]));
        Assert.Equal([1, -1], NameMap.Find(["頭", Cut], ["新", "頭", Long, Other]));

        // A whole name goes to its own bone, not to one that is cut to it.
        Assert.Equal([1, 2, 3], NameMap.Find(["頭", Long, Other], ["新", "頭", Long, Other]));
        Assert.Equal([1, 3], NameMap.Find(["頭", Other], ["新", "頭", Long, Other]));

        // Empty ones could be any.
        Assert.Equal([1, -1, -1], NameMap.Find(["頭", "", ""], ["新", "頭", "", "头发", "飘带"]));
    }

    private const string End = "skirt_joint_front_1_end", Front = "skirt_joint_front_1";

    /// <summary>The model has changed, and what is left of a name in the project fits others too. No key goes to another bone or expression without the user being told, once.</summary>
    [Theory]
    [InlineData("頭|" + End + "|" + Front, "頭|" + End + "|新|" + Front + "|" + End + "2", "0,-1,-1", false)]    // Three are written so, and the project has two.
    [InlineData("頭|" + End + "|" + Front, "頭|" + End + "|" + Front + "|" + End + "2", "0,1,2", true)]            // One came to the end.
    [InlineData("頭|头发|飘带|首", "頭|飘带|首|发饰", "0,1,3,2", true)]                                             // As many without a name as before, but one is another.
    [InlineData("頭|头发|首", "頭|右腕|首", "0,1,2", true)]                                                       // At the place there is one now that MMD would not have left empty.
    [InlineData("頭|头发|首", "頭|头发|首|飘带", "0,1,2", true)]
    [InlineData("頭|" + Long, "新|頭|" + Long, "1,2", true)]
    [InlineData("頭|" + Front, "新|頭|" + Front + "|" + End, "1,2", true)]
    [InlineData("頭|" + End + "|" + Front, "新|頭|" + Front, "1,-1,-1", false)]
    [InlineData("頭|é腕|首", "新|頭|é腕|首", "1,2,3", true)]                                                      // It can have been è too.
    [InlineData("頭|左腕|首", "新|頭|左腕|首", "1,2,3", false)]
    public void ChangedModel_GivesNoKeyToAnotherWithoutAWord(string before, string after, string places, bool tells)
    {
        foreach (var isMorph in new[] { false, true })
        {
            ModelData Of(string names) => isMorph ? Model(["頭"], names.Split('|')) : Model(names.Split('|'));
            var (was, now) = (Of(before), Of(after));
            var model = Read(Written(Keyed(With(@"C:\a.pmx", was))), now).Models[0];
            var found = ProjectBones.PlacesInFile(model)!.Value;
            Assert.Equal(places, string.Join(",", isMorph ? found.Morphs : found.Bones));
            var notes = Told(model);
            Assert.Equal(tells ? 1 : 0, notes.Count(n => n.Contains(Guessed)));
            Assert.Equal(places.Contains("-1") ? 1 : 0, notes.Count(n => n.Contains("がありません")));

            // With the file that it was made with, all is well again.
            model = Read(Written(Keyed(With(@"C:\a.pmx", was))), was).Models[0];
            Assert.Empty(Told(model));
        }
    }

    /// <summary>What was changed by hand without a key is in the project too, and is seen when it is opened.</summary>
    [Theory]
    [InlineData("nothing", 0)]
    [InlineData("move", 1)]
    [InlineData("turn", 1)]
    [InlineData("physics", 1)]
    [InlineData("ik", 1)]
    [InlineData("parent", 1)]
    [InlineData("morph", 1)]
    [InlineData("sure", 0)]
    public void ChangedModel_TellsOfWhatHasNoKey(string changed, int told)
    {
        var (was, now) = (Model(["頭", "头发", "首"], ["笑い", "笑い简"]), Model(["新", "頭", "头发", "首"], ["新", "笑い", "笑い简"]));
        var model = With(@"C:\a.pmx", was).Models[0];
        model = model with { IkBones = [1], ParentableBones = [1], Display = [model.Display[0] with { Ik = [true], Parents = [PmmBoneRef.None] }] };
        var values = model.Now with { Ik = [true], Parents = [new PmmParentNow(0, 0, PmmBoneRef.None)] };
        PmmModelNow Bone(int bone, Func<PmmBoneNow, PmmBoneNow> change) => values with { Bones = values.Bones.SetItem(bone, change(values.Bones[bone])) };
        values = changed switch
        {
            "move" => Bone(1, b => b with { Move = Vector3.UnitX }),
            "turn" => Bone(1, b => b with { Turn = Quaternion.CreateFromYawPitchRoll(1, 0, 0) }),
            "physics" => Bone(1, b => b with { IsPhysicsOff = true }),
            "ik" => values with { Ik = [false] },
            "parent" => values with { Parents = [new PmmParentNow(0, 0, new PmmBoneRef(7, 0))] },
            "morph" => values with { Morphs = values.Morphs.SetItem(1, 0.5f) },
            "sure" => Bone(0, b => b with { Move = Vector3.UnitX }),
            _ => values,
        };
        var notes = Told(model with { Now = values, Data = now });
        Assert.Equal(told, notes.Count(n => n.Contains(Guessed) && n.Contains(changed == "morph" ? "「笑い简」" : "「头发」")));
        Assert.Equal(told, notes.Count);
        Assert.Empty(Told(model with { Now = values }));
    }

    /// <summary>In any two models: where a key goes to one with another name, that one is among those that the user is told of. In the same model each keeps its place, and nothing is said.</summary>
    [Fact]
    public void AnyChange_GivesNoKeyToAnotherWithoutAWord()
    {
        string[] pool = ["頭", "左腕", End, End + "2", Front, Long, Other, "头发", "飘带", "发饰", "é腕", "è腕", "a?b", "首", "", "头a", "饰a"];
        var random = new Random(5);
        var (guesses, others) = (0, 0);
        for (var i = 0; i < 20_000; i++)
        {
            string[] was = [.. Enumerable.Range(0, random.Next(1, 8)).Select(_ => pool[random.Next(pool.Length)])];
            var now = was.ToList();
            for (var edits = random.Next(1, 4); edits > 0; edits--)
            {
                if (now.Count > 0 && random.Next(2) == 0)
                {
                    now.RemoveAt(random.Next(now.Count));
                }
                else
                {
                    now.Insert(random.Next(now.Count + 1), pool[random.Next(pool.Length)]);
                }
            }

            foreach (var form in new Func<string, string>[] { n => ((Cp932Text)n).AsInMmd().Text, n => ((Cp932Text)n).ForProject().Text })
            {
                string[] written = [.. was.Select(form)];
                var same = NameMap.Match(written, was);
                Assert.Equal(Enumerable.Range(0, was.Length), same.Places);
                Assert.DoesNotContain(true, same.IsGuess);

                var (places, isGuess) = NameMap.Match(written, now);
                Assert.Equal(places.Count(p => p >= 0), places.Where(p => p >= 0).Distinct().Count());

                // Nothing tells such a model from the one before.
                if (now.Count == was.Length && now.Zip(written).All(n => NameMap.CanBe(n.Second, n.First)))
                {
                    continue;
                }

                for (var bone = 0; bone < places.Length; bone++)
                {
                    // The whole name of a bone that is there stands in the project: nobody can see that it was that of another one.
                    if (places[bone] >= 0 && now[places[bone]] != was[bone] && now[places[bone]] != written[bone])
                    {
                        Assert.True(isGuess[bone], $"{string.Join("|", was)} -> {string.Join("|", now)}: {bone}");
                        others++;
                    }

                    guesses += isGuess[bone] ? 1 : 0;
                }
            }
        }

        Assert.True(guesses > 1000 && others > 100, $"{guesses} {others}");
    }

    /// <summary>It is what each model says when nothing was changed: the names alone would say that they are not sure.</summary>
    [Fact]
    public void SameModel_IsKnownByAllOfItsNames()
    {
        var data = Model(["頭", Long, "头发", Front, End, "飘带", ""]);
        foreach (var document in new[] { Keyed(With(@"C:\a.pmx", data)), AsBefore(Keyed(With(@"C:\a.pmx", data)), data) })
        {
            AssertKeys(document, data);
            Assert.Empty(Told(document.Models[0]));
        }
    }

    private const string Guessed = "見分けられない";

    private static List<string> Told(PmmModel model)
    {
        var warnings = new List<string>();
        _ = new ModelMotion(model, model.Data!, _ => OutsideParent.None, warnings);
        return warnings;
    }

    /// <summary>In lists, questions and messages the model is called as its file calls it.</summary>
    [Fact]
    public void Names_AreShownAsInTheModel()
    {
        var data = Model([Long, "头发"]);
        data.Name = "模型简体";
        var model = With(@"C:\a.pmx", data).Models[0];
        Assert.Equal("", model.Name.Text);
        Assert.Equal((data.Name, Long, "头发"), (model.ShownName, ShownNames.Bones(model)[0], ShownNames.Bones(model)[1]));
        Assert.Equal("笑い简", ShownNames.Morphs(model)[0]);

        // Of an earlier project, and without the file.
        Assert.Equal(data.Name, (model with { Name = ((Cp932Text)data.Name).ForProject() }).ShownName);
        Assert.Equal("ほか", (model with { Name = "ほか" }).ShownName);
        Assert.Equal([Whole, ""], ShownNames.Bones(model with { Data = null }));
        Assert.Equal([Whole, "（名前なし）"], ListedNames.Bones(model with { Data = null }));

        // Nobody can choose or find a model that is called nothing.
        Assert.Equal("a.pmx", (model with { Data = null }).ShownName);
        var warnings = Read(Written(With(@"C:\a.pmx", data))).Warnings;
        Assert.Contains(warnings, w => w.Contains("モデル「a.pmx」のファイル"));
        Assert.DoesNotContain(warnings, w => w.Contains("「」"));
    }

    /// <summary>Lists are asked for with each picture: without a name that is missing they are the same ones.</summary>
    [Fact]
    public void ListedNames_WithAllNames_AreNotMadeAnew()
    {
        var model = With(@"C:\a.pmx", Model(["頭", Long])).Models[0];
        Assert.True(ListedNames.Bones(model) == ListedNames.Bones(model));
    }

    /// <summary>A drag asks several times with each step where the bones are. An edit changes neither the names nor the model; another file is another model.</summary>
    [Fact]
    public void Places_AreLookedUpOnce()
    {
        var model = With(@"C:\a.pmx", Model(["頭", Long])).Models[0];
        var places = ProjectBones.PlacesInFile(model)!.Value;
        var moved = PoseEdits.SetBone(With(@"C:\a.pmx", model.Data!) with { Models = [model] }, 0, 0, Vector3.UnitX, Quaternion.Identity).Models[0];
        Assert.NotSame(model, moved);
        Assert.Same(places.Bones, ProjectBones.PlacesInFile(moved)!.Value.Bones);
        Assert.Same(places.Morphs, ProjectBones.PlacesInFile(moved)!.Value.Morphs);
        Assert.Equal([1, 2], ProjectBones.PlacesInFile(moved with { Data = Model(["新", "頭", Long]) })!.Value.Bones);
        Assert.Equal([0, 1], ProjectBones.PlacesInFile(moved)!.Value.Bones);
    }

    /// <summary>One comes from an earlier project and one was just loaded. Also a bone without a name in the file goes to its place.</summary>
    [Fact]
    public void Paste_FromAnEarlierProject_IsOfTheSameFile()
    {
        var data = Model(["頭", "头发", "", "é"]);
        var now = Keyed(With(@"C:\a.pmx", data));
        var old = AsBefore(now, data);
        Assert.NotEqual(old.Models[0].BoneNames.AsEnumerable(), now.Models[0].BoneNames);
        Assert.True(ItemNames.AreOfOneFile(old.Models[0], now.Models[0]));
        var copied = KeyClipboard.Copy(Selected(old)).Paste(now, 100, PasteKind.Same, out var missing);
        Assert.Empty(missing);
        Assert.Equal([1f, 2, 3, 4], copied.Models[0].Bones.Select(keys => keys[^1].Move.X));

        // The file has changed in between.
        Assert.False(ItemNames.AreOfOneFile(old.Models[0], With(@"C:\a.pmx", Model(["頭", "飘带", "", "é"])).Models[0]));
    }

    /// <summary>What hangs on a bone that can be another one is said with what hangs there.</summary>
    [Fact]
    public void Parent_ThatCanBeAnother_IsSaidOnce()
    {
        foreach (var (now, told) in new[] { (Model(["新", "頭", "头发"]), 1), (Model(["頭", "头发"]), 0), (Model(["新", "頭", "头发", "飘带"]), 0) })
        {
            var model = _folder.Write("a.pmx", Motions.SmallPmx.Write(now));
            var document = With(model, Model(["頭", "头发"]));
            var key = document.Camera[0] with { Follow = new PmmBoneRef(document.Models[0].Number, 1) };
            document = document with { Camera = [key, key with { Frame = 5 }] };
            var file = _folder.Write("camera.pmm", Written(document));
            var project = Scene.Project.Load(file, new AssetLocator(PmmFiles.Recording, file));
            Assert.Equal(told, project.Warnings.Count(w => w.Contains(Guessed) && w.Contains("「头发」")));
        }
    }

    /// <summary>The automatic copy and the usual save of an earlier project, and one that comes back from the copy.</summary>
    [Fact]
    public void Copy_AndSave_KeepTheKeys()
    {
        var model = _folder.Write("a.pmx", Motions.SmallPmx.Write(Model(["頭", Long, Other, "头发", "é"])));
        var data = ModelLoader.Load(model);
        var old = AsBefore(Keyed(With(model, data)), data);
        var cut = Cp932Text.Of([.. Cp932.Encoding.GetBytes(Whole), 0x81]);
        Cp932Text[] names = ["頭", cut, cut, "", "e"];
        using (var copies = new TempFolder())
        {
            using (var auto = new AutoSave(copies.Path, TimeSpan.FromHours(1), TimeProvider.System))
            {
                auto.Offer(null, old, null);
                auto.WriteNow();
            }

            // The program ended, and the next one asks for the copy.
            using var next = new AutoSave(copies.Path, TimeSpan.FromHours(1), TimeProvider.System);
            var work = Assert.Single(next.Find());
            var place = Path.Combine(_folder.Path, "new.pmm");
            var project = Scene.Project.LoadCopy(place, work.SavedAs, null, new AssetLocator(PmmFiles.Recording, place));
            Assert.Empty(project.Warnings);
            var notes = new List<string>();
            var restored = ModelDrafts.Restored(new(project.Document, null), work, notes).Document;
            Assert.Empty(notes);
            Assert.NotNull(restored.Models[0].Data);
            AssertKeys(restored, data);
            Assert.Equal(names, restored.Models[0].BoneNames);
        }

        var file = Path.Combine(_folder.Path, "saved.pmm");
        var result = new ProjectSaver().Save(file, old, null, new FoundFiles(new Dictionary<string, string>()));
        Assert.True(result.Done, result.Error);
        Assert.Empty(result.Notes);
        AssertKeys(Read(File.ReadAllBytes(file), data), data);
        Assert.Equal(names, Read(File.ReadAllBytes(file)).Models[0].BoneNames);
    }

    /// <summary>The bones of a model are gone or others now: what was cut is copied to its own bone, or nowhere.</summary>
    [Fact]
    public void Paste_AfterTheCut_GoesToItsOwn()
    {
        var from = Keyed(With(@"C:\a.pmx", Model(["頭", Long, Other])));
        var to = With(@"C:\b.pmx", Model([Other, "頭", Whole, Long]));
        var copied = KeyClipboard.Copy(Selected(from)).Paste(to, 100, PasteKind.Same, out var missing);
        Assert.Empty(missing);
        Assert.Equal([3f, 1, 0, 2], copied.Models[0].Bones.Select(keys => keys[^1].Move.X));
    }

    /// <summary>The bone that a .vac names is looked for in the model, not among the empty and cut names of the project.</summary>
    [Theory]
    [InlineData("头发", 1)]
    [InlineData(Long, 2)]
    [InlineData(Other, 3)]
    [InlineData("??", 1)]
    [InlineData(Whole, -1)]
    [InlineData("腕", -1)]
    [InlineData("", -1)]
    public void Accessory_GoesToTheBoneOfItsName(string bone, int expected)
    {
        var document = With(@"C:\a.pmx", Model(["頭", "头发", Long, Other]));
        document = document with { View = document.View with { SelectedModel = 0 } };
        var place = new VacData("帽子", "a.x", 1, Vector3.Zero, Vector3.Zero, bone);
        var parent = ModelEdits.AddAccessory(document, @"C:\a.x", null, place).Accessories.Single().Keys[0].Parent;
        Assert.Equal(expected < 0 ? PmmBoneRef.None : new PmmBoneRef(document.Models[0].Number, expected), parent);
    }

    /// <summary>What a motion and a pose have does not come from what the project has.</summary>
    [Fact]
    public void Motions_HaveTheNamesOfTheModel()
    {
        var data = Model(["頭", "とても長い名前のＩＫ右", "é腕"]);
        data.Name = "模型の名前";
        var now = Keyed(With(@"C:\a.pmx", data));
        var old = AsBefore(now, data);
        foreach (var document in new[] { now, old })
        {
            var all = Selected(document);
            var motion = MotionFiles.SaveMotion(all, 0);
            Assert.Equal(["頭", "とても長い名前", "e腕"], motion.Bones.Select(b => b.Name.Text));
            Assert.True(MotionFiles.IsMadeFor(all.Models[0], motion));
        }

        // The motions that were saved until stage 5 have "caf?".
        data.Name = "café";
        var cafe = Selected(Keyed(With(@"C:\a.pmx", data)));
        var saved = MotionFiles.SaveMotion(cafe, 0);
        Assert.Equal("cafe", saved.ModelName);
        Assert.True(MotionFiles.IsMadeFor(cafe.Models[0], saved));
        Assert.True(MotionFiles.IsMadeFor(cafe.Models[0], saved with { ModelName = "caf?" }));
        Assert.False(MotionFiles.IsMadeFor(cafe.Models[0], saved with { ModelName = "caff" }));
    }

    private static PmmDocument Selected(PmmDocument document) => document with
    {
        Models = [.. document.Models.Select(m => m with { Bones = [.. m.Bones.Select(keys => ImmutableArray.CreateRange(keys, k => k with { IsSelected = true }))] })],
    };

    private static ModelData Model(string[] bones, string[]? morphs = null) => new()
    {
        Name = "人形", Bones = [.. bones.Select(b => new Bone { Name = b, Parent = -1 })], Morphs = [.. (morphs ?? ["笑い简", "とても長い表情の名前です"]).Select(m => new Morph { Name = m, Panel = 1 })],
    };

    private static PmmDocument With(string file, ModelData data) => ModelEdits.AddModel(ModelEdits.NewProject(), file, data);

    /// <summary>Each bone and expression has a value of its own at 10.</summary>
    private static PmmDocument Keyed(PmmDocument document) => document with
    {
        Models = [.. document.Models.Select(m => m with
        {
            Bones = [.. m.Bones.Select((keys, i) => keys.Add(keys[0] with { Frame = 10, Move = new Vector3(i + 1, 0, 0) }))],
            Morphs = [.. m.Morphs.Select((keys, i) => keys.Add(keys[0] with { Frame = 10, Weight = (i + 1) / 10f }))],
            LastFrame = 10,
        })],
    };

    private static void AssertKeys(PmmDocument document, ModelData data)
    {
        var model = document.Models[0];
        var (bones, morphs) = ProjectBones.PlacesInFile(model)!.Value;
        Assert.Equal(Enumerable.Range(0, data.Bones.Length), bones);
        Assert.Equal(Enumerable.Range(0, data.Morphs.Length), morphs);
        Assert.Equal(bones.Select(b => b + 1f), model.Bones.Select(keys => keys[^1].Move.X));
        Assert.Equal(morphs.Select(m => (m + 1) / 10f), model.Morphs.Select(keys => keys[^1].Weight));
    }

    /// <summary>As the program had them until stage 5.</summary>
    private static PmmDocument AsBefore(PmmDocument document, ModelData data) => document with
    {
        Models = [document.Models[0] with
        {
            Name = ((Cp932Text)data.Name).ForProject(), BoneNames = [.. data.Bones.Select(b => b.NameInFile.ForProject())], MorphNames = [.. data.Morphs.Select(m => m.NameInFile.ForProject())],
        }],
    };

    private static byte[] Written(PmmDocument document)
    {
        var stream = new MemoryStream();
        Formats.PmmWriter.Write(stream, document);
        return stream.ToArray();
    }

    private static PmmDocument Read(byte[] bytes, ModelData? data = null) => PmmReader.Read(new MemoryStream(bytes), _ => data);

    private static byte[] BytesOfNames(string file) => BytesOfNames(File.ReadAllBytes(file));

    /// <summary>From the name of the model to its expressions, without the place of the file. Both have just one model.</summary>
    private static byte[] BytesOfNames(byte[] bytes)
    {
        var at = 30 + 16 + 1 + 6 + 2 + 1;
        var names = new List<byte>();
        Text();
        Text();
        at += 257;
        for (var list = 0; list < 2; list++)
        {
            var count = BitConverter.ToInt32(bytes, at);
            Assert.InRange(count, 1, 100);
            at += 4;
            for (var i = 0; i < count; i++)
            {
                Text();
            }
        }

        return [.. names];

        void Text()
        {
            names.AddRange(bytes.AsSpan(at, bytes[at] + 1));
            at += bytes[at] + 1;
        }
    }
}
