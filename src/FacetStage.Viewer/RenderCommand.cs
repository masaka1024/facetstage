using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>"render": draws a scene, or one frame of a project, into a file.</summary>
internal static class RenderCommand
{
    /// <param name="Frames">How many times it is drawn, so that what effects keep has settled.</param>
    /// <param name="Frame">Of a project; null for a scene.</param>
    /// <param name="Mmd">The folder of MMD, or null to look for it.</param>
    public sealed record Options(string Scene, string Out, string? Log, string? Targets, int Frames, int? Frame = null, string? Mmd = null);

    public static void Run(Options options)
    {
        (string, string?)[] outputs = [("--out", options.Out), ("--log", options.Log)];
        OutputFiles.RefuseSame(outputs, [Path.GetFullPath(options.Scene)], options.Frame is null ? "場面ファイル" : "PMM");
        if (options.Log is not null && OutputFiles.IsSame(options.Out, Path.GetFullPath(options.Log)))
        {
            throw new UsageException($"--out と --log に同じファイルは指定できません: {options.Out}");
        }

        var state = options.Frame is { } number ? FrameOf(options, number, outputs) : SceneOf(options);
        using var gpu = Gpu.Create(debug: false);
        using var films = new BackdropFilms();
        using var renderer = new FrameRenderer(gpu) { BackdropFilms = films };
        OutputFiles.RefuseSame(outputs, renderer.FilesOf(state), "場面が使うファイル");

        // Found before the drawing, which can take a while.
        if (options.Targets is not null)
        {
            Directory.CreateDirectory(options.Targets);
        }

        var dumps = options.Targets is null ? null : new List<TargetDump>();
        for (var frame = 1; frame < options.Frames; frame++)
        {
            renderer.Render(state);
        }

        var picture = gpu.ReadImage(renderer.Render(state, dumps));
        foreach (var warning in state.Warnings.Concat(renderer.Warnings))
        {
            Console.WriteLine($"警告: {warning}");
        }

        PngWriter.Save(options.Out, picture);
        Console.WriteLine($"書き出しました: {options.Out}");
        if (options.Log is not null)
        {
            File.WriteAllText(options.Log, renderer.Log.ToJson(dumps));
            Console.WriteLine($"書き出しました: {options.Log}");
        }

        if (dumps is not null)
        {
            for (var i = 0; i < dumps.Count; i++)
            {
                dumps[i].Save(Path.Combine(options.Targets!, TargetDump.FileName(i)));
            }

            Console.WriteLine($"書き出しました: {options.Targets}（描画先 {dumps.Count}個）");
        }
    }

    private static FrameState SceneOf(Options options)
    {
        var scene = SceneFile.Load(options.Scene);
        return StillScene.Build(scene, TestData.Find(scene.Folder));
    }

    /// <summary>As if playing began there: physics starts at this frame, and effects have the time of the film.</summary>
    private static FrameState FrameOf(Options options, int frame, (string, string?)[] outputs)
    {
        var project = ProjectFile.Load(options.Scene, options.Mmd);
        OutputFiles.RefuseSame(outputs, ProjectFile.FilesOf(project), "PMMが使うファイル");
        var player = new ProjectPlayer(project);
        var state = player.Evaluate(frame, playing: true);
        state.Warnings.AddRange(project.Warnings.Concat(player.Physics.Warnings));
        return state;
    }
}
