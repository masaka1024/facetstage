using FacetStage.Formats;
using FacetStage.Motions;
using Tool = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>The effects of one object, which MME saves as .emd.</summary>
public sealed class EmdTests
{
    private static EmdData Read(byte[] file) => EmdReader.Read(new MemoryStream(file));

    private static EmdData Read(string text) => Read(Tool.Bytes(text));

    private static byte[] Written(EmdData data)
    {
        var stream = new MemoryStream();
        EmdWriter.Write(stream, data);
        return stream.ToArray();
    }

    /// <summary>All that MME wrote, and those that lie beside the models, which are written like them.</summary>
    [Fact]
    public void Emd_ReadAndWritten_IsTheSame()
    {
        var folder = OutputRecordings.Get(OutputRecipes.Emd).Folder;
        var files = Directory.GetFiles(folder, "*.emd", SearchOption.AllDirectories);
        Assert.Equal(15, files.Length);
        foreach (var file in files)
        {
            var original = File.ReadAllBytes(file);
            var emd = Read(original);
            Assert.Empty(emd.Unknown);
            Assert.Empty(emd.Warnings);
            Assert.NotEmpty(emd.Tab.Entries);
            Assert.All(emd.Tab.Entries, e => Assert.Equal(EmdData.Id, e.Id));
            Assert.True(original.AsSpan().SequenceEqual(Written(emd)), file);
        }

        // As a new one, with nothing that remembers a file.
        var part = Read(File.ReadAllBytes(Path.Combine(folder, "emd_hidden.emd")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(folder, "emd_hidden.emd")), Written(new EmdData(part.Tab, [])));
        Assert.Equal((EmmEffect.File, @"..\部品\green.fx", false), (part.Tab.Entries[0].Effect, part.Tab.Entries[0].File, part.Tab.Entries[0].IsShown));
        Assert.Equal([null, 2, 4], part.Tab.Entries.Select(e => e.Material));
    }

    [Fact]
    public void Emd_Damaged_Tells()
    {
        const string text = "; mine\r\n[Info]\r\nVersion = 3\r\nAuthor = me\r\n\r\n[Effect]\r\nobj = a.fx\r\nObj[2]=b.fx\r\nObj.show = perhaps\r\nObj[x] = c.fx\r\nPmd1 = d.fx\r\nOwner = Pmd1\r\n"
            + "Default = e.fx\r\nnothing\r\n\r\n[Effect@Map]\r\nObj = f.fx\r\n\r\n[Object]\r\nPmd1 = g.pmx\r\n\r\n";
        var emd = Read(text);

        Assert.Equal([(null, "a.fx"), (2, "b.fx")], emd.Tab.Entries.Select(e => (e.Material, e.File)));
        Assert.Null(emd.Tab.Default);
        Assert.Equal("", emd.Tab.Owner);
        Assert.Contains(emd.Warnings, w => w.Contains("Obj.show = perhaps", StringComparison.Ordinal) && w.Contains("EMD", StringComparison.Ordinal));
        Assert.Equal(Tool.Bytes(text).Order(), Written(emd).Order());
        Assert.Equal(emd.Tab.Entries, Read(Written(emd)).Tab.Entries);

        // None of these is a reason not to open a project.
        foreach (var file in new byte[][] { [], [0], [0xFF, 0xFE, 0x81], [.. "[Effect]\nObj = "u8, 0x81], [.. "Obj = a.fx"u8] })
        {
            Assert.Empty(Read(file).Tab.Entries.Where(e => e.Effect == EmmEffect.File && e.FileInFile!.Value.HasOddBytes == false));
        }

        Assert.Contains("EMD", Assert.Throws<FormatException>(() => Read(new byte[EmdReader.MaxSize + 1])).Message);
    }

    /// <summary>Damaged and unusual bytes stay as they are.</summary>
    [Fact]
    public void Emd_AnyBytes_Stay()
    {
        var random = new Random(5);
        for (var i = 0; i < 2000; i++)
        {
            byte[] Any() => [.. Enumerable.Range(0, random.Next(1, 7)).Select(_ => (byte)random.Next(0x0E, 0x100))];
            byte[][] lines = [[.. "; "u8, .. Any()], [.. "[Effect]"u8], [.. "Obj= a"u8, .. Any()], [.. "Obj[1] = "u8, .. Any(), .. ".fx"u8], [.. "x"u8, .. Any()], [.. "[Mine"u8, .. Any(), (byte)']'], [.. "a"u8, .. Any()]];
            var file = lines.SelectMany(l => l.Append((byte)'\n')).ToArray();
            static string[] Lines(byte[] bytes) =>
                [.. System.Text.Encoding.Latin1.GetString(bytes).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).Order(StringComparer.Ordinal)];
            Assert.Equal(Lines(file), Lines(Written(Read(file))));
        }
    }

    [Fact]
    public void Emd_NotWritable_Throws()
    {
        var entry = new EmmEntry(EmdData.Id, null, EmmEffect.File, "♥.fx", null);
        foreach (var bad in new[]
        {
            new EmdData(new EmmTab(EmmTab.MainName, "", null, [entry]), []), new EmdData(new EmmTab(EmmTab.MainName, "", null, default), []), new EmdData(new EmmTab(EmmTab.MainName, "", null, []), default),
            new EmdData(new EmmTab(EmmTab.MainName, "", null, [entry with { Id = "Pmd1", File = "a.fx" }]), []),
        })
        {
            var stream = new MemoryStream();
            Assert.Throws<WriteException>(() => EmdWriter.Write(stream, bad));
            Assert.Equal(0, stream.Length);
        }
    }
}
