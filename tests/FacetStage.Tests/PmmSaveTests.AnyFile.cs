using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using Tool = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>What can be opened can be saved, and is then the same: also what we would not make ourselves, or MMD would not.</summary>
public sealed partial class PmmSaveTests
{
    private static void StaysAsItIs(PmmDocument document, string what)
    {
        byte[] written;
        try
        {
            written = Written(document);
        }
        catch (WriteException error)
        {
            Assert.Fail($"{what}: {error.Message}");
            return;
        }

        var differences = PmmCompare.Differences(document, PmmFiles.Read(written, _ => null));
        Assert.True(differences.IsEmpty, $"{what}: {string.Join(", ", differences.Take(5))}");
    }

    /// <summary>Numbers that lead nowhere or to two things, and a first key before frame 0.</summary>
    [Fact]
    public void Pmm_BadReferences_AreWrittenAsTheyStand()
    {
        foreach (var (what, document) in BadReferences())
        {
            StaysAsItIs(document, string.Join(" ", what));
        }
    }

    /// <summary>A path of 256 bytes, or a name of 100, has no closing zero. MMD cannot make one, but another program can.</summary>
    [Fact]
    public void Pmm_FullField_StaysFull()
    {
        var file = Tool.Write(Full());
        foreach (var (start, size) in new[] { (@"C:\a\two.pmx", 256), (@"C:\a\hat.x", 256), (@"C:\a\song.wav", 256), ("hat.x", 100) })
        {
            var full = (byte[])file.Clone();
            var field = (byte[])[.. Tool.Bytes(start), 0];
            // The name of an accessory stands in the list and before its path.
            var count = 0;
            for (var at = 0; full.AsSpan(at).IndexOf(field) is >= 0 and var next; at += next + size)
            {
                if (size == 256 || full[at + next - 1] != '\\')
                {
                    full.AsSpan(at + next, size).Fill((byte)'x');
                    count++;
                }
            }

            Assert.Equal(size == 256 ? 1 : 2, count);
            Assert.Equal(full, Written(Read(full)));
        }
    }

    /// <summary>In the first old sample: the first model with some morphs.</summary>
    private static int Dancer(PmmDocument document) => Enumerable.Range(0, document.Models.Length).First(i => document.Models[i].Morphs.Length > 2);

    /// <summary>The old sample with a model file whose names were changed since.</summary>
    private static (PmmModel Old, ModelData Model, PmmModel Again, PmmDocument Document) WithNames(Action<ModelData> change)
    {
        ModelData? changed = null;
        string? file = null;
        ModelData? Find(string written)
        {
            if (changed is null && PmmFiles.Model(written)!.Morphs.Length > 2)
            {
                changed = ModelLoader.Load(new AssetLocator(PmmFiles.Recording, Path.Combine(PmmFiles.Recording, "UserFile", "x.pmm")).Find(written)!);
                file = written;
                change(changed);
            }

            return written == file ? changed : PmmFiles.Model(written);
        }

        var old = PmmFiles.Read(File.ReadAllBytes(PmmFiles.UserFile(Samples[0])), Find);
        StaysAsItIs(old, "old");
        return (old.Models[Dancer(old)], changed!, PmmFiles.Read(Written(old), Find).Models[Dancer(old)], old);
    }

    private static int[] Busy(PmmModel model) => [.. Enumerable.Range(0, model.Bones.Length).Where(i => model.Bones[i].Length > 3).Take(2)];

    /// <summary>Both names are empty in the project, as in one of MMD. Their keys belong to the first and to the second bone, as before.</summary>
    [Fact]
    public void Pmm_NamesOfTheModelNotInCp932_AreFoundAgain()
    {
        var sample = PmmFiles.ReadUserFile(Samples[0]);
        var source = sample.Models[Dancer(sample)];
        int[] busy = Busy(source);
        Assert.Equal(2, busy.Length);
        var (old, model, again, document) = WithNames(m => (m.Bones[busy[0]].Name, m.Bones[busy[1]].Name, m.Morphs[1].Name) = ("腕♥", "腕♣", "é한😀"));

        Assert.Equal(["", ""], busy.Select(i => again.BoneNames[i].Text));
        Assert.Equal("", again.MorphNames[1].Text);
        Assert.Empty(document.Warnings);
        Assert.Equal(Enumerable.Range(0, model.Bones.Length), NameMap.Find(again.BoneNames.Select(n => n.Text), model.Bones.Select(b => b.Name)));
        Assert.Equal(Enumerable.Range(0, model.Morphs.Length), NameMap.Find(again.MorphNames.Select(n => n.Text), model.Morphs.Select(b => b.Name)));

        // And in the picture: the same pose from both.
        Assert.NotEqual(old.Bones[busy[0]][2], old.Bones[busy[1]][2]);
        var warnings = new List<string>();
        var (before, after) = (new SceneModel(source.Data!), new SceneModel(model));
        foreach (var frame in old.Bones[busy[0]].Concat(old.Bones[busy[1]]).Select(k => k.Frame).Take(20))
        {
            new ModelMotion(source, source.Data!, _ => OutsideParent.None, warnings).Apply(frame, before);
            new ModelMotion(again, model, _ => OutsideParent.None, warnings).Apply(frame, after);
            Assert.Equal(before.Rotations.ToArray(), after.Rotations.ToArray());
        }

        Assert.Empty(warnings);
    }

