using System.Text;
using FacetStage.Formats;
using Tool = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>The writer of MME's list of effects.</summary>
public sealed class EmmSaveTests
{
    private static EmmData Read(byte[] file) => EmmReader.Read(new MemoryStream(file));

    private static byte[] Written(EmmData data)
    {
        var stream = new MemoryStream();
        EmmWriter.Write(stream, data);
        return stream.ToArray();
    }

    /// <summary>Those that MME wrote, beside the projects that MMD saved, and those of our tool, which writes like MME.</summary>
    [Fact]
    public void Emm_ReadAndWritten_IsTheSame()
    {
        string[] files =
        [
            .. Directory.GetFiles(Path.Combine(PmmFiles.Recording, "UserFile"), "*.emm"),
            .. Directory.GetFiles(Path.Combine(PmmFiles.Recording, "..", "PMM調べ"), "*.emm"),
            .. Directory.GetFiles(TestPaths.Require("check:動き"), "*.emm"),
            .. Directory.GetFiles(TestPaths.Require("check:作品"), "*.emm"),
        ];
        Assert.SkipUnless(files.Length >= 22, $"EMMが {files.Length} 個しかありません。");
        foreach (var file in files)
        {
            var original = File.ReadAllBytes(file);
            var emm = Read(original);
            Assert.Empty(emm.Unknown);
            Assert.True(original.AsSpan().SequenceEqual(Written(emm)), file);
        }
    }

    [Fact]
    public void Emm_UnknownLines_Stay()
    {
        const string text = """
            ; made by hand
            [Info]
            Version = 3
            Author = me

            [Object]
            Pmd1 = a=b.pmx
            Foo2 = x

            [Effect]
            Default = none
            Default.show = true
            Pmd1 = x.fx
            Pmd1.show = false
            Pmd1[2] = none
            Pmd1[2].show = true
            Pmd9 = unnamed.fx
            no equals sign

            [Effect@Map]
            Owner = Pmd1
            Pmd1.size = 3

            [Other]
            a = b
            plain

            [Empty]


            """;
        var file = Tool.Bytes(text.ReplaceLineEndings("\r\n"));

        var emm = Read(file);

        Assert.Equal(new EmmUnknown("Effect", "Pmd9 = unnamed.fx"), emm.Unknown.Single(u => u.Line.StartsWith("Pmd9", StringComparison.Ordinal)));
        Assert.Equal(file, Written(emm));

        // The same section twice, and lines before the first.
        var mixed = Read(Tool.Bytes("lost\n[Other]\na = 1\n[Object]\nPmd1 = a.pmx\n[other]\nb = 2"));
        Assert.Equal("lost\r\n[Object]\r\nPmd1 = a.pmx\r\n\r\n[Effect]\r\n\r\n[Other]\r\na = 1\r\nb = 2\r\n\r\n", Cp932.Encoding.GetString(Written(mixed)));
    }

    [Theory]
    [InlineData("♥.fx")]
    [InlineData("a.fx\r\n[Other]")]
    public void Emm_NotWritable_Throws(string file)
    {
        var emm = Read(Tool.Bytes("[Object]\nPmd1 = a.pmx\n[Effect]\nPmd1 = a.fx"));
        var bad = emm with { Tabs = [emm.Tabs[0] with { Entries = [new EmmEntry("Pmd1", null, EmmEffect.File, file, null)] }] };
        var stream = new MemoryStream();

        Assert.Contains(file, Assert.Throws<WriteException>(() => EmmWriter.Write(stream, bad)).Message);

        Assert.Equal(0, stream.Length);
    }

    /// <summary>All that a list says, without the lines that mean nothing and the warnings about them.</summary>
    private static string Meaning(EmmData emm) => System.Text.Json.JsonSerializer.Serialize(new { emm.Version, emm.Objects, emm.Tabs });

    private static EmmData Again(string text)
    {
        var emm = Read(Tool.Bytes(text));
        var again = Read(Written(emm));
        Assert.Equal(Meaning(emm), Meaning(again));
        // Those of one section come together, whose name can be written in several ways.
        static string[] Unknown(EmmData emm) => [.. emm.Unknown.Where(u => u.Line.Length > 0).Select(u => u.Section.ToUpperInvariant() + ": " + u.Line).OrderBy(u => u, StringComparer.Ordinal)];
        Assert.Equal(Unknown(emm), Unknown(again));
        return emm;
    }

