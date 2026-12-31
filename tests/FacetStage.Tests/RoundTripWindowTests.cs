using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Viewer;
using Image = FacetStage.Formats.Image;
using PmmWriter = FacetStage.Formats.PmmWriter;

namespace FacetStage.Tests;

/// <summary>The edits of <see cref="RoundTripTests"/> in the real window: each comes into the picture, models are read and go, and 上書き保存 writes the file.</summary>
[Collection(GpuCollection.Name)]
public sealed class RoundTripWindowTests(GpuFixture gpu) : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(201)]
    [InlineData(202)]
    public void Window_AnyEdits_ComeBack(int seed)
    {
        string first = _folder.Write("骨.pmx", RigModel.Write()), second = _folder.Write("二.pmx", RigModel.Write());
        var files = new[] { first, second }.ToDictionary(file => file, ModelLoader.Load);
        var hat = _folder.Write("a.x", File.ReadAllBytes(PmmFiles.UserFile(@"Accessory\negi.x")));
        _folder.Write("negi.bmp", File.ReadAllBytes(PmmFiles.UserFile(@"Accessory\negi.bmp")));
        var place = _folder.Write("b.vac", Cp932.Encoding.GetBytes("飾り\r\na.x\r\n2\r\n1,2,3\r\n0,0,0\r\n全ての親\r\n"));
        var sound = _folder.Write("曲.wav", ProjectPlayTests.Silence(2));

        var document = ModelEdits.AddModel(ModelEdits.AddModel(ModelEdits.NewProject(), first, files[first]), second, files[second]);
        document = ModelEdits.AddAccessory(document, hat);
        var project = Path.Combine(_folder.Path, "作品.pmm");
        Write(project, stream => PmmWriter.Write(stream, document));
        Write(Path.ChangeExtension(project, ".emm"), stream => EmmWriter.Write(stream, RoundTrip.FirstList(document)));

        using var window = new PlayerWindow(gpu.Gpu, Path.Combine(_folder.Path, @"設定\settings.json"));
        window.Open(project);
        var before = window.See();
        var written = Written();
        using var run = window.Get(form => new RoundTrip(seed, project, form.Editor.Edit!, files, [hat, place], [sound], () =>
        {
            var expected = form.Editor.ToSave(form.Editor.Project!, waits: true);
            Assert.True(form.Commands.CanRun(Command.Save));
            form.Commands.Run(Command.Save);
            return expected;
        }));
        run.Run(600, step =>
        {
            window.WaitUntil(form => form.Editor.CanEdit);
            window.Do(_ => step());
            window.WaitUntil(form => form.Editor.CanEdit);
            Assert.Null(window.Session.Failure);
        });

        // All is undone, so it is the picture from before: first as it is written, which has no marks, and with nothing done that could bring there what undo has not.
        Assert.Equal(written.Rgba, Written().Rgba);

        // To choose a model is no step, so what was chosen before the first one is still there, with the marks of its bones.
        window.Do(form =>
        {
            if (!form.Editor.Edit!.Document.View.IsEditingCamera)
            {
                form.Editor.WorkOn(null);
            }
        });

        // And as it is seen.
        Assert.Equal(before.Picture.Rgba, window.PictureAsLargeAs(before).Rgba);
        gpu.CheckDebugLayer();

        Image Written() => window.Session.Picture().WaitAsync(PlayerWindow.Patience, TestContext.Current.CancellationToken).GetAwaiter().GetResult()!.Image;
    }

    private static void Write(string file, Action<Stream> write)
    {
        using var stream = File.Create(file);
        write(stream);
    }
}