    /// <summary>Whether a project has the letter as "?" (ours until stage 5) or as a similar one, as Windows writes it: its order stays.</summary>
    [Theory]
    [InlineData("caf?")]
    [InlineData("cafe")]
    public void NameMap_LetterThatShiftJisLacks_IsFound(string written) =>
        Assert.Equal([0, 1, 2], NameMap.Find([written, "cafe", "頭"], ["café", "cafe", "頭"]));

    [Fact]
    public void Pmm_LongNamesOfTheModel_AreCutAndFoundAgain()
    {
        var sample = PmmFiles.ReadUserFile(Samples[0]);
        var source = sample.Models[Dancer(sample)];
        int[] busy = Busy(source);
        var start = "a" + new string('あ', 126);    // 253 bytes
        var (old, model, again, document) = WithNames(m => (m.Bones[busy[0]].Name, m.Bones[busy[1]].Name) = (start + "いうえ", "b" + start + "い"));

        // 19 bytes: of the last letter of the second one, 82 A0, half is there.
        Assert.Equal([start[..10], Cp932Text.Of([.. Cp932.Encoding.GetBytes("b" + start[..9]), 0x82])], busy.Select(i => again.BoneNames[i]));
        Assert.Empty(document.Warnings);
        Assert.Equal(Enumerable.Range(0, model.Bones.Length), NameMap.Find(again.BoneNames.Select(n => n.Text), model.Bones.Select(b => b.Name)));
    }

    /// <summary>How many of the frames can be open is what the old project says, not what a newer model file has: as MMD does with 亞北ネル in two of the samples.</summary>
    [Fact]
    public void Pmm_ManyDisplayFrames_KeepTheKeys()
    {
        var usual = PmmFiles.ReadUserFile(Samples[0]);
        var (old, _, again, _) = WithNames(m => m.DisplayFrames = [.. Enumerable.Repeat(m.DisplayFrames[^1], 300)]);

        Assert.Equal(usual.Models[Dancer(usual)].Panel.OpenFrames, old.Panel.OpenFrames);
        Assert.Equal(old.Panel.OpenFrames, again.Panel.OpenFrames);
        Assert.Equal(old.Bones.Sum(b => b.Length), again.Bones.Sum(b => b.Length));
    }

    /// <summary>
    /// Real files with one field changed. The reader may refuse one, but what it reads can be written, and is the same when read again.
    /// Half of them are changed where a value is known to stand, the others anywhere.
    /// </summary>
    [Fact]
    public void Pmm_WhateverIsRead_CanBeWritten()
    {
        var random = new Random(20261227);
        int[] wild = [-1, 1, 2, 77, 255, 99999, int.MaxValue, int.MinValue, 0x7FC00000];
        var (tried, read) = (0, 0);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var files = SavedByMmd().Where(f => new FileInfo(f).Length < 400_000).Concat(Samples.Take(1).Select(PmmFiles.UserFile)).Select(f => (Name: Path.GetFileName(f), Data: File.ReadAllBytes(f))).ToArray();
        Assert.True(files.Length > 3);

        // A project with something in every part: a value stands where the bytes change when it does.
        var (name, data) = ("full", Tool.Write(Full()));
        var document = Read(data);
        var normal = Written(document);
        foreach (var (path, changed) in Variants(document).ToArray())
        {
            if (Record.Exception(() => Written((PmmDocument)changed)) is null && Written((PmmDocument)changed) is var other && other.Length == normal.Length)
            {
                var at = Enumerable.Range(0, normal.Length).First(i => normal[i] != other[i]);
                Try(name + path, data, at, BitConverter.GetBytes(wild[random.Next(wild.Length)]));
                Try(name + path, data, at, [(byte)random.Next(256)]);
            }
        }

        var known = tried;
        for (var i = 0; i < 1000; i++)
        {
            var (file, bytes) = files[random.Next(files.Length)];
            Try(file, bytes, random.Next(30, bytes.Length), random.Next(2) == 0 ? [(byte)random.Next(256)] : BitConverter.GetBytes(wild[random.Next(wild.Length)]));
        }

        Assert.True(known > 200 && read > 700, $"{known} {read} of {tried}");
        TestContext.Current.TestOutputHelper?.WriteLine($"{known} {read} of {tried} in {watch.Elapsed}");

        void Try(string what, byte[] file, int at, byte[] value)
        {
            var damaged = (byte[])file.Clone();
            value.AsSpan(0, Math.Min(value.Length, file.Length - at)).CopyTo(damaged.AsSpan(at));
            tried++;
            PmmDocument result;
            try
            {
                result = PmmFiles.Read(damaged);
            }
            catch (FormatException)
            {
                return;
            }

            read++;
            StaysAsItIs(result, $"{what} at {at}: {Convert.ToHexString(value)}");
        }
    }
}
