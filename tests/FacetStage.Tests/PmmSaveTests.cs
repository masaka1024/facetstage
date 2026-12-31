using System.Collections;
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using FacetStage.Formats;
using FacetStage.Motions;
using PmmWriter = FacetStage.Formats.PmmWriter;
using Tool = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>The writer of the program for projects, <see cref="PmmWriter"/>; that of the test projects is called Tool here.</summary>
public sealed partial class PmmSaveTests
{
    private static readonly string[] Samples = ["サンプル（きしめん).pmm", "サンプル（きしめんAllStar).pmm", "サンプル（カメラ追従).pmm"];

    /// <summary>Models are not looked for, as if all were missing: version 0002 is written without them.</summary>
    private static PmmDocument Read(byte[] file) => PmmFiles.Read(file, _ => null);

    private static byte[] Written(PmmDocument document, byte padding = 0)
    {
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document, padding);
        return stream.ToArray();
    }

    /// <summary>It fails, says why, and the stream stays as it was.</summary>
    private static string Refused(PmmDocument document)
    {
        var stream = new MemoryStream();
        var error = Assert.Throws<WriteException>(() => PmmWriter.Write(stream, document));
        Assert.Equal(0, stream.Length);
        return InBothLanguages(error.Message);
    }

    /// <summary>Whoever works in the English window has to know as well why his project is not saved.</summary>
    /// <returns>The same.</returns>
    private static string InBothLanguages(string message)
    {
        var english = Notice.EnglishOf(message);
        Assert.True(english is not null, message);
        Assert.False(FacetStage.Edit.Speech.HasJapanese(english), english);
        Assert.Equal(Numbers(message), Numbers(english));
        return message;

        static IEnumerable<string> Numbers(string text) => System.Text.RegularExpressions.Regex.Matches(text, "-?[0-9]+").Select(m => m.Value).Distinct().Order();
    }

    private static PmmDocument WithModel(PmmDocument document, int index, Func<PmmModel, PmmModel> change) =>
        document with { Models = document.Models.SetItem(index, change(document.Models[index])) };

    /// <summary>
    /// What MMD 9.32 itself saved: the scenes of stage 1, the four projects for the panel of playing, and three of ours that MMD opened and saved again.
    /// </summary>
    private static List<string> SavedByMmd()
    {
        var motions = TestPaths.Require("check:動き");
        List<string> files =
        [
            .. Directory.GetFiles(Path.Combine(PmmFiles.Recording, "UserFile"), "*.pmm").Where(f => !Samples.Contains(Path.GetFileName(f))),
            .. Directory.GetFiles(motions, "play_*.pmm"),
            .. Directory.GetFiles(Path.GetFullPath(Path.Combine(PmmFiles.Recording, "..", "PMM調べ")), "mmd_resaved_*.pmm"),
        ];
        Assert.SkipUnless(files.Count >= 23, $"MMDで保存したPMMが {files.Count} 個しかありません。");
        return files;
    }

    /// <summary>
    /// Every byte, except those behind the end of a text in a field of fixed size, where MMD leaves old memory and we write zeros. That
    /// memory is also the proof that MMD wrote the file: the tool for test projects leaves zeros there.
    /// </summary>
    [Fact]
    public void Pmm_ReadAndWritten_IsTheSame()
    {
        foreach (var file in SavedByMmd())
        {
            var original = File.ReadAllBytes(file);
            var document = Read(original);

            var (written, marked) = (Written(document), Written(document, 0xCC));

            Assert.True(original.Length == written.Length, $"{file}: {original.Length} {written.Length}");
            var behindTexts = Enumerable.Range(0, written.Length).Where(i => written[i] != marked[i]).ToHashSet();
            Assert.Empty(Enumerable.Range(0, written.Length).Where(i => original[i] != written[i] && !behindTexts.Contains(i)).Select(i => $"{file} {i}: {original[i]} {written[i]}"));
            Assert.True(behindTexts.Any(i => original[i] != 0), $"{file} is not from MMD");
        }
    }

    /// <summary>All projects of tools\motions: here not one byte may differ, for the tool writes zeros behind texts too.</summary>
    [Fact]
    public void Pmm_SameAsTheTool()
    {
        string[] files =
        [
            .. Directory.GetFiles(TestPaths.Require("check:動き"), "*.pmm").Where(f => !Path.GetFileName(f).StartsWith("play_", StringComparison.Ordinal)),
            .. Directory.GetFiles(TestPaths.Require("check:作品"), "*.pmm"),
        ];
        Assert.SkipUnless(files.Length >= 25, $"確認用のPMMが {files.Length} 個しかありません。");
        foreach (var file in files)
        {
            var original = File.ReadAllBytes(file);
            Assert.True(original.AsSpan().SequenceEqual(Written(Read(original))), file);
        }

        // And one with something in every part, whose files nobody has.
        var full = Tool.Write(Full());
        Assert.Equal(full, Written(Read(full)));
    }

    /// <summary>What remains different, <see cref="PmmDocument.Unknown"/>, is in an old file something that a new one does not have.</summary>
    [Fact]
    public void Pmm_Old_BecomesNew()
    {
        foreach (var sample in Samples)
        {
            var old = PmmFiles.ReadUserFile(sample);

            var again = PmmFiles.Read(Written(old));

            Assert.Equal((1, 2), (old.Version, again.Version));
            Assert.Empty(PmmCompare.Differences(old, again));
            Assert.Empty(again.Warnings);
            Assert.Empty(again.Notes);
            Assert.Equal([64, 2], again.Unknown.Select(u => u.Bytes.Length));
            Assert.Equal(new[] { 1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }.SelectMany(BitConverter.GetBytes), again.Unknown[0].Bytes);

            // These numbers are the order in which the user set the keys; in no sample is it that of the frames.
            var (places, same) = (Places(old), Places(again));
            Assert.Equal(places, same);
            Assert.NotEqual(places.Order(), places);

            // What the old file does not have is as in a new project of MMD 9.
            Assert.All(again.Models, m => Assert.Equal(new ModelInfo(m.Data!).ParentableBones, m.ParentableBones));
            Assert.Equal(again.Models.Select(m => (m.Number, 3)), again.Settings.Ranges!.Value);
            Assert.Equal(6, again.View.OpenPanels.Length);
        }

        static int[] Places(PmmDocument document) => [.. document.Models[^1].Bones.SelectMany(b => b.Skip(1)).Select(k => k.Place)];
    }

    /// <summary>MMD lists the names of accessories in the order of drawing. The two samples in which that is not the order of the file show it.</summary>
    [Fact]
    public void Pmm_AccessoryNames_AreInOrderOfDrawing()
    {
        const int size = 100;
        foreach (var sample in Samples[1..])
        {
            var file = File.ReadAllBytes(PmmFiles.UserFile(sample));
            var document = PmmFiles.Read(file);
            var written = Written(document);
            var names = document.Accessories.Select(a => a.Name.Text).ToArray();
            Assert.NotEqual(names, Listed(file));
            Assert.Equal(Listed(file), Listed(written));

            string[] Listed(byte[] bytes)
            {
                // The first accessory is also the first to be drawn.
                var start = bytes.AsSpan().IndexOf((byte[])[(byte)names.Length, .. Tool.Bytes(names[0]), 0]) + 1;
                Assert.True(start > 0);
                return [.. names.Select((_, i) => Cp932.FixedString(bytes.AsSpan(start + (size * i), size)))];
            }
        }
    }

    [Fact]
    public void Pmm_MissingModel_KeepsItsKeys()
    {
        var file = Tool.Write(Full());
        var missing = PmmFiles.Read(file, path => path.Contains("two") ? null : PmmFiles.Doll);
        Assert.Equal([false, true], missing.Models.Select(m => m.Data is null));

        var written = Written(missing);

        Assert.Equal(file, written);
        var found = PmmFiles.Read(written, _ => PmmFiles.Doll).Models[1];
        Assert.Equal([0, 20, 40], found.Bones[1].Select(k => k.Frame));
        Assert.Equal(0.25f, found.Morphs[1][1].Weight);
        Assert.Equal(new PmmBoneRef(0, 1), found.Display[1].Parents[0]);
    }

    [Fact]
    public void Pmm_UnknownBytes_Stay()
    {
        var file = Tool.Write(Full());
        // From the end: ranges of two models and their mark, the frame, the floor, two flags, the matrix.
        var flags = file.Length - (2 * 5) - 1 - 4 - 1 - 2;
        (file[flags], file[flags + 1]) = (7, 9);
        for (var i = 0; i < 64; i++)
        {
            file[flags - 64 + i] = (byte)(200 - i);
        }

        file = [.. file, 1, 2, 3];
        var document = Read(file) with { AccessoryPanel = new PmmAccessoryPanel(0, 12345) };

        var written = Written(document);

        Assert.Equal(file.Length, written.Length);
        Assert.Equal(file[(flags - 64)..], written[(flags - 64)..]);
        Assert.Equal(new PmmAccessoryPanel(0, 12345), Read(written).AccessoryPanel);
        Assert.Equal(new PmmAccessoryPanel(0, 3), PmmFiles.ReadUserFile(Samples[0]).AccessoryPanel);
    }

    /// <summary>
    /// As the recording pose_numbers of MMD 9.32 has it: of the three flags behind a bone's pose, the second is set when the bone was moved and not registered. The
    /// third is the selection.
    /// </summary>
    [Fact]
    public void Pmm_FlagsOfABoneNow_HaveTheirPlaces()
    {
        var file = Tool.Write(Full());
        var bone = new PmmBoneNow(new Vector3(1.5f, 2.5f, 3.5f), new Quaternion(0.5f, -0.5f, 0.5f, 0.5f), false, false, false);
        var pose = new[] { 1.5f, 2.5f, 3.5f, 0.5f, -0.5f, 0.5f, 0.5f }.SelectMany(BitConverter.GetBytes).ToArray();
        foreach (var (now, flags) in new[] { (bone, new byte[] { 0, 0, 0 }), (bone with { IsPhysicsOff = true }, [1, 0, 0]), (bone with { IsEdited = true }, [0, 1, 0]), (bone with { IsSelected = true }, [0, 0, 1]) })
        {
            var written = Written(WithModel(Read(file), 1, m => m with { Now = m.Now with { Bones = m.Now.Bones.SetItem(1, now) } }));

            var at = written.AsSpan().IndexOf(pose);
            Assert.Equal(flags, written[(at + pose.Length)..(at + pose.Length + 3)]);
            Assert.Equal(now, Read(written).Models[1].Now.Bones[1]);
        }
    }

    /// <summary>A file in which the keys stand as a user of MMD set them, and one that ends without the ranges.</summary>
    [Fact]
    public void Pmm_KeysInAnyOrder_StayInIt()
    {
        var project = new Project();
        var model = PmmFiles.DollAt(@"C:\doll.pmx");
        project.Models.Add(model);
        model.Morph("笑い", new MorphKey(111111, 0.1f), new MorphKey(222222, 0.2f));
        model.Morph("怒り", new MorphKey(333333, 0.3f), new MorphKey(444444, 0.4f));
        var file = Tool.Write(project);

        // The first keys are 0 and 1, the others 2 to 5 by track. Now they were set in the order 3, 5, 2, 4.
        const int size = 4 + 17;
        var start = PmmFiles.KeyAt(file, 111111) - 4;
        int[] numbers = [0, 1, 4, 2, 5, 3];
        var old = file[start..(start + (4 * size))];
        for (var key = 0; key < 4; key++)
        {
            var record = old[(key * size)..((key + 1) * size)];
            foreach (var at in new[] { 0, 8, 12 })
            {
                PmmFiles.Put(record, at, at == 12 && BitConverter.ToInt32(record, at) == 0 ? 0 : numbers[BitConverter.ToInt32(record, at)]);
            }

            record.CopyTo(file, start + ((BitConverter.ToInt32(record) - 2) * size));
        }

        PmmFiles.Put(file, start - 4 - (2 * 17) + 8, numbers[2]);
        PmmFiles.Put(file, start - 4 - 17 + 8, numbers[4]);
        var document = Read(file);
        Assert.Equal([0, 111111, 222222], document.Models[0].Morphs[0].Select(k => k.Frame));
        Assert.Equal([0, 333333, 444444], document.Models[0].Morphs[1].Select(k => k.Frame));
        Assert.Single(document.Warnings);    // the missing model
        Assert.Equal(file, Written(document));

        // One key goes, a new one and a copy come: the rest keeps its order, and the numbers have no gap.
        var changed = WithModel(document, 0, m => m with
        {
            Morphs = [[m.Morphs[0][0], new PmmMorphKey(50, 1, true), m.Morphs[0][2], m.Morphs[0][2] with { Frame = 222223 }], m.Morphs[1]],
        });
        var again = Read(Written(changed));
        Assert.Empty(PmmCompare.Differences(changed, again));
        Assert.Single(again.Warnings);
        Assert.Equal([0, 6, 2, 3], again.Models[0].Morphs[0].Select(k => k.Place));
        Assert.Equal([0, 5, 4], again.Models[0].Morphs[1].Select(k => k.Place));

        byte[] withoutRanges = [.. file[..^6], 0];
        Assert.Null(Read(withoutRanges).Settings.Ranges);
        Assert.Equal(withoutRanges, Written(Read(withoutRanges)));
    }

    /// <summary>0x879B and 0x81BE are both ∪, and 0x85 alone is no character. MMD finds bones by the bytes.</summary>
    [Fact]
    public void Pmm_OddSpelling_Stays()
    {
        var file = Tool.Write(Full());
        var name = Tool.Bytes("怒り");
        foreach (var odd in new byte[][] { [0x87, 0x9B, 0x82, 0xE8], [0x82, 0xE8, 0x41, 0x85], [0xED, 0x40, 0xFF, 0xA0] })
        {
            var changed = (byte[])file.Clone();
            for (var at = 0; changed.AsSpan(at).IndexOf(name) is >= 0 and var next; at += next + name.Length)
            {
                odd.CopyTo(changed, at + next);
            }

            Assert.NotEqual(file, changed);
            Assert.Equal(changed, Written(Read(changed)));
        }
    }

    [Theory]
    [InlineData("親♥")]
    [InlineData("한글")]
    [InlineData("絵文字😀")]
    public void Pmm_NameNotInCp932_Throws(string name)
    {
        var document = Read(Tool.Write(Full()));

        // Names from a model file do not stop the saving, only places of files.
        StaysAsItIs(WithModel(document, 0, m => m with { Name = name }), name);
        StaysAsItIs(WithModel(document, 1, m => m with { BoneNames = m.BoneNames.SetItem(1, name) }), name);
        Assert.Contains(name, Refused(WithModel(document, 1, m => m with { File = $@"C:\{name}\a.pmx" })));
        Assert.Contains(name, Refused(document with { Accessories = [document.Accessories[0] with { Name = name }] }));
        Assert.Contains(name, Refused(document with { Settings = document.Settings with { SoundFile = name } }));
    }

    [Fact]
    public void Pmm_LongPath_Throws()
    {
        var document = Read(Tool.Write(Full()));
        PmmDocument At(string path) => WithModel(document, 1, m => m with { File = path });
        var longest = @"C:\" + new string('あ', 126);    // 255 bytes and the zero
        Assert.Equal(longest, Read(Written(At(longest))).Models[1].File);

        var message = Refused(At(longest + "a"));

        Assert.Contains(longest + "a", message);
        Assert.Contains("長すぎ", message);
        Assert.Contains("長すぎ", Refused(document with { Settings = document.Settings with { Film = document.Settings.Film with { File = longest + "a" } } }));
        Assert.Contains("長すぎ", Refused(document with { Accessories = [document.Accessories[0] with { Name = new string('a', 100) }] }));
    }

    [Fact]
    public void Pmm_TooMany_Throws()
    {
        var document = Read(Tool.Write(Full()));
        PmmDocument Models(int count) => document with
        {
            Models = [.. Enumerable.Range(0, count).Select(i => document.Models[0] with { Number = i })],
            Settings = document.Settings with { Ranges = [.. Enumerable.Range(0, count).Select(i => (i, 3))] },
        };
        Assert.Equal(255, Read(Written(Models(255))).Models.Length);
        Assert.Contains("256 個", Refused(Models(256)));
        Assert.Contains("256 個", Refused(document with { Accessories = [.. Enumerable.Repeat(document.Accessories[0], 256)] }));
        Assert.Contains("描画順", Refused(WithModel(document, 1, m => m with { DrawOrder = 256 })));
        Assert.Contains("番号", Refused(WithModel(document, 1, m => m with { Number = -1 })));
        Assert.Contains("透明度", Refused(document with { Accessories = [document.Accessories[0] with { Now = document.Accessories[0].Now with { Transparency = 128 } }] }));
    }

    /// <summary>What the reader would read as something else, or not at all.</summary>
    [Fact]
    public void Pmm_DamagedDocument_Throws()
    {
        var document = Read(Tool.Write(Full()));
        PmmBoneKey Key(int frame) => document.Models[1].Bones[1][1] with { Frame = frame };
        PmmDocument Bones(params PmmBoneKey[] keys) => WithModel(document, 1, m => m with { Bones = m.Bones.SetItem(1, [.. keys]) });

        Written(Bones(Key(0), Key(5)));
        Assert.Contains("子", Refused(Bones()));
        Assert.Contains("子", Refused(Bones(Key(0), Key(5), Key(5))));
        Assert.Contains("子", Refused(Bones(Key(0), Key(5), Key(4))));
        Assert.Contains("子", Refused(Bones(Key(0) with { Move = new Vector3(0, float.NaN, 0) })));
        Assert.Contains("子", Refused(Bones(Key(0) with { Interpolation = [1, 2] })));
        Refused(WithModel(document, 1, m => m with { Bones = m.Bones.RemoveAt(0) }));
        Refused(WithModel(document, 1, m => m with { Display = [m.Display[0] with { Ik = [] }] }));
        Refused(document with { Settings = document.Settings with { Ranges = [] } });
    }

    /// <summary>
    /// Every value of a document, one after the other, is changed. It must arrive in the file, and the comparison must notice it. So
    /// neither can forget one, also not one that is added later.
    /// </summary>
    [Fact]
    public void Pmm_EveryValue_IsWrittenAndCompared()
    {
        var document = Read(Tool.Write(Full()));
        var seen = new HashSet<string>();
        foreach (var (path, value) in Variants(document))
        {
            var changed = (PmmDocument)value;
            seen.Add(path);
            var differences = PmmCompare.Differences(document, changed);
            // A key on another frame is one that is missing and one too many.
            var isFrame = path.EndsWith(".Frame", StringComparison.Ordinal);
            Assert.True(differences.Length == (isFrame ? 2 : 1), $"{path}: {string.Join(", ", differences)}");
            var lost = PmmCompare.Differences(changed, Read(Written(changed)));
            Assert.True(lost.IsEmpty, $"{path}: {string.Join(", ", lost)}");
        }

        Assert.True(seen.Count > 190, $"{seen.Count}");
    }

    /// <summary>Neither belongs to the project, or it is nowhere in the file.</summary>
    private static readonly HashSet<string> NotCompared =
    [
        "PmmDocument.Version", "PmmDocument.Notes", "PmmDocument.Warnings", "PmmDocument.Losses", "PmmModel.Data", "PmmAccessory.Data", "PmmUnknown.Offset", "PmmUnknown.Where",
        "PmmSettings.SelfShadowMode",
    ];

    private static IEnumerable<(string Path, object Value)> Variants(object value)
    {
        switch (value)
        {
            case bool flag:
                yield return ("", !flag);
                yield break;
            case byte number:
                yield return ("", (byte)(number ^ 1));
                yield break;
            case int number:
                yield return ("", number + 1);
                yield break;
            case float number:
                yield return ("", number + 1);
                yield break;
            case string text:
                yield return ("", text + "x");
                yield break;
            case Cp932Text text:
                yield return ("", (Cp932Text)(text.Text + "x"));
                // The same letter with other bytes, which stand here only.
                yield return ("(bytes)", Cp932Text.Of([0x87, 0x9B]));
                yield break;
            case IList list:
                // The last, so that the frames of keys keep their order. An empty list would leave out what belongs in it.
                Assert.NotEmpty(list);
                foreach (var (path, changed) in Variants(list[^1]!))
                {
                    yield return ($"[^1]{path}", ((dynamic)value).SetItem(list.Count - 1, (dynamic)changed));
                }

                yield break;
        }

        var type = value.GetType();
        var members = type.GetProperties().Where(p => p.CanWrite && p.GetIndexParameters().Length == 0).Cast<MemberInfo>().Concat(type.GetFields().Where(f => !f.IsStatic && !f.IsLiteral));
        foreach (var member in members)
        {
            // An accessory's values of now have no frame and no selection, and only keys have a place.
            if (NotCompared.Contains($"{type.Name}.{member.Name}") || member.Name == nameof(PmmKey.Place))
            {
                continue;
            }

            var part = member is PropertyInfo p ? p.GetValue(value) : ((FieldInfo)member).GetValue(value);
            foreach (var (path, changed) in Variants(part!))
            {
                if ($"{member.Name}{path}" is "Now.Frame" or "Now.IsSelected")
                {
                    continue;
                }

                var copy = type.GetMethod("<Clone>$")?.Invoke(value, null) ?? System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value);
                if (member is PropertyInfo property)
                {
                    property.SetValue(copy, changed);
                }
                else
                {
                    ((FieldInfo)member).SetValue(copy, changed);
                }

                yield return ($".{member.Name}{path}".Replace(".[", "["), copy!);
            }
        }
    }

    /// <summary>The recorded scene of the brief: one key of one bone is turned, one is gone, one is new.</summary>
    [Fact]
    public void Compare_NamesTheKey()
    {
        var data = new ModelData { Name = "人", Bones = [new Bone { Name = "センター" }, new Bone { Name = "右腕" }] };
        var project = new Project();
        project.Models.Add(PmmFiles.DollAt(@"C:\doll.pmx"));
        var model = new ProjectModel(new ModelInfo(data), @"C:\two.pmx");
        project.Models.Add(model);
        model.Bone("右腕", new BoneKey(30, Vector3.One, Quaternion.Identity), new BoneKey(40, Vector3.One, Quaternion.Identity));
        var file = Tool.Write(project);
        var document = Read(file);
        PmmDocument Keys(Func<ImmutableArray<PmmBoneKey>, ImmutableArray<PmmBoneKey>> change) =>
            WithModel(document, 1, m => m with { Bones = m.Bones.SetItem(1, change(m.Bones[1])) });

        Assert.Empty(PmmCompare.Differences(document, document));
        var turned = Keys(k => k.SetItem(1, k[1] with { Turn = new Quaternion(1, 0, 0, 0) }));
        Assert.Equal(["モデル2 右腕 フレーム30 回転"], PmmCompare.Differences(document, turned));
        var moved = Keys(k => k.SetItem(1, k[1] with { Frame = 31 }));
        Assert.Equal(["モデル2 右腕 フレーム30 キーがない", "モデル2 右腕 フレーム31 余分なキー"], PmmCompare.Differences(document, moved));
        Assert.Equal(["モデル2 右腕 フレーム40 キーがない"], PmmCompare.Differences(document, Keys(k => k[..2])));
        Assert.Equal(["モデルの数"], PmmCompare.Differences(document, document with { Models = document.Models[..1], Settings = document.Settings }));
        // Neither the place in the file nor a warning is a difference.
        Assert.Empty(PmmCompare.Differences(document, Keys(k => k.SetItem(1, k[1] with { Place = 77 })) with { Warnings = [], Notes = ["a"] }));

        using var folder = new TempFolder();
        var (reference, same) = (folder.Write("a.pmm", file), folder.Write("b.pmm", Written(document)));
        Assert.Equal(0, FacetStage.Compare.Program.Main(["pmm", reference, same]));
        Assert.Equal(1, FacetStage.Compare.Program.Main(["pmm", reference, folder.Write("c.pmm", Written(turned))]));
        Assert.Equal(2, FacetStage.Compare.Program.Main(["pmm", reference, folder.Write("d.pmm", file[..100])]));
        Assert.Equal(2, FacetStage.Compare.Program.Main(["pmm", reference, Path.Combine(folder.Path, "none.pmm")]));
    }

    /// <summary>An old project needs its models, which the command finds beside it.</summary>
    [Fact]
    public void Compare_OldProject_WithItsNewOne()
    {
        using var folder = new TempFolder();
        var sample = PmmFiles.UserFile(Samples[0]);
        Assert.Equal(0, FacetStage.Compare.Program.Main(["pmm", sample, folder.Write("new.pmm", Written(PmmFiles.ReadUserFile(Samples[0])))]));
    }

    /// <summary>Two names that read the same (or, cut within a character, nearly the same) have other bytes. Each keeps its own, in one model and in two.</summary>
    [Theory]
    [InlineData("81BE4141", "879B4141")]
    [InlineData("879B4141", "81BE4141")]
    [InlineData("82A04183", "82A04182")]
    public void Pmm_TwoSpellings_StayWhereTheyStand(string first, string second)
    {
        var data = new ModelData { Name = "人", Bones = [new Bone { Name = "甲乙" }, new Bone { Name = "丙丁" }], Morphs = [new Morph { Name = "戊己" }] };
        var project = new Project();
        project.Models.Add(new ProjectModel(new ModelInfo(data), @"C:\one.pmx"));
        project.Models.Add(new ProjectModel(new ModelInfo(new ModelData { Name = "鳥", Bones = [new Bone { Name = "庚辛" }] }), @"C:\two.pmx"));
        var file = Tool.Write(project);
        byte[] a = Convert.FromHexString(first), b = Convert.FromHexString(second);
        foreach (var (name, bytes) in new[] { ("甲乙", a), ("丙丁", b), ("戊己", a), ("庚辛", b) })
        {
            bytes.CopyTo(file, file.AsSpan().IndexOf(Tool.Bytes(name)));
        }

        var document = Read(file);

        Assert.Equal(file, Written(document));

        // The comparison sees when only the bytes are others.
        var same = WithModel(document, 0, m => m with { BoneNames = [m.BoneNames[0], m.BoneNames[0]] });
        Assert.Contains("モデル1 ボーンの名前", PmmCompare.Differences(document, same));

        // A name that the user gives anew, also the same text, has the usual bytes.
        string text = document.Models[0].BoneNames[1];
        var renamed = WithModel(document, 0, m => m with { BoneNames = m.BoneNames.SetItem(1, text) });
        Assert.True(Written(renamed).AsSpan().IndexOf(Cp932.Encoding.GetBytes(text)) > 0);
        var again = Read(Written(renamed));
        Assert.False(again.Models[0].BoneNames[1].HasOddBytes);
        Assert.Equal((document.Models[0].BoneNames[0], document.Models[1].BoneNames[0]), (again.Models[0].BoneNames[0], again.Models[1].BoneNames[0]));
        Assert.Empty(PmmCompare.Differences(renamed, again));
    }

    /// <summary>An old project takes the names from the model file. There a name can be cut within a character.</summary>
    [Fact]
    public void Pmm_Old_NameCutInTheModel_StaysCut()
    {
        byte[] cut = [];
        var old = PmmFiles.Read(File.ReadAllBytes(PmmFiles.UserFile(Samples[0])), written =>
        {
            var path = new FacetStage.Scene.AssetLocator(PmmFiles.Recording, Path.Combine(PmmFiles.Recording, "UserFile", "x.pmm")).Find(written)!;
            var file = File.ReadAllBytes(path);
            if (cut.Length > 0 || !file.AsSpan().StartsWith("Pmd"u8))
            {
                return ModelLoader.Load(path);
            }

            var name = Tool.Bytes("センター");
            var at = file.AsSpan().IndexOf((byte[])[.. name, 0]);
            if (at < 0)
            {
                return PmdReader.Read(new MemoryStream(file));
            }

            cut = [.. name[..^2], 0x41, 0x83];
            cut.CopyTo(file, at);
            return PmdReader.Read(new MemoryStream(file));
        });
        Assert.Equal(1, old.Version);
        Assert.NotEmpty(cut);

        var written = Written(old);

        Assert.True(written.AsSpan().IndexOf([(byte)cut.Length, .. cut]) > 0);
        Assert.Empty(PmmCompare.Differences(old, Read(written)));
    }

    /// <summary>A document that no file was read for: it says nothing about the bytes that nobody understands.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Pmm_NewProject_PassesTheComparison(int models)
    {
        var document = New(models);

        var again = Read(Written(document));

        Assert.Empty(PmmCompare.Differences(document, again));
        Assert.Empty(PmmCompare.Differences(again, document));
        Assert.Equal([64, 2], again.Unknown.Select(u => u.Bytes.Length));
        // Other bytes are still a difference, and a wrong number of them cannot be written.
        var other = document with { Unknown = [new PmmUnknown("最後の設定: 旗2つ", 0, [0, 1])] };
        Assert.Equal(["意味の分からないデータ（最後の設定: 旗2つ）"], PmmCompare.Differences(document, other));
        Assert.Empty(PmmCompare.Differences(other, Read(Written(other))));
        Assert.Contains("旗2つ", Refused(document with { Unknown = [new PmmUnknown("最後の設定: 旗2つ", 0, [0])] }));
        Assert.Contains("何か", Refused(document with { Unknown = [new PmmUnknown("何か", 0, [0])] }));
    }

    /// <summary>What leads nowhere, or to two things, is named, with the place where it stands.</summary>
    [Fact]
    public void Check_NamesBadReferences()
    {
        foreach (var (says, bad) in BadReferences())
        {
            Assert.Contains(PmmCheck.Problems(bad), text => says.All(word => text.Contains(word)));
            Assert.All(PmmCheck.Problems(bad), text => InBothLanguages(text));
        }

        Assert.Empty(PmmCheck.Problems(Read(Tool.Write(Full()))));
        Assert.Empty(PmmCheck.Problems(New(2)));
        Assert.All(SavedByMmd(), file => Assert.Empty(PmmCheck.Problems(Read(File.ReadAllBytes(file)))));
        Assert.All(Samples, file => Assert.Empty(PmmCheck.Problems(PmmFiles.ReadUserFile(file))));
    }

    /// <summary>Each with words that must stand in the message about it.</summary>
    private static (string[] Says, PmmDocument Document)[] BadReferences()
    {
        var document = Read(Tool.Write(Full()));
        PmmDocument Model(Func<PmmModel, PmmModel> change) => WithModel(document, 1, change);
        var hat = document.Accessories[0];
        var none = new PmmBoneRef(99, 0);
        var bone = new PmmBoneRef(5, 3);
        return
        [
            (["番号", "one", "two"], Named(Model(m => m with { Number = document.Models[0].Number }))),
            (["範囲", "99"], document with { Settings = document.Settings with { Ranges = [(0, 3), (99, 3)] } }),
            (["範囲", "0"], document with { Settings = document.Settings with { Ranges = [(0, 3), (0, 3)] } }),
            (["選択中のモデル", "2"], document with { View = document.View with { SelectedModel = 2 } }),
            (["選択中のモデル", "5"], New(0) with { View = document.View with { SelectedModel = 5 } }),
            (["選択ボーン", "99999", "モデル"], Model(m => m with { Panel = m.Panel with { SelectedBone = 99999 } })),
            (["IK", "99999", "モデル"], Model(m => m with { IkBones = [99999] })),
            (["外部親", "99999", "モデル"], Model(m => m with { ParentableBones = m.ParentableBones.SetItem(1, 99999) })),
            (["アクセサリ", "9"], document with { AccessoryPanel = new PmmAccessoryPanel(9, 0) }),
            (["アクセサリ", "9"], New(0) with { AccessoryPanel = new PmmAccessoryPanel(9, 0) }),
            (["カメラ", "フレーム 10", "99"], document with { Camera = document.Camera.SetItem(1, document.Camera[1] with { Follow = none }) }),
            (["カメラ", "フレーム 10", "3"], document with { Camera = document.Camera.SetItem(1, document.Camera[1] with { Follow = bone }) }),
            (["カメラ", "99"], document with { CameraNow = document.CameraNow with { Follow = none } }),
            (["アクセサリ", "フレーム 5", "99"], document with { Accessories = [hat with { Keys = hat.Keys.SetItem(1, hat.Keys[1] with { Parent = none }) }] }),
            (["アクセサリ", "99"], document with { Accessories = [hat with { Now = hat.Now with { Parent = none } }] }),
            (["表示とIK", "フレーム 50", "99"], Model(m => m with { Display = m.Display.SetItem(1, m.Display[1] with { Parents = m.Display[1].Parents.SetItem(0, none) }) })),
            (["今の値", "99"], Model(m => m with { Now = m.Now with { Parents = m.Now.Parents.SetItem(0, m.Now.Parents[0] with { Parent = none }) } })),
            (["照明", "-5"], document with { Light = document.Light.SetItem(0, document.Light[0] with { Frame = -5 }) }),
        ];

        static PmmDocument Named(PmmDocument document) =>
            document with { Models = [document.Models[0] with { Name = "one" }, document.Models[1] with { Name = "two" }] };
    }

    [Fact]
    public void Pmm_WhatDoesNotFit_IsNamed()
    {
        var document = Read(Tool.Write(Full()));
        PmmDocument Model(Func<PmmModel, PmmModel> change) => WithModel(document, 1, change);
        (string[] Says, PmmDocument Document)[] all =
        [
            (["範囲", "2 個", "1 個"], document with { Models = document.Models[..1], View = document.View with { SelectedModel = 0 } }),
            (["パネル", "6 個", "1 個"], document with { View = document.View with { OpenPanels = [true] } }),
            (["選択モーフ", "4 個"], Model(m => m with { Panel = m.Panel with { SelectedMorphs = [0] } })),
            (["ボーン", "3 個", "2 個"], Model(m => m with { Bones = m.Bones.RemoveAt(0) })),
            (["モーフ", "2 個", "1 個"], Model(m => m with { Now = m.Now with { Morphs = m.Now.Morphs.RemoveAt(0) } })),
            (["補間曲線", "16 個", "2 個", "子"], Model(m => m with { Bones = m.Bones.SetItem(1, [m.Bones[1][0] with { Interpolation = [1, 2] }]) })),
            (["タイムライン", "3 個", "0 個"], document with { Settings = document.Settings with { TimelineState = [] } }),
            (["キーがありません", "子"], Model(m => m with { Bones = m.Bones.SetItem(1, []) })),
            (["フレーム 20", "子"], Model(m => m with { Bones = m.Bones.SetItem(1, [m.Bones[1][0], m.Bones[1][1], m.Bones[1][1]]) })),
        ];
        foreach (var (says, bad) in all)
        {
            var message = Refused(bad);
            Assert.All(says, word => Assert.Contains(word, message));
            Assert.DoesNotContain("データが正しくない", message);
        }
    }

    /// <summary>Every array of a document, one after the other, is left unset, as `default` leaves it.</summary>
    [Fact]
    public void Pmm_UnsetArray_IsRefused()
    {
        var document = Read(Tool.Write(Full()));
        var count = 0;
        foreach (var (path, value) in Unset(document))
        {
            count++;
            var error = Record.Exception(() => PmmWriter.Write(new MemoryStream(), (PmmDocument)value));
            Assert.True(error is WriteException, $"{path}: {error}");
            InBothLanguages(error.Message);
        }

        Assert.True(count >= 35, $"{count}");
    }

    private static IEnumerable<(string Path, object Value)> Unset(object value)
    {
        if (value is string or Cp932Text || value.GetType().IsPrimitive)
        {
            yield break;
        }

        if (value is IList list)
        {
            yield return ("", Activator.CreateInstance(value.GetType())!);
            for (var i = 0; i < list.Count; i += Math.Max(1, list.Count - 1))
            {
                foreach (var (path, changed) in Unset(list[i]!))
                {
                    yield return ($"[{i}]{path}", ((dynamic)value).SetItem(i, (dynamic)changed));
                }
            }

            yield break;
        }

        foreach (var property in value.GetType().GetProperties().Where(p => p.CanWrite && p.GetIndexParameters().Length == 0 && p.Name is not ("Data" or "Notes" or "Warnings" or "Losses")))
        {
            foreach (var (path, changed) in property.GetValue(value) is { } part ? Unset(part) : [])
            {
                var copy = value.GetType().GetMethod("<Clone>$")?.Invoke(value, null) ?? System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value);
                property.SetValue(copy, changed);
                yield return ($".{property.Name}{path}", copy!);
            }
        }
    }

    [Fact]
    public void Compare_NamesWhatIsMissing()
    {
        var document = Read(Tool.Write(Full()));
        PmmDocument Model(Func<PmmModel, PmmModel> change) => WithModel(document, 1, change);
        Assert.Equal(["モデル2 ボーンのキーの列の数"], Both(Model(m => m with { Bones = m.Bones[..1] })));
        Assert.Equal(["モデル2 モーフのキーの列の数"], Both(Model(m => m with { Morphs = m.Morphs[..1] })));
        Assert.Equal(["モデル2 ボーンの今の値の数"], Both(Model(m => m with { Now = m.Now with { Bones = [] } })));
        Assert.Equal(["モデル2 モーフの今の値の数"], Both(Model(m => m with { Now = m.Now with { Morphs = [] } })));

        string[] Both(PmmDocument other)
        {
            var differences = PmmCompare.Differences(document, other);
            Assert.Equal(differences, PmmCompare.Differences(other, document));
            return [.. differences];
        }
    }

    /// <summary>Made in memory, as a new project of the program will be.</summary>
    private static PmmDocument New(int models)
    {
        ImmutableArray<byte> curves = KeyCurves.ToPmm(new KeyCurve[4]), cameraCurves = KeyCurves.ToPmm(new KeyCurve[6]);
        return new PmmDocument
        {
            Version = 2,
            View = new PmmView(640, 480, 200, 30, false, [true, true, true, true, true, true], 0),
            Models = [.. Enumerable.Range(0, models).Select(i => new PmmModel
            {
                Number = i, Name = $"人{i}", NameEnglish = "", File = $@"C:\{i}.pmx", Data = null,
                BoneNames = ["頭"], MorphNames = ["笑い"], IkBones = [], ParentableBones = [-1],
                Bones = [[new PmmBoneKey(0, default, Quaternion.Identity, curves, false, false)]],
                Morphs = [[new PmmMorphKey(0, 0, false)]],
                Display = [new PmmDisplayKey(0, true, [], [PmmBoneRef.None], false)],
                Now = new PmmModelNow([new PmmBoneNow(default, Quaternion.Identity, false, false, true)], [0], [], [new PmmParentNow(0, 0, PmmBoneRef.None)]),
                DrawOrder = i, CalculationOrder = i + 1, IsVisible = true, IsAdditive = false, EdgeSize = 1, HasSelfShadow = true, LastFrame = 0,
                Panel = new PmmModelPanel(0, [0, 0, 0, 0], [true], 0),
            })],
            Accessories = [],
            AccessoryPanel = new PmmAccessoryPanel(0, 0),
            Camera = [new PmmCameraKey(0, -45, new Vector3(0, 10, 0), default, PmmBoneRef.None, cameraCurves, false, 30, false)],
            CameraNow = new PmmCameraNow(new Vector3(0, 10, 0), new Vector3(0, 0, -45), default, false, PmmBoneRef.None),
            Light = [new PmmLightKey(0, Vector3.One, -Vector3.One, false)],
            LightNow = new PmmLightNow(Vector3.One, -Vector3.One),
            Gravity = [new PmmGravityKey(0, false, 10, 9.8f, -Vector3.UnitY, false)],
            GravityNow = new PmmGravityNow(9.8f, 10, -Vector3.UnitY, false),
            SelfShadow = [new PmmSelfShadowKey(0, 1, 0.01125f, false)],
            Settings = new PmmSettings { Ranges = [.. Enumerable.Range(0, models).Select(i => (i, 3))] },
            Unknown = [], Notes = [], Warnings = [],
        };
    }

    /// <summary>A project with something in every list. The files that it names do not exist.</summary>
    private static Project Full()
    {
        var project = new Project { Width = 640, Height = 480, Floor = false, Sound = @"C:\a\song.wav" };
        project.Models.Add(PmmFiles.DollAt(@"C:\a\one.pmx"));
        var model = PmmFiles.DollAt(@"C:\a\two.pmx", number: 5);
        project.Models.Add(model);
        model.Bone("子", new BoneKey(40, Vector3.One, Quaternion.Identity), new BoneKey(20, new Vector3(1, 2, 3), Quaternion.CreateFromYawPitchRoll(1, 0.5f, 0.2f)) { PhysicsOff = true });
        model.Morph("怒り", new MorphKey(30, 0.25f));
        model.Display(50, visible: false, ikOff: ["足ＩＫ"], (null, new Parent(0, 1)), ("足ＩＫ", new Parent(0, 2)));
        project.Camera.Add(new CameraKey(10, -20, new Vector3(1, 2, 3), new Vector3(4, 5, 6)) { Follow = new Parent(5, 1), Perspective = false, ViewAngle = 77 });
        project.Light.Add(new LightKey(11, new Vector3(0.1f, 0.2f, 0.3f), Vector3.UnitX));
        project.Gravity.Add(new GravityKey(12, 3, Vector3.UnitZ));
        project.SelfShadow.Add(new SelfShadowKey(13, 2, 0.05f));
        var hat = new ProjectAccessory(@"C:\a\hat.x");
        hat.Keys.Add(new AccessoryKey(5, new Vector3(1, 2, 3), new Vector3(4, 5, 6), 7) { Visible = false, Transparency = 33, Parent = new Parent(5, 2) });
        project.Accessories.Add(hat);
        return project;
    }
}