    /// <summary>Any bytes at all in the places where a hand writes: the known lines keep their meaning, and each line keeps its bytes.</summary>
    [Fact]
    public void Emm_AnyBytes_Stay()
    {
        var random = new Random(8);
        byte[] often = [0x20, (byte)'=', (byte)'[', (byte)']', (byte)';', 0x5C, 0x81, 0x40, 0x87, 0x90, 0xE3, 0x80, 0xA0, 0xFD, 0x85, 0x0C];
        for (var i = 0; i < 3000; i++)
        {
            byte[] Any() => [.. Enumerable.Range(0, random.Next(1, 7)).Select(_ => random.Next(2) == 0 ? often[random.Next(often.Length)] : (byte)random.Next(0x0E, 0x100))];
            byte[][] lines =
            [
                [.. "; "u8, .. Any()], [.. "[Object]"u8], [.. "Pmd1 = "u8, .. Any(), (byte)'x'], [.. "Pmd2= b.pmx"u8], [.. "[Effect]"u8], [.. "Pmd1 =  a"u8, .. Any()], [.. "  ;"u8, .. Any()],
                [.. "Pmd2[1] = "u8, .. Any(), .. ".fx"u8], [.. "Pmd2.show=False"u8], [.. "[Mine"u8, .. Any(), (byte)']'], [.. "a"u8, .. Any()], [.. "[Effect@Map"u8, .. Any(), (byte)']'], [.. "Pmd1[3] = c.fx"u8],
            ];
            var file = lines.SelectMany(l => l.Append((byte)'\n')).ToArray();
            var emm = Read(file);
            var written = Written(emm);
            Assert.Equal(Meaning(emm), Meaning(Read(written)));
            Assert.True(FacetStage.Edit.EffectNumbers.AreSame(emm, Read(written)));
            static string[] Lines(byte[] bytes) => [.. Encoding.Latin1.GetString(bytes).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).Order(StringComparer.Ordinal)];
            Assert.Equal(Lines(file), Lines(written));
        }
    }

    /// <summary>An offscreen target may be called as the main tab is called in the program.</summary>
    [Theory]
    [InlineData("Main")]
    [InlineData("main")]
    public void Emm_OffscreenTargetNamedMain_StaysItsOwn(string name)
    {
        var emm = Again($"[Object]\nPmd1 = a.pmx\n[Effect@{name}]\nOwner = Pmd1\nDefault = none\nPmd1 = off.fx\n[Effect]\nPmd1 = on.fx\n[Effect@Map]\nPmd1 = map.fx");

        Assert.Equal(["main", name, "Map"], emm.Tabs.Select(t => t.Name));
        Assert.Equal(["on.fx", "off.fx", "map.fx"], emm.Tabs.Select(t => t.Find("Pmd1")!.File));
        Assert.Equal(["", "Pmd1", ""], emm.Tabs.Select(t => t.Owner));
        Assert.Same(emm.Tabs[0], emm.FindTab("Main"));
        // It does not change the main screen.
        var item = new FacetStage.Scene.ProjectObject(false, 0);
        var files = new[] { "on.fx", "off.fx", "map.fx" }.ToDictionary(file => file, file => @"C:\\" + file);
        var drawn = FacetStage.Scene.ProjectEffects.Of(emm, new Dictionary<string, FacetStage.Scene.ProjectObject> { ["Pmd1"] = item }, files)[item];
        Assert.Equal([("main", files["on.fx"]), ("Map", files["map.fx"])], drawn.Select(e => (e.Tab, e.File!)));
        Assert.Contains($"[Effect@{name}]\r\nOwner = Pmd1\r\nDefault = none\r\nPmd1 = off.fx", Cp932.Encoding.GetString(Written(emm)));
    }

    /// <summary>Repeated lines, sections in any order and odd numbers mean after saving what they meant before.</summary>
    [Fact]
    public void Emm_KeepsItsMeaning()
    {
        var early = Again("Pmd1 = lost.fx\n[Effect]\nPmd1 = x.fx\n[Effect@Map]\nOwner = Pmd1\nPmd1.show = false\n[Object]\nPmd1 = a.pmx");
        Assert.Equal("x.fx", early.Tabs[0].Find("Pmd1")!.File);
        Assert.Equal(["Pmd1 = lost.fx"], early.Unknown.Select(u => u.Line));
        Assert.Equal("b.fx", Again("[Object]\nPmd1 = a.pmx\n[Effect]\nPmd1 = a.fx\nPmd1 = b.fx").Tabs[0].Find("Pmd1")!.File);
        Assert.Equal(["a.pmx"], Again("[Object]\nPmd1 = a.pmx\nPmd01 = b.pmx\npmd1 = c.pmx\n[Effect]\nPmd01 = a.fx").Objects.Select(o => o.File));

        // Whatever a file consists of.
        string[] lines =
        [
            "[Info]", "[Object]", "[Object]", "[Effect]", "[Effect]", "[effect]", "[Effect@Main]", "[Effect@Map]", "[Effect@map]", "[Other]", "Version = 3", "Version = x",
            "Pmd1 = a", "Pmd1 = b", "Pmd01 = c", "pmd2 = d", "Acs1 = e", "Pmd1[2] = f", "Pmd1[2].show = true", "Pmd1.show = false", "Pmd2 = none", "Pmd2 =",
            "Default = none", "Default = g", "Default.show = false", "Default[1] = h", "Owner = Pmd1", "Owner = pmd01", "Owner = nobody", "Pmd9 = i", "; note", "plain", "[broken",
        ];
        var random = new Random(3);
        for (var i = 0; i < 3000; i++)
        {
            Again(string.Join('\n', Enumerable.Range(0, 20).Select(_ => lines[random.Next(lines.Length)])));
        }
    }

    [Fact]
    public void Emm_UnsetArray_IsRefused()
    {
        var emm = Read(Tool.Bytes("[Object]\nPmd1 = a.pmx"));
        foreach (var bad in new[]
        {
            emm with { Objects = default }, emm with { Tabs = default }, emm with { Unknown = default }, emm with { Tabs = [emm.Tabs[0] with { Entries = default }] },
            emm with { Tabs = [emm.Tabs[0] with { Name = "Map" }] },
        })
        {
            var stream = new MemoryStream();
            Assert.Throws<WriteException>(() => EmmWriter.Write(stream, bad));
            Assert.Equal(0, stream.Length);
        }
    }
}
