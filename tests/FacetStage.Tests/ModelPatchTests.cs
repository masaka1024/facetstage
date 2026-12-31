using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>Models with changes: the new file has them, and everything else as the old one has it, byte for byte.</summary>
public sealed class ModelPatchTests
{
    private const int Name = 20;

    /// <summary>What a file says, without where it lies.</summary>
    private static ModelData Read(byte[] file) => file.AsSpan().StartsWith("PMX "u8) ? PmxReader.Read(new MemoryStream(file)) : PmdReader.Read(new MemoryStream(file));

    private static byte[] Write(byte[] file, ModelDraft draft) => file.AsSpan().StartsWith("PMX "u8) ? PmxPatch.Write(file, draft) : PmdPatch.Write(file, draft);

    private static ModelDraft As(ModelData model) => new(EnglishNames.Of(model), ModelToons.Of(model));

    /// <summary>Only what one can see of the files is written: a draft that says what the model has already changes nothing.</summary>
    [Theory]
    [InlineData("mmd:UserFile/Model", 10)]
    [InlineData("ray:", 50)]
    [InlineData("ia:", 1)]
    [InlineData("alicia:", 1)]
    [InlineData("v4x:", 1)]
    [InlineData("check:", 3)]
    [InlineData("edit:", 1)]
    [InlineData("output:", 3)]
    [InlineData("rest:", 10)]
    public void Patch_NoChange_IsTheSameFile(string root, int atLeast)
    {
        var files = Directory.GetFiles(TestPaths.Require(root), "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToUpperInvariant() is ".PMD" or ".PMX")

            // What MMD left when it stopped in the middle of saving a PMX (extend); it is no model.
            .Where(f => !f.EndsWith(".pmx.pmd", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.True(files.Length >= atLeast, $"only {files.Length} models");

        // One that was made for a recording and is cut off; it was made anew beside it.
        files = [.. files.Where(f => root != "check:" || Path.GetRelativePath(TestPaths.Require(root), f) != "opacity.pmx")];
        Assert.All(files, file =>
        {
            var bytes = File.ReadAllBytes(file);
            var model = Read(bytes);
            foreach (var draft in new[] { ModelDraft.Empty, As(model) })
            {
                Assert.True(bytes.AsSpan().SequenceEqual(Write(bytes, draft)), Path.GetFileName(file));
            }
        });
    }

    /// <summary>One name of each kind, in models from files and in both formats; all bytes besides are the same.</summary>
    [Theory]
    [InlineData("pmd")]
    [InlineData("old")]
    [InlineData("pmx")]
    [InlineData("utf8")]
    public void Patch_EnglishNames_ReadBack(string kind)
    {
        var file = Make(kind);
        var model = Read(file);
        var before = EnglishNames.Of(model);
        var names = Changed(before, model);
        var after = Read(Write(file, new ModelDraft(names, null)));
        Assert.Equal(names, EnglishNames.Of(after));
        Assert.Equal(Say(model, english: false), Say(after, english: false));
        Assert.Empty(after.Warnings);

        // Back again it is the file that it was. A PMD can have the end of a line in the name of a frame, which nobody sees and which does not come back.
        if (kind is "pmx" or "utf8")
        {
            Assert.Equal(file, Write(Write(file, new ModelDraft(names, null)), new ModelDraft(before, null)));
        }
    }

    private static EnglishNames Changed(EnglishNames names, ModelData model) => names with
    {
        Model = "Doll", Comment = "Two\nlines", Bones = names.Bones.SetItem(1, "head_e"), Morphs = names.Morphs.SetItem(names.Morphs.Length - 1, new string('m', Name - 1)),
        Frames = names.Frames.IsEmpty ? names.Frames : names.Frames.SetItem(0, "bones"),
    };

    /// <summary>A file that ends before there were English names and toons: each part comes with those before it, and only so far as it is needed.</summary>
    [Fact]
    public void Patch_OldPmd_GetsItsEnglishPart()
    {
        var file = Make("old");
        var model = Read(file);
        Assert.False(model.HasEnglish);
        var names = Changed(EnglishNames.Of(model), model);
        var (bones, morphs) = (model.Bones.Length, model.Morphs.Length - 1);
        var english = 1 + Name + 256 + (Name * (bones + morphs)) + (50 * names.Frames.Length);

        var named = Write(file, new ModelDraft(names, null));
        Assert.Equal(file, named[..file.Length]);
        Assert.Equal(file.Length + english, named.Length);
        Assert.Equal((names.Bones[0], "センター"), (Read(named).Bones[0].NameEnglish, names.Bones[0]));

        var toons = ModelToons.Of(model).SetItem(2, "a.bmp");
        var toon = Write(file, new ModelDraft(null, toons));
        Assert.Equal([.. file, 0], toon[..(file.Length + 1)]);
        Assert.Equal((file.Length + 1 + 1000, false), (toon.Length, Read(toon).HasEnglish));
        Assert.Equal(toons.AsEnumerable(), Read(toon).ToonFiles);

        // The byte that says there are none is no longer true.
        var both = Write(toon, new ModelDraft(names, null));
        Assert.Equal(named.Length + 1000, both.Length);
        Assert.Equal((names, toons), (EnglishNames.Of(Read(both)), ModelToons.Of(Read(both)).ToImmutableArray() is var now && now.SequenceEqual(toons) ? toons : now));
    }

    [Fact]
    public void Patch_KeepsUnknownTail()
    {
        byte[] tail = [1, 2, 3, 250, 0];
        foreach (var kind in new[] { "pmd", "pmx", "utf8" })
        {
            byte[] file = [.. Make(kind), .. tail];
            var model = Read(file);
            var draft = new ModelDraft(Changed(EnglishNames.Of(model), model), ModelToons.Of(model).SetItem(0, "x.bmp"));
            var after = Write(file, draft);
            Assert.Equal(tail, after[^tail.Length..]);
            Assert.NotEqual(file, after);
        }
    }

    /// <summary>Whatever else is changed, the bodies and joints are copied as they are, with all bytes that nobody reads.</summary>
    [Theory]
    [InlineData("miku")]
    [InlineData("pmd")]
    [InlineData("pmx")]
    [InlineData("utf8")]
    public void Patch_KeepsBodiesAndJoints(string kind)
    {
        var file = kind == "miku" ? File.ReadAllBytes(PmmFiles.UserFile(@"Model\初音ミク.pmd")) : Make(kind);
        var model = Read(file);
        Assert.True(model.RigidBodies.Length >= 2 && model.Joints.Length >= 1);
        var after = Write(file, new ModelDraft(Changed(EnglishNames.Of(model), model), ModelToons.Of(model).SetItem(ModelToons.NumberOfMaterials(model).First(n => n >= 0), "new.bmp")));
        Assert.NotEqual(file[..BodiesOf(file)], after[..BodiesOf(after)]);
        Assert.Equal(file[BodiesOf(file)..], after[BodiesOf(after)..]);
        Assert.Equal((model.RigidBodies.Length, model.RigidBodies.Length), (BitConverter.ToInt32(file, BodiesOf(file)), BitConverter.ToInt32(after, BodiesOf(after))));

        // Behind the toons of a PMD, and behind the last group of the small PMX: that has nothing in it, so only a byte and a count follow its name.
        static int BodiesOf(byte[] file)
        {
            if (file.AsSpan().StartsWith("PMX "u8))
            {
                var pmx = new PmxPlaces();
                PmxReader.Read(new MemoryStream(file), pmx);
                return pmx.Frames[^1].Start + pmx.Frames[^1].Length + 1 + sizeof(int);
            }

            var pmd = new PmdPlaces();
            PmdReader.Read(new MemoryStream(file), pmd);
            return pmd.Toons + (ModelToons.Count * PmdReader.ToonNameSize);
        }
    }

    /// <summary>A name of 20 bytes has no end in the file. Nobody knows whether MMD reads it, so none is made; but what the file has stays as long as nobody changes it.</summary>
    [Fact]
    public void Patch_NameWithoutEnd_StaysAndIsNeverMade()
    {
        var file = Make("pmd");
        var places = new PmdPlaces();
        PmdReader.Read(new MemoryStream(file), places);
        var full = new string('f', Name);
        Encoding.ASCII.GetBytes(full).CopyTo(file, places.English + 1 + Name + 256);
        var model = Read(file);
        var names = EnglishNames.Of(model);
        Assert.Equal(full, names.Bones[0]);
        var after = Write(file, new ModelDraft(names with { Bones = names.Bones.SetItem(1, "other") }, null));
        Assert.Equal((full, "other"), (Read(after).Bones[0].NameEnglish, Read(after).Bones[1].NameEnglish));
        Assert.Throws<WriteException>(() => Write(file, new ModelDraft(names with { Bones = names.Bones.SetItem(1, full) }, null)));

        // Its Japanese name becomes the English one of an old file: then with an end, and without half a letter.
        var old = Make("old");
        Cp932.Encoding.GetBytes("あいうえおかきくけこ").CopyTo(old, places.Bones);
        var copied = EnglishNames.Of(Read(old));
        Assert.Equal("あいうえおかきくけ", copied.Bones[0]);
        var named = Write(old, new ModelDraft(copied with { Model = "x" }, null));
        Assert.Equal(("あいうえおかきくけこ", "あいうえおかきくけ"), (Read(named).Bones[0].Name, Read(named).Bones[0].NameEnglish));
        Assert.Equal(old, named[..old.Length]);
    }

    [Theory]
    [InlineData("pmd")]
    [InlineData("pmx")]
    [InlineData("utf8")]
    public void Patch_Toons_ReadBack(string kind)
    {
        var file = Make(kind);
        var model = Read(file);
        var numbers = ModelToons.NumberOfMaterials(model);
        var used = numbers.First(n => n >= 0);
        foreach (var name in new[] { "縞.bmp", "toon07.bmp" })
        {
            var draft = new ModelDraft(null, ModelToons.Of(model).SetItem(used, name));
            var after = Read(Write(file, draft));
            foreach (var (i, material) in after.Materials.Index())
            {
                Assert.Equal(numbers[i] == used ? name : ModelToons.NameAt(model, model.Materials[i]), ModelToons.NameAt(after, material));
            }

            // The picture has it as the file will have it.
            var seen = draft.Seen(model);
            Assert.Equal(after.Materials.Select(m => ModelToons.NameAt(after, m)), seen.Materials.Select(m => ModelToons.NameAt(seen, m)));
            Assert.Equal(Say(model, toons: false), Say(after, toons: false));
        }

        Assert.Throws<WriteException>(() => Write(file, new ModelDraft(null, ["a.bmp"])));
    }

    /// <summary>A number of one byte has no room for more: that is said, and no file with wrong numbers is made.</summary>
    [Fact]
    public void Patch_TooManyTextures_IsRefused()
    {
        var file = new PmxBuilder { Materials = { (b, w) => Material(b, w, 0) } }.Textured([.. Enumerable.Range(0, 128).Select(i => $"{i}.png")]).Build();
        var toons = ModelToons.Of(Read(file)).SetItem(0, "a.bmp");
        Assert.Contains("足せません", Assert.Throws<WriteException>(() => Write(file, new ModelDraft(null, toons))).Message);
        Assert.Equal("5.png", ModelToons.Of(Read(Write(file, new ModelDraft(null, toons.SetItem(0, "5.png")))))[0]);
    }

    /// <summary>What the format has no room for never gets into a file, whoever asks.</summary>
    [Fact]
    public void Patch_TooLong_IsRefused()
    {
        var file = Make("pmd");
        var names = EnglishNames.Of(Read(file));
        var error = Assert.Throws<WriteException>(() => Write(file, new ModelDraft(names with { Bones = names.Bones.SetItem(0, new string('a', 20)) }, null)));
        Assert.Contains("半角で19文字", error.Message);
        Assert.Throws<WriteException>(() => Write(file, new ModelDraft(null, ModelToons.Of(Read(file)).SetItem(0, new string('a', 96) + ".bmp"))));
        Assert.Throws<WriteException>(() => Write(file, new ModelDraft(names with { Model = "😀" }, null)));
        Assert.Throws<WriteException>(() => Write(file, new ModelDraft(names with { Bones = [] }, null)));
    }

    /// <summary>
    /// The changes that a person made in MMD, made here; but for those of 物理演算編集, which this program does not have. What was changed has to read as MMD's file does. In what else both differ, every single value is named here with its reason, and anything
    /// beside it is a fault; and what nobody changed has not one other byte than the file before.
    /// </summary>
    [Theory]
    [InlineData("pmd_same")]
    [InlineData("pmd_name")]
    [InlineData("pmd_toon")]
    [InlineData("miku_same")]
    [InlineData("miku_name")]
    [InlineData("miku_physics_on")]
    public void Extend_MatchesMmd(string name)
    {
        var folder = Path.Combine(RestRecordings.Get("extend").Folder, "モデル");
        var file = File.ReadAllBytes(name.StartsWith("miku") ? PmmFiles.UserFile(@"Model\初音ミク.pmd") : Path.Combine(folder, "edited.pmd"));
        var theirs = File.ReadAllBytes(Path.Combine(folder, name + ".pmd"));
        var (model, mmd) = (Read(file), Read(theirs));
        var draft = DraftOf(name, model);
        var written = Write(file, draft);
        var own = Read(written);

        // 1: what was changed reads as in MMD's file.
        var (said, theirsSaid) = (Say(own), Say(mmd));
        var changed = Say(draft.Seen(model)).Where(s => Say(model).GetValueOrDefault(s.Key) != s.Value).Select(s => s.Key).ToHashSet();
        var others = said.Keys.Union(theirsSaid.Keys).Where(key => said.GetValueOrDefault(key) != theirsSaid.GetValueOrDefault(key)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(name is "pmd_same" or "miku_same", draft.IsEmpty);
        Assert.Equal(draft.IsEmpty, changed.Count == 0);

        // 2: every other difference has its reason.
        var allowed = Allowed(name, model);
        Assert.Equal(allowed.Select(a => $"{a.Key}: {a.Value}").Order(StringComparer.Ordinal), others.Select(key => $"{key}: {said.GetValueOrDefault(key)} / {theirsSaid.GetValueOrDefault(key)}").Order(StringComparer.Ordinal));

        // 3: nothing else has other bytes.
        Assert.Equal(Kept(file, model, draft), Kept(written, model, draft));
        if (draft.IsEmpty)
        {
            Assert.Equal(file, written);
        }
    }

    /// <summary>What was done in MMD, from the steps of the recording.</summary>
    private static ModelDraft DraftOf(string name, ModelData model)
    {
        var names = EnglishNames.Of(model);
        return name switch
        {
            "pmd_name" => new(names with
            {
                Model = "edited_e", Bones = names.Bones.SetItem(Bone(SmallPmd.EditedBone), "head_e"), Morphs = names.Morphs.SetItem(Array.FindIndex(model.Morphs, m => m.Name == SmallPmd.EditedMorph), "blink_e"),
            }, null),
            "miku_name" or "miku_physics_on" => new(names with { Bones = names.Bones.SetItem(Bone("頭"), "head_e") }, null),
            "pmd_toon" => new(null, ModelToons.Of(model).SetItem(0, "toon_stripes.bmp")),
            _ => ModelDraft.Empty,
        };

        int Bone(string bone) => Array.FindIndex(model.Bones, b => b.Name == bone);
    }

    /// <summary>In what a file of this program and one of MMD differ although the same was done, "own / MMD", and why.</summary>
    private static Dictionary<string, string> Allowed(string name, ModelData model)
    {
        var result = new Dictionary<string, string>();
        if (name.StartsWith("pmd") && name != "pmd_name")
        {
            // MMD writes the Japanese names as English ones into a file that has none, though nobody has asked for it.
            result.Add("英語あり", "False / True");
            var copies = EnglishNames.Of(model);
            result.Add("英語 モデル名", " / " + copies.Model);
            result.Add("英語 モデル情報", " / " + copies.Comment);
            foreach (var (i, text) in copies.Bones.Index())
            {
                result.Add($"英語 ボーン{i}", " / " + text);
            }

            foreach (var (i, text) in copies.Morphs.Index().Where(m => m.Item.Length > 0))
            {
                result.Add($"英語 表情{i}", " / " + text);
            }

            foreach (var (i, text) in copies.Frames.Index())
            {
                result.Add($"英語 区分{i + 2}", " / " + text);
            }
        }

        if (name is "pmd_same" or "pmd_name" or "pmd_toon" or "miku_same" or "miku_name")
        {
            // While 物理演算 is off, MMD makes the bodies that physics moves follow their bones, in the file too; those without a bone stay.
            foreach (var (i, body) in model.RigidBodies.Index().Where(b => b.Item.Mode != 0 && b.Item.Bone >= 0))
            {
                result.Add($"剛体{i} 種類", $"{body.Mode} / 0");
            }
        }

        return result;
    }

    /// <summary>All values of a model that the window for them can change, and hashes of the rest.</summary>
    private static Dictionary<string, string> Say(ModelData model, bool english = true, bool toons = true)
    {
        var result = new Dictionary<string, string>
        {
            ["モデル名"] = model.Name, ["モデル情報"] = model.Comment,
            ["頂点"] = Hash(model.Vertices.Select(v => $"{v.Position} {v.Normal} {v.Uv} {v.Bone0} {v.Bone1} {v.Weight0} {v.EdgeScale}")), ["面"] = Hash(model.Indices),
            ["材質"] = Hash(model.Materials.Select(m => $"{m.Name} {m.Diffuse} {m.Specular} {m.SpecularPower} {m.Ambient} {m.Flags} {m.TextureIndex} {m.SphereIndex} {m.SphereMode} {m.IndexCount} {m.Memo} {m.PmdToon} {m.PmdEdgeByte}")),
            ["ボーン"] = Hash(model.Bones.Select(b => $"{b.Name} {b.Position} {b.Parent} {b.Flags} {b.TailBone} {b.AppendParent} {b.AppendRate} {b.Ik?.Target} {b.Ik?.LimitAngle}")),
            ["表情"] = Hash(model.Morphs.Select(m => $"{m.Name} {m.Panel} {m.Type} {string.Join(",", m.Vertices)}")),
            ["表示枠"] = Hash(model.DisplayFrames.Select(f => $"{f.Name} {f.Special} {string.Join(",", f.Elements)}")),
        };
        if (english)
        {
            result.Add("英語あり", $"{model.HasEnglish}");
            result.Add("英語 モデル名", model.NameEnglish);
            result.Add("英語 モデル情報", model.CommentEnglish);
            Add("英語 ボーン", model.Bones.Select(b => b.NameEnglish));
            Add("英語 表情", model.Morphs.Select(m => m.NameEnglish));
            Add("英語 区分", model.DisplayFrames.Select(f => f.NameEnglish));
        }

        if (toons)
        {
            Add("トゥーン", model.Format == ModelFormat.Pmd ? model.ToonFiles : []);
            Add("材質のトゥーン", model.Materials.Select(m => ModelToons.NameAt(model, m)));
        }

        foreach (var (i, b) in model.RigidBodies.Index())
        {
            Values($"剛体{i}", ("名前", b.Name), ("英語名", b.NameEnglish), ("ボーン", b.Bone), ("グループ", b.Group), ("相手", b.Mask), ("形", b.Shape), ("大きさ", b.Size), ("位置", b.Position), ("角度", b.Rotation),
                ("質量", b.Mass), ("移動減衰", b.LinearDamping), ("回転減衰", b.AngularDamping), ("反発", b.Restitution), ("摩擦", b.Friction), ("種類", b.Mode));
        }

        foreach (var (i, j) in model.Joints.Index())
        {
            Values($"ジョイント{i}", ("名前", j.Name), ("英語名", j.NameEnglish), ("剛体A", j.RigidBodyA), ("剛体B", j.RigidBodyB), ("位置", j.Position), ("角度", j.Rotation), ("移動の下限", j.PositionMin), ("移動の上限", j.PositionMax),
                ("回転の下限", j.RotationMin), ("回転の上限", j.RotationMax), ("移動のばね", j.PositionSpring), ("回転のばね", j.RotationSpring));
        }

        return result;

        void Add(string what, IEnumerable<string> texts)
        {
            foreach (var (i, text) in texts.Index())
            {
                result.Add($"{what}{i}", text);
            }
        }

        void Values(string what, params (string Name, object Value)[] values)
        {
            foreach (var (part, value) in values)
            {
                result.Add($"{what} {part}", value is Vector3 v ? string.Create(CultureInfo.InvariantCulture, $"{v.X:R}, {v.Y:R}, {v.Z:R}") : Convert.ToString(value, CultureInfo.InvariantCulture)!);
            }
        }

        static string Hash<T>(IEnumerable<T> items) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", items))));
    }

    /// <summary>The bytes of a PMD without those that belong to what is changed. The bodies and joints always remain.</summary>
    /// <param name="model">Before the changes.</param>
    private static byte[] Kept(byte[] file, ModelData model, ModelDraft draft)
    {
        var places = new PmdPlaces();
        PmdReader.Read(new MemoryStream(file), places);
        var parts = new List<(int Start, int End)>();
        var toons = places.Toons;
        if (draft.Names is { } names)
        {
            var had = EnglishNames.Of(model);
            if (names.Bones.Contains("head_e") && names.Model != "edited_e")
            {
                var at = places.English + 1 + Name + 256 + (names.Bones.IndexOf("head_e") * Name);
                parts.Add((at, at + Name));
            }
            else
            {
                parts.Add((places.English, toons));
            }

            Assert.NotEmpty(had.Bones);
        }

        if (draft.Toons is not null)
        {
            parts.Add((toons, toons + 100));
        }

        return [.. file.Where((_, i) => !parts.Any(p => i >= p.Start && i < p.End))];
    }

    private static void Material(PmxBuilder b, BinaryWriter w, int toon)
    {
        b.Text(w, "材質");
        b.Text(w, "material");
        PmxBuilder.Floats(w, 1, 1, 1, 1, 0, 0, 0, 5, 0.5f, 0.5f, 0.5f);
        w.Write((byte)0);
        PmxBuilder.Floats(w, 0, 0, 0, 1, 1);
        b.Index(w, 0);
        b.Index(w, -1);
        w.Write((byte)0);
        if (toon < 0)
        {
            w.Write((byte)0);
            b.Index(w, ~toon);
        }
        else
        {
            w.Write((byte)1);
            w.Write((byte)toon);
        }

        b.Text(w, "");
        w.Write(0);
    }

    /// <summary>Small models with everything that can be changed.</summary>
    private static byte[] Make(string kind)
    {
        if (kind is "pmd" or "old")
        {
            var file = SmallPmd.WriteEdited();
            var places = new PmdPlaces();
            var model = PmdReader.Read(new MemoryStream(file), places);
            return kind == "old" ? file[..places.English] : PmdPatch.Write(file, new ModelDraft(EnglishNames.Of(model) with { Model = "had one" }, null));
        }

        return Builder(kind).Build();
    }

    private static PmxBuilder Builder(string kind)
    {
        var builder = new PmxBuilder(kind == "pmx" ? 2 : 2.1f, kind == "utf8")
        {
            Materials = { (b, w) => Material(b, w, 3), (b, w) => Material(b, w, ~1), (b, w) => Material(b, w, 3) },
            Bones = { Bone, Bone },
            Morphs =
            {
                (b, w) =>
                {
                    b.Text(w, "笑い");
                    b.Text(w, "smile");
                    w.Write((byte)3);
                    w.Write((byte)0);
                    w.Write(0);
                },
            },
            Frames = { (b, w) => Frame(b, w, "Root", true), (b, w) => Frame(b, w, "表情", true), (b, w) => Frame(b, w, "体", false) },
            RigidBodies = { (b, w) => Body(b, w, "頭", 0), (b, w) => Body(b, w, "髪", 1) },
            Joints =
            {
                (b, w) =>
                {
                    b.Text(w, "髪のジョイント");
                    b.Text(w, "joint");
                    w.Write((byte)0);
                    b.Index(w, 0);
                    b.Index(w, 1);
                    PmxBuilder.Floats(w, [.. Enumerable.Range(0, 24).Select(i => i * 0.1f)]);
                },
            },
        };
        return builder.Textured("体.png", "tex\\toon.bmp");

        static void Bone(PmxBuilder b, BinaryWriter w)
        {
            b.Text(w, "骨");
            b.Text(w, "bone");
            PmxBuilder.Floats(w, 1, 2, 3);
            b.Index(w, -1);
            w.Write(0);
            w.Write((ushort)2);
            PmxBuilder.Floats(w, 0, 1, 0);
        }

        static void Frame(PmxBuilder b, BinaryWriter w, string name, bool isSpecial)
        {
            b.Text(w, name);
            b.Text(w, isSpecial ? name : "");
            w.Write((byte)(isSpecial ? 1 : 0));
            w.Write(0);
        }

        static void Body(PmxBuilder b, BinaryWriter w, string name, int bone)
        {
            b.Text(w, name);
            b.Text(w, "body");
            b.Index(w, bone);
            w.Write((byte)1);
            w.Write((ushort)0xFFFE);
            w.Write((byte)2);
            PmxBuilder.Floats(w, [.. Enumerable.Range(1, 14).Select(i => i * 0.3f)]);
            w.Write((byte)1);
        }
    }
}
