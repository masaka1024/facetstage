using System.Diagnostics;
using System.Numerics;
using System.Text;
using FacetStage.Formats;
using FacetStage.Motions;
using PmmWriter = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>VMD, and the small files VAC and WAV.</summary>
public sealed class VmdTests
{
    private static byte[] Field(string text, int size)
    {
        var bytes = new byte[size];
        var all = PmmWriter.Bytes(text);
        all.AsSpan(0, Math.Min(size, all.Length)).CopyTo(bytes);
        return bytes;
    }

    private static VmdData Read(byte[] file) => VmdReader.Read(new MemoryStream(file));

    private static byte[] BoneKeyBytes(string name, int frame, float x)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(Field(name, 15));
        w.Write(frame);
        foreach (var value in new[] { x, 0, 0, 0, 0, 0, 1 })
        {
            w.Write(value);
        }

        w.Write(new byte[64]);
        return stream.ToArray();
    }

    /// <summary>"Vocaloid Motion Data file" has ten bytes for the model, and nothing need follow the bones.</summary>
    [Fact]
    public void Vmd_OldAndNew()
    {
        byte[] old = [.. Field("Vocaloid Motion Data file", 30), .. Field("初音ミク", 10), .. BitConverter.GetBytes(1), .. BoneKeyBytes("頭", 7, 1.5f)];
        foreach (var file in new[] { old, [.. old, .. new byte[4]] })
        {
            var motion = Read(file);
            Assert.Empty(motion.Warnings);
            Assert.Equal("初音ミク", motion.ModelName);
            var track = Assert.Single(motion.Bones);
            Assert.Equal(("頭", 7, 1.5f), (track.Name.Text, track.Keys[0].Frame, track.Keys[0].Move.X));
            Assert.Empty(motion.Camera);
        }

        // A new one, written from the same project as a PMM: both must say the same.
        var pmm = PmmFiles.Read(File.ReadAllBytes(TestPaths.Require("check:動き/move_basic.pmm"))).Models[0];
        var vmd = Read(File.ReadAllBytes(TestPaths.Require("check:動き/move_basic.vmd")));
        Assert.Empty(vmd.Warnings);
        Assert.Equal(pmm.Name, vmd.ModelName);
        Assert.True(vmd.Bones.Length >= 8 && vmd.Morphs.Length >= 3);
        foreach (var track in vmd.Bones)
        {
            var bone = Assert.Single(Enumerable.Range(0, pmm.BoneNames.Length), i => track.Name.Matches(pmm.BoneNames[i]));
            foreach (var key in track.Keys)
            {
                var same = Assert.Single(pmm.Bones[bone], k => k.Frame == key.Frame);
                Assert.Equal((same.Move, same.Turn, same.IsPhysicsOff), (key.Move, key.Turn, key.IsPhysicsOff));
                Assert.All(Enum.GetValues<BoneCurve>(), c => Assert.Equal(KeyCurves.Of(same, c), KeyCurves.Of(key, c)));
            }
        }

        Assert.Contains(vmd.Display, k => !k.IsVisible);
        Assert.Contains(vmd.Display, k => k.Ik.Any(ik => !ik.IsOn && ik.Bone.Matches("左足ＩＫ")));
    }

    [Fact]
    public void Vmd_Camera_IsThatOfThePmm()
    {
        var pmm = PmmFiles.Read(File.ReadAllBytes(TestPaths.Require("check:動き/camera.pmm")));
        var vmd = Read(File.ReadAllBytes(TestPaths.Require("check:動き/camera_カメラ.vmd")));

        Assert.Equal("カメラ・照明", vmd.ModelName);
        Assert.True(vmd.Camera.Length > 10 && vmd.Light.Length > 1);
        foreach (var key in vmd.Camera)
        {
            var same = Assert.Single(pmm.Camera, k => k.Frame == key.Frame);
            Assert.Equal((same.Distance, same.Position, same.Angle, same.ViewAngle, same.IsPerspectiveOff), (key.Distance, key.Position, key.Angle, key.ViewAngle, key.IsPerspectiveOff));
            Assert.All(Enum.GetValues<CameraCurve>(), c => Assert.Equal(KeyCurves.Of(same, c), KeyCurves.Of(key, c)));
        }

        Assert.All(vmd.Light, key => Assert.Contains(pmm.Light, k => (k.Frame, k.Color, k.Direction) == (key.Frame, key.Color, key.Direction)));
    }

    [Fact]
    public void Vmd_FilesOfMmd_AreReadToTheEnd()
    {
        foreach (var name in new[] { "camera_b", "camera_near", "pointlight" })
        {
            var motion = Read(File.ReadAllBytes(TestPaths.Require($"check:{name}.vmd")));
            Assert.Empty(motion.Warnings);
            Assert.Equal(1, motion.Camera.Length + motion.Bones.Length);
        }
    }

    [Fact]
    public void Vmd_NamesCutAt15Bytes()
    {
        const string longName = "左スカート前の飾り１", other = "左スカート前の別物";    // 20 bytes; the first 15 end inside 飾 or 別
        var file = new List<byte>([.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(3)]);
        file.AddRange(BoneKeyBytes(longName, 5, 1));
        file.AddRange(BoneKeyBytes("頭", 9, 1));
        file.AddRange(BoneKeyBytes(longName, 2, 2));

        var motion = Read([.. file]);

        Assert.Equal(2, motion.Bones.Length);
        var track = motion.Bones[0];
        Assert.Equal([2, 5], track.Keys.Select(k => k.Frame));
        Assert.Equal("左スカート前の", track.Name.Text);    // half a character is not shown
        Assert.Equal(15, track.Name.Key.Length);
        Assert.True(track.Name.Matches(longName));
        Assert.False(track.Name.Matches(other));
        Assert.False(track.Name.Matches("左スカート前の"));
        Assert.Equal(track.Name.Key, VmdName.KeyOf(longName, VmdName.TrackSize));
    }

    [Fact]
    public void Vmd_SameFrameTwice_TheLastWins()
    {
        byte[] file = [.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(3),
            .. BoneKeyBytes("頭", 5, 1), .. BoneKeyBytes("頭", 5, 2), .. BoneKeyBytes("頭", -3, 2)];

        var motion = Read(file);

        Assert.Equal(2, Assert.Single(Assert.Single(motion.Bones).Keys).Move.X);
        Assert.Contains("1 個", Assert.Single(motion.Warnings));
    }

    [Fact]
    public void Vmd_DamagedFiles_End()
    {
        foreach (var name in new[] { "move_basic", "camera_カメラ" })
        {
            var original = File.ReadAllBytes(TestPaths.Require($"check:動き/{name}.vmd"));
            for (var length = 0; length < original.Length; length += 13)
            {
                ReadsOrRefuses(original[..length]);
            }

            for (var at = 0; at < original.Length - 4; at += 3)
            {
                var file = (byte[])original.Clone();
                PmmFiles.Put(file, at, int.MaxValue);
                ReadsOrRefuses(file);
            }
        }

        Assert.Throws<FormatException>(() => Read("Polygon Movie maker 0002                 "u8.ToArray()));

        static void ReadsOrRefuses(byte[] file)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            try
            {
                Read(file);
            }
            catch (FormatException)
            {
            }

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1_000_000 + (40L * file.Length));
        }
    }

    [Fact]
    public void Vac_BundledFiles()
    {
        VacData Open(string name) => VacReader.Read(new MemoryStream(File.ReadAllBytes(TestPaths.Require($"mmd:UserFile/Accessory/{name}.vac"))));

        Assert.Equal(new VacData("ネギ(右手)", "negi.x", 1, new Vector3(-0.5f, -1, 0), Vector3.Zero, "右手首"), Open("ネギ(右手)"));
        Assert.Equal(new VacData("ネギ(左手)", "negi.x", 1, new Vector3(0.5f, -1, 0), new Vector3(0, 0, 3.14f), "左手首"), Open("ネギ(左手)"));
        Assert.Equal(new VacData("ネル用携帯", "keitai.x", 1, new Vector3(0.6f, -1.9f, -0.3f), Vector3.Zero, "左足"), Open("ネル用携帯"));
    }

    [Theory]
    [InlineData("名前\nx.x")]
    [InlineData("名前\r\nx.x\r\nabc\r\n1,2\r\nNaN,1e99,\r\n")]
    public void Vac_MissingOrOddLines_TakeStartValues(string text) =>
        Assert.Equal(new VacData("名前", "x.x", 1, Vector3.Zero, Vector3.Zero, ""), VacReader.Read(new MemoryStream(PmmWriter.Bytes(text))));

    [Fact]
    public void Vac_WithoutFileName_IsRefused()
    {
        Assert.Throws<FormatException>(() => VacReader.Read(new MemoryStream(PmmWriter.Bytes("名前\r\n\r\n1.0"))));
        Assert.Throws<FormatException>(() => VacReader.Read(new MemoryStream(new byte[5_000_000])));
    }

    private static byte[] Wav(int tag, int channels, int rate, int bits, byte[] samples, int? dataSize = null, int? subtype = null, bool junk = false)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(0);    // many programs write a wrong size here
        w.Write("WAVE"u8);
        if (junk)
        {
            w.Write("LIST"u8);
            w.Write(3);
            w.Write(new byte[4]);    // an odd size is followed by a zero
        }

        w.Write("fmt "u8);
        w.Write(subtype is null ? 16 : 40);
        w.Write((short)tag);
        w.Write((short)channels);
        w.Write(rate);
        w.Write(rate * channels * bits / 8);
        w.Write((short)(channels * bits / 8));
        w.Write((short)bits);
        if (subtype is { } sub)
        {
            w.Write((short)22);
            w.Write((short)bits);
            w.Write(3);
            w.Write((short)sub);
            w.Write([0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71]);
        }

        w.Write("data"u8);
        w.Write(dataSize ?? samples.Length);
        w.Write(samples);
        return stream.ToArray();
    }

    private static WavData ReadWav(byte[] file) => WavReader.Read(new MemoryStream(file));

    [Theory]
    [InlineData(1, 8, null, false)]
    [InlineData(1, 16, null, false)]
    [InlineData(1, 24, null, false)]
    [InlineData(1, 32, null, false)]
    [InlineData(3, 32, null, true)]
    [InlineData(0xFFFE, 24, 1, false)]
    [InlineData(0xFFFE, 32, 3, true)]
    public void Wav_Kinds(int tag, int bits, int? subtype, bool isFloat)
    {
        var samples = Enumerable.Range(0, bits / 8 * 2 * 50).Select(i => (byte)i).ToArray();

        var sound = ReadWav(Wav(tag, 2, 100, bits, samples, subtype: subtype, junk: true));

        Assert.Equal((2, 100, bits, isFloat, 0.5), (sound.Channels, sound.SampleRate, sound.BitsPerSample, sound.IsFloat, sound.Seconds));
        Assert.Equal(samples, sound.Samples);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    [InlineData(1000)]
    public void Wav_WrongSize_TakesWholeSamplesThatAreThere(int size) =>
        Assert.Equal(8, ReadWav(Wav(1, 2, 44100, 16, new byte[11], size)).Samples.Length);

    [Theory]
    [InlineData(2, 2, 44100, 4)]      // ADPCM
    [InlineData(0x55, 2, 44100, 16)]  // MP3
    [InlineData(1, 0, 44100, 16)]
    [InlineData(1, 2, 0, 16)]
    [InlineData(1, 2, -5, 16)]
    [InlineData(1, 2, 44100, 12)]
    [InlineData(3, 2, 44100, 64)]
    public void Wav_OtherKinds_AreRefused(int tag, int channels, int rate, int bits) =>
        Assert.Throws<FormatException>(() => ReadWav(Wav(tag, channels, rate, bits, new byte[64])));

    [Fact]
    public void Wav_DamagedFiles_AreRefused()
    {
        var file = Wav(1, 2, 44100, 16, new byte[8]);
        for (var length = 0; length < file.Length - 8; length++)
        {
            Assert.Throws<FormatException>(() => ReadWav(file[..length]));
        }

        Assert.Throws<FormatException>(() => ReadWav(Encoding.ASCII.GetBytes(new string('x', 100))));
    }

    [Fact]
    public void Vmd_TwoBonesWithTheSameCutName_TheFirstIsMeant()
    {
        string[] bones = ["頭", "左スカート前の飾り１", "左スカート前の飾り２", "頭"];
        var motion = Read([.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(3),
            .. BoneKeyBytes("左スカート前の飾り２", 5, 1), .. BoneKeyBytes("頭", 5, 1), .. BoneKeyBytes("足", 5, 1)]);

        var index = new VmdNameIndex(bones, VmdName.TrackSize);

        Assert.Equal([1, 0, -1], motion.Bones.Select(t => index.Find(t.Name)));
        // The field for IK has room for the whole name.
        var ik = VmdName.Of(PmmWriter.Bytes("左スカート前の飾り２"), VmdName.IkSize);
        Assert.Equal(2, new VmdNameIndex(bones, VmdName.IkSize).Find(ik));
        Assert.Throws<ArgumentException>(() => index.Find(ik));    // the two sizes must not be mixed
    }

    [Fact]
    public void Vmd_DefectInALateSection_KeepsWhatWasRead()
    {
        byte[] head = [.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(1), .. BoneKeyBytes("頭", 5, 1)];
        byte[] morph = [.. BitConverter.GetBytes(1), .. Field("笑い", 15), .. BitConverter.GetBytes(3), .. BitConverter.GetBytes(0.5f)];
        byte[] none = new byte[4], wrong = BitConverter.GetBytes(1000), negative = BitConverter.GetBytes(-1);
        byte[] shown = [.. BitConverter.GetBytes(7), 1, .. none], broken = [.. BitConverter.GetBytes(8), 1, .. wrong];
        foreach (var (rest, morphs, displays) in new (byte[], int, int)[]
        {
            ([1], 0, 0),
            ([1, 2, 3], 0, 0),
            ([.. morph, 1, 2, 3], 1, 0),
            ([.. morph, .. negative, .. none], 1, 0),
            ([.. morph, .. none, .. wrong, .. none], 1, 0),
            // The second of two keys of display and IK is broken inside, so the first is not trusted either.
            ([.. morph, .. none, .. none, .. none, .. BitConverter.GetBytes(2), .. shown, .. broken], 1, 0),
        })
        {
            var motion = Read([.. head, .. rest]);

            Assert.Equal((1, morphs, displays), (motion.Bones.Length, motion.Morphs.Length, motion.Display.Length));
            Assert.Contains("読めません", Assert.Single(motion.Warnings));
        }

        byte[] old = [.. Field("Vocaloid Motion Data file", 30), .. Field("人形", 10), .. head[50..], .. none, 9];
        Assert.Single(Assert.Single(Read(old).Bones).Keys);

        // Here the morphs themselves are damaged.
        Assert.Throws<FormatException>(() => Read([.. head, .. wrong, 1, 2, 3, 4, 5]));

        // With nothing read there is no motion to keep.
        Assert.Throws<FormatException>(() => Read([.. head[..50], .. wrong]));
        Assert.Throws<FormatException>(() => Read([.. head[..50], .. none, .. none, .. wrong, 1, 2, 3]));
    }

    /// <summary>Recorders that were interrupted leave 0.</summary>
    [Fact]
    public void Wav_SizeZero_TakesTheRestOfTheFile()
    {
        var samples = Enumerable.Range(0, 40).Select(i => (byte)(i * 7)).ToArray();
        Assert.Equal(samples, ReadWav(Wav(1, 2, 44100, 16, samples, dataSize: 0)).Samples);
        Assert.Equal(40, ReadWav(Wav(1, 2, 44100, 16, new byte[41], dataSize: 0)).Samples.Length);
        Assert.Equal(8, ReadWav(Wav(1, 2, 44100, 16, new byte[8], dataSize: 0)).Samples.Length);
    }

    [Fact]
    public void Wav_ReallyEmpty_DoesNotPlayWhatFollows()
    {
        byte[] list = [.. "LIST"u8, 4, 0, 0, 0, .. "INFO"u8, .. "id3 "u8, 3, 0, 0, 0, 1, 2, 3, 0];
        Assert.Empty(ReadWav(Wav(1, 2, 44100, 16, list, dataSize: 0)).Samples);
        Assert.Empty(ReadWav(Wav(1, 2, 44100, 16, list[..^1], dataSize: 0)).Samples);
        Assert.Empty(ReadWav(Wav(1, 2, 44100, 16, [], dataSize: 0)).Samples);
    }

    /// <summary>A motion with keys of all kinds, and where the count of each kind stands. Zeros are frequent, as in real motions.</summary>
    private static (byte[] File, int[] Counts) FullMotion(Random random)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        var counts = new List<int>();
        void Values(int count, float size)
        {
            for (var i = 0; i < count; i++)
            {
                w.Write(random.Next(3) switch { 0 => 0f, 1 => random.Next(-4, 5) * size / 4, _ => ((random.NextSingle() * 2) - 1) * size });
            }
        }

        void Colours()
        {
            for (var i = 0; i < 3; i++)
            {
                w.Write(random.Next(3) == 0 ? 0f : random.NextSingle());
            }
        }

        void Curves(int count)
        {
            for (var i = 0; i < count; i++)
            {
                w.Write((byte)(random.Next(4) == 0 ? 0 : random.Next(128)));
            }
        }

        void Section(Action body)
        {
            counts.Add((int)stream.Position);
            var count = random.Next(1, 7);
            w.Write(count);
            var frame = random.Next(3);
            for (var i = 0; i < count; i++, frame += random.Next(1, 200))
            {
                _frame = frame;
                body();
            }
        }

        string[] names = ["頭", "センター", "左足ＩＫ", "A", "bone01", "右スカート前の飾り"];
        w.Write(Field("Vocaloid Motion Data 0002", 30));
        w.Write(Field("人形", 20));
        Section(() => { w.Write(Field(names[random.Next(6)], 15)); w.Write(_frame); Values(3, 20); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); Curves(64); });
        Section(() => { w.Write(Field(names[random.Next(6)], 15)); w.Write(_frame); w.Write(random.Next(3) / 2f); });
        Section(() => { w.Write(_frame); Values(1, 60); Values(3, 20); Values(3, 3); Curves(24); w.Write(random.Next(1, 126)); w.Write((byte)random.Next(2)); });
        Section(() => { w.Write(_frame); Colours(); Values(3, 1); });
        Section(() => { w.Write(_frame); w.Write((byte)random.Next(3)); w.Write(0.1f - (random.Next(0, 9999) * 0.00001f)); });
        Section(() =>
        {
            w.Write(_frame);
            w.Write((byte)random.Next(2));
            var bones = random.Next(4);
            w.Write(bones);
            for (var i = 0; i < bones; i++)
            {
                w.Write(Field(names[random.Next(6)], 20));
                w.Write((byte)random.Next(2));
            }
        });
        return (stream.ToArray(), [.. counts]);
    }

    private static int _frame;

    /// <summary>All keys as text with everything in them.</summary>
    private static string[] AllKeys(VmdData motion)
    {
        static string Bytes(IEnumerable<byte> bytes) => Convert.ToHexString([.. bytes]);
        return
        [
            .. motion.Bones.SelectMany(t => t.Keys.Select(k => $"bone {t.Name} {k.Frame} {k.Move} {k.Turn} {Bytes(k.Interpolation)}")),
            .. motion.Morphs.SelectMany(t => t.Keys.Select(k => $"morph {t.Name} {k}")),
            .. motion.Camera.Select(k => $"camera {k.Frame} {k.Distance} {k.Position} {k.Angle} {Bytes(k.Interpolation)} {k.ViewAngle} {k.IsPerspectiveOff}"),
            .. motion.Light.Select(k => $"{k}"),
            .. motion.SelfShadow.Select(k => $"{k}"),
            .. motion.Display.Select(k => $"display {k.Frame} {k.IsVisible} {string.Join(',', k.Ik)}"),
        ];
    }

    private static bool EndsExactly(byte[] file)
    {
        var at = 50L;
        bool Count(out int count)
        {
            var fits = at + 4 <= file.Length;
            count = fits ? BitConverter.ToInt32(file, (int)at) : 0;
            at += 4;
            return fits && count >= 0;
        }

        foreach (var size in new[] { 111, 23, 61, 28, 9 })
        {
            if (at == file.Length)
            {
                return true;
            }

            if (!Count(out var keys))
            {
                return false;
            }

            at += (long)keys * size;
        }

        if (at == file.Length)
        {
            return true;
        }

        if (!Count(out var displays))
        {
            return false;
        }

        for (var i = 0; i < displays; i++)
        {
            at += 5;
            if (!Count(out var bones))
            {
                return false;
            }

            at += bones * 21L;
        }

        return at == file.Length;
    }

    /// <summary>After a wrong count everything is read from the wrong place. Keys may be lost then, but none may be made up.</summary>
    [Fact]
    public void Vmd_WrongCount_NeverMakesUpKeys()
    {
        var problems = new List<string>();
        var (kept, refused, exact) = (0, 0, 0);
        for (var seed = 0; seed < 300; seed++)
        {
            var (original, counts) = FullMotion(new Random(seed));
            var all = AllKeys(Read(original)).ToHashSet();
            for (var section = 0; section < 6; section++)
            {
                var right = BitConverter.ToInt32(original, counts[section]);
                foreach (var count in Enumerable.Range(0, right + 6).Append(right + 50).Where(c => c != right))
                {
                    var file = (byte[])original.Clone();
                    PmmFiles.Put(file, counts[section], count);
                    if (EndsExactly(file))
                    {
                        // By chance. Nothing distinguishes it from a good file, so it is not judged.
                        exact++;
                        continue;
                    }

                    try
                    {
                        var motion = Read(file);
                        kept++;
                        var made = AllKeys(motion).Where(k => !all.Contains(k)).ToArray();
                        if (made.Length > 0 || motion.Warnings.IsEmpty)
                        {
                            problems.Add($"seed {seed}, section {section}, {right} -> {count}: {made.Length} wrong, {made.FirstOrDefault()}");
                        }
                    }
                    catch (FormatException)
                    {
                        refused++;
                        Assert.True(section < 2, $"seed {seed}, section {section}, {right} -> {count}: refused although bones and morphs are whole");
                    }
                }
            }
        }

        Assert.True(problems.Count == 0, $"{problems.Count} of {kept} (refused {refused}, exact {exact}):\n{string.Join('\n', problems.Take(12))}");
        Assert.True(exact * 100 < kept, $"{exact} of {kept}");
    }

    [Fact]
    public void Vmd_WrongCountInOurFiles_NeverMakesUpKeys()
    {
        foreach (var (name, sizes) in new[] { ("camera_カメラ", new[] { 111, 23, 61, 28, 9 }), ("move_basic", new[] { 111, 23, 61, 28, 9 }) })
        {
            var original = File.ReadAllBytes(TestPaths.Require($"check:動き/{name}.vmd"));
            var all = AllKeys(Read(original)).ToHashSet();
            var at = 50;
            for (var section = 0; section < 6; section++)
            {
                var right = BitConverter.ToInt32(original, at);
                foreach (var count in new[] { 0, 1, right - 1, right + 1, right + 2, 2 * right }.Where(c => c >= 0 && c != right))
                {
                    var file = (byte[])original.Clone();
                    PmmFiles.Put(file, at, count);
                    try
                    {
                        var made = AllKeys(Read(file)).Where(k => !all.Contains(k)).ToArray();
                        Assert.True(made.Length == 0, $"{name}, section {section}, {right} -> {count}: {made.Length} wrong, {made.FirstOrDefault()}");
                    }
                    catch (FormatException)
                    {
                    }
                }

                at += 4 + (section < 5 ? right * sizes[section] : 0);
            }
        }
    }

    /// <summary>What is whole stays: a file cut in one kind of keys keeps the kinds before it, and the message names the rest.</summary>
    [Fact]
    public void Vmd_CutInALateSection_KeepsTheKindsBefore()
    {
        for (var seed = 0; seed < 50; seed++)
        {
            var (original, counts) = FullMotion(new Random(seed));
            var whole = Read(original);
            var cut = Read(original[..(counts[4] - 1)]);    // in the last light key

            Assert.Equal(AllKeys(whole with { Light = [], SelfShadow = [], Display = [] }), AllKeys(cut));
            var warning = Assert.Single(cut.Warnings);
            Assert.True(warning.Contains("照明") && warning.Contains("表示とIK") && !warning.Contains("カメラ"), warning);
        }
    }

    /// <summary>Values that look wrong are nobody's business while the file ends where it should.</summary>
    [Fact]
    public void Vmd_ExactFile_IsNotJudged()
    {
        byte[] light = [.. BitConverter.GetBytes(1), .. BitConverter.GetBytes(5_000_000), .. Enumerable.Repeat(BitConverter.GetBytes(1e20f), 6).SelectMany(b => b)];
        byte[] file = [.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. new byte[12], .. light, .. new byte[8]];

        var motion = Read(file);

        Assert.Empty(motion.Warnings);
        Assert.Equal(1e20f, Assert.Single(motion.Light).Color.X);

        // With something behind it, it is.
        byte[] head = [.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(1), .. BoneKeyBytes("頭", 5, 1), .. new byte[8]];
        Assert.Empty(Read([.. head, .. light, .. new byte[8], 9, 9, 9, 9, 9]).Light);
    }

    /// <summary>
    /// Seen in real files: rotations with tiny parts (5e-33), curve tables with rubbish at the end of the shifted copies, and one
    /// program that writes display and IK where the camera belongs.
    /// </summary>
    [Fact]
    public void Vmd_OddButGoodBones_AreKeptWhenSomethingLateIsWrong()
    {
        var bone = BoneKeyBytes("頭", 5, 1);
        BitConverter.GetBytes(1e-40f).CopyTo(bone, 15 + 4 + 12);
        bone[47 + 31] = bone[47 + 63] = 0xAB;
        byte[] ik = [.. Enumerable.Repeat((byte)0xFD, 10), 0, .. Field("左足ＩＫ", 20), 1];
        byte[] file = [.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(1), .. bone, .. new byte[4],
            .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0), 1, .. BitConverter.GetBytes(4), .. ik, .. ik, .. ik];

        var motion = Read(file);

        Assert.Single(Assert.Single(motion.Bones).Keys);
        Assert.Empty(motion.Camera);
        Assert.Contains("カメラ、照明、セルフシャドウ、表示とIKのキーは使いません", Assert.Single(motion.Warnings));
    }

    private static byte[] DisplayKey(int frame, bool isShown, params (string Name, bool IsOn)[] ik) =>
        [.. BitConverter.GetBytes(frame), (byte)(isShown ? 1 : 0), .. BitConverter.GetBytes(ik.Length), .. ik.SelectMany(i => (byte[])[.. Field(i.Name, 20), (byte)(i.IsOn ? 1 : 0)])];

    /// <summary>Good motions have them in any order, so the order says nothing about damage: here the file has something behind the keys.</summary>
    [Fact]
    public void Vmd_DisplayKeysInAnyOrder_AreKept()
    {
        byte[] file = [.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(1), .. BoneKeyBytes("頭", 5, 1), .. new byte[16],
            .. BitConverter.GetBytes(3), .. DisplayKey(30, false, ("左足ＩＫ", false)), .. DisplayKey(0, true, ("左足ＩＫ", true)), .. DisplayKey(10, true)];
        foreach (var behind in new byte[][] { [], [1, 2, 3, 4, 5] })
        {
            var motion = Read([.. file, .. behind]);

            Assert.Equal([(0, true), (10, true), (30, false)], motion.Display.Select(k => (k.Frame, k.IsVisible)));
            Assert.Equal(behind.Length > 0 ? 1 : 0, motion.Warnings.Length);
        }
    }

    /// <summary>As in nine real files: display and IK come right after the morphs, and the empty camera, light and self shadow after them.</summary>
    private static byte[] Displaced(byte[][] keys, int zeros = 12) =>
        [.. Field("Vocaloid Motion Data 0002", 30), .. Field("人形", 20), .. BitConverter.GetBytes(1), .. BoneKeyBytes("頭", 5, 1),
            .. BitConverter.GetBytes(1), .. Field("笑い", 15), .. BitConverter.GetBytes(3), .. BitConverter.GetBytes(0.5f),
            .. BitConverter.GetBytes(keys.Length), .. keys.SelectMany(k => k), .. new byte[zeros]];

    [Fact]
    public void Vmd_DisplayInThePlaceOfTheCamera_IsRead()
    {
        var file = Displaced([DisplayKey(0, true, ("右足ＩＫ", false), ("右ひじＩＫ", true)), DisplayKey(9, false, ("右足ＩＫ", true))]);

        var motion = Read(file);

        Assert.Equal((1, 1, 0, 0, 0), (motion.Bones.Length, motion.Morphs.Length, motion.Camera.Length, motion.Light.Length, motion.SelfShadow.Length));
        Assert.Equal([(0, true), (9, false)], motion.Display.Select(k => (k.Frame, k.IsVisible)));
        Assert.Equal([("右足ＩＫ", false), ("右ひじＩＫ", true)], motion.Display[0].Ik.Select(i => (i.Bone.Text, i.IsOn)));
        Assert.Contains("表示とIK", Assert.Single(motion.Warnings));
    }

    /// <summary>With any doubt only the bones and morphs are used, as for every other damaged file.</summary>
    [Fact]
    public void Vmd_DisplayInThePlaceOfTheCamera_NeedsEverythingToFit()
    {
        var key = DisplayKey(0, true, ("右足ＩＫ", false));
        byte[] oddFlag = [.. key[..^1], 7], oddShown = [.. key[..4], 3, .. key[5..]], noName = [.. key[..9], .. new byte[20], 0];
        foreach (var file in new[]
        {
            Displaced([oddFlag]), Displaced([oddShown]), Displaced([noName]), Displaced([key], 11), Displaced([key], 13), Displaced([key], 0),
            Displaced([DisplayKey(-1, true, ("右足ＩＫ", false))]), Displaced([DisplayKey(0, true)]), [.. Displaced([key])[..^1], 1],
        })
        {
            var motion = Read(file);
            Assert.Equal((1, 1, 0), (motion.Bones.Length, motion.Morphs.Length, motion.Display.Length));
            Assert.Contains("カメラ", Assert.Single(motion.Warnings));
        }
    }
}
