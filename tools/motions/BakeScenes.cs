using System.Diagnostics;
using System.Text;
using FacetStage.Scene;

namespace FacetStage.Motions;

/// <summary>One file that MMD opens or loads, made by FacetStage's own command "bake".</summary>
/// <param name="Recording">What tools\record.ps1 does with it.</param>
/// <param name="Source">The project that is baked.</param>
/// <param name="Baked">Full path of what comes of it: a project, or the motion of its one model.</param>
/// <param name="Last">The last frame that is baked.</param>
/// <param name="Models">From 1 on; null for all.</param>
public sealed record BakeWork(WorkRecording Recording, string Source, string Baked, int Last, string? Models = null)
{
    /// <summary>Writes the source, when it is not there already for another recording.</summary>
    internal Action? WriteSource { get; init; }

    internal string[] ArgumentsFor(string mmd) =>
    [
        "bake", Source, .. Baked.EndsWith(".vmd", StringComparison.Ordinal) ? new[] { "--vmd", Path.GetDirectoryName(Baked)! } : ["--out", Baked],
        "--last", $"{Last}", .. Models is null ? Array.Empty<string>() : ["--models", Models], "--mmd", mmd, "--overwrite",
    ];
}

/// <summary>
/// Whether the real MMD moves a baked project and a baked motion as FacetStage does. The projects of "work" and a sample of MMD are baked by the command that the user has; models and motions are only
/// named by their places. The same call writes the same bytes again.
/// </summary>
internal static class BakeScenes
{
    /// <summary>Below the recordings of motions.</summary>
    public const string FolderName = "bake_作品";

    public const string PlanFile = "記録.json";

    public const string Sample = "bake_pmm_sample2", Alicia = "bake_pmm_alicia", Hair = "bake_pmm_hair", Motion = "bake_vmd", Part = "bake_part", Large = "bake_large";

    /// <summary>What is tried when MMD does not open <see cref="Large"/>: half of the keys, and a quarter.</summary>
    public const string Half = Large + "_half", Quarter = Large + "_quarter";

    /// <summary>The one model of the sample that is baked in <see cref="Part"/>, from 1 on: 初音ミク, whose hair has IK.</summary>
    private const int PartModel = 3;

    /// <summary>The numbers of a PMM for 物理演算.</summary>
    private const int Off = 0, OnOff = 2, Trace = 3;

    /// <summary>So many frames at the end of a large project are recorded: all before would be a film of two minutes that shows nothing more.</summary>
    private const int End = 20;

    /// <summary>Only bones are compared, and a small film is quick.</summary>
    private const int Width = 480, Height = 270;

    /// <returns>In the order of worth, the first is the trial.</returns>
    public static List<BakeWork> All(Folders folders)
    {
        var sample = Path.Combine(folders.Mmd, "UserFile", "サンプル（カメラ追従).pmm");
        var (alicia, hair) = (folders.Work(WorkScenes.Work), folders.Work(WorkScenes.Hair));
        List<BakeWork> works =
        [
            Whole(Sample, "付属のサンプルを全部ベイクしたPMM（6体、84本）が、MMDで同じに動くか", sample, isTrial: true),
            Whole(Alicia, "2分の踊りを全部ベイクしたPMMが、最後まで同じに動くか", alicia),
        ];
        if (folders.V4x is not null)
        {
            works.Add(Whole(Hair, "髪のIKがあるモデルをベイクしたPMMで、IKが切れ、髪がキーのとおりに動くか", hair));
            var (models, last, _) = Look(hair);
            var motion = Path.Combine(folders.Out, $"{WorkScenes.Hair}_{models[0]}_ベイク.vmd");
            works.Add(new BakeWork(new WorkRecording(Motion, "元の作品にVMDを読み込み、「演算しない」と「オン/オフモード」の両方で同じに動くか", hair, 0.5)
            {
                ScreenCapture = 0, Ranges = [[0, last + 1], [0, last + 1]], PhysicsModes = [Off, OnOff], Motion = motion, MotionModel = models[0], Width = Width, Height = Height,
            }, hair, motion, last));
        }

        // FacetStage leaves トレースモード as it is; all others become オン/オフモード.
        var part = Whole(Part, "1体（初音ミク）だけベイクしたPMMで、その髪が同じに動き、残りのモデルが今までどおり揺れるか", sample, PartModel.ToString(System.Globalization.CultureInfo.InvariantCulture));
        works.Add(part with { Recording = part.Recording with { PhysicsModes = [Look(sample).Mode == Trace ? Trace : OnOff], Physics = true } });

        // Physics moves 101 bones of IA: 365317, 181800 and 90900 keys.
        works.Add(LargeOne(Large, "36万キーのPMMをMMDが開けて、最後のフレームが同じか", 3616, null));
        works.Add(LargeOne(Half, "18万キー。36万キーを開けないときの、境目探し", 1799, true));
        works.Add(LargeOne(Quarter, "9万キー。18万キーも開けないときの、境目探し", 899, true));
        return works;

        BakeWork Whole(string name, string decides, string source, string? models = null, bool isTrial = false)
        {
            var last = Look(source).Last;
            var baked = Out(name);
            return new BakeWork(new WorkRecording(name, decides, baked, 0.5)
            {
                ScreenCapture = 0, Ranges = [[0, last + 1]], PhysicsModes = [Off], Width = Width, Height = Height, IsTrial = isTrial,
            }, source, baked, last, models);
        }

        BakeWork LargeOne(string name, string decides, int last, bool? isSpare)
        {
            var source = Out(name + "_もと");
            return new BakeWork(new WorkRecording(name, decides, Out(name), 1)
            {
                ScreenCapture = 0, Ranges = [[last - End, last + 1]], PhysicsModes = [Off], Width = Width, Height = Height, IsSpare = isSpare,
            }, source, Out(name), last) { WriteSource = () => File.WriteAllBytes(source, PmmWriter.Write(LargeProject(folders, last))) };
        }

        string Out(string name) => Path.Combine(folders.Out, name + ".pmm");

        (string[] Models, int Last, int Mode) Look(string pmm)
        {
            if (!File.Exists(pmm))
            {
                throw new FileNotFoundException($"「{pmm}」がありません（先に dotnet run --project tools\\motions -- work）。");
            }

            var project = FacetStage.Scene.Project.Load(pmm, new AssetLocator(folders.Mmd, pmm));
            return ([.. project.Models.Select(m => m.Source.ShownName)], project.LastFrame, project.Document.Settings.PhysicsMode);
        }
    }

    /// <summary>Bakes all of which there is no recording yet, and writes the list.</summary>
    /// <param name="viewer">Runs FacetStage.Viewer with these arguments.</param>
    /// <param name="only">Names of recordings; null for all.</param>
    public static List<BakeWork> Write(Folders folders, Func<string[], (int Code, string Text)> viewer, Action<string> say, params string[]? only)
    {
        Directory.CreateDirectory(folders.Out);
        var works = All(folders);
        foreach (var work in works.Where(w => only is null or [] || only.Contains(w.Recording.Name)))
        {
            // The recording tells of the file as it was.
            if (File.Exists(work.Baked) && Directory.Exists(Path.Combine(folders.Recordings, work.Recording.Name)))
            {
                say($"{work.Recording.Name}: 記録した物があるので、触りませんでした");
                continue;
            }

            work.WriteSource?.Invoke();
            var (code, text) = viewer(work.ArgumentsFor(folders.Mmd));
            if (code != 0 || !File.Exists(work.Baked))
            {
                throw new IOException($"{work.Recording.Name} をベイクできません。{text}");
            }

            say($"{work.Recording.Name}: {Path.GetFileName(work.Baked)}（フレーム 0～{work.Last}、{new FileInfo(work.Baked).Length / 1e6:F1} MB）");
            foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries).Where(line => line.StartsWith("警告", StringComparison.Ordinal)))
            {
                say($"  {line}");
            }
        }

        var plan = Path.Combine(folders.Out, PlanFile);
        File.WriteAllText(plan, WorkRecording.Write(works.Select(w => w.Recording)), new UTF8Encoding(false));
        say($"書き出しました: {plan}");
        return works;
    }

    /// <summary>FacetStage.Viewer as it is in this folder of sources. "bake" opens no window.</summary>
    public static (int Code, string Text) RunViewer(string[] arguments)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "FacetStage.slnx")))
        {
            root = root.Parent;
        }

        var viewer = Path.Combine(root?.FullName ?? throw new FileNotFoundException("FacetStage.slnx がありません。"), "src", "FacetStage.Viewer");
        var start = new ProcessStartInfo("dotnet", ["run", "--project", viewer, "--", .. arguments])
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = root.FullName,
        };
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, text + errors.Result);
    }

    /// <summary>IA with the dance of two minutes, as far as it has the bones. The model and the motion stay where they are.</summary>
    private static Project LargeProject(Folders folders, int last)
    {
        var model = Folders.Load(folders.IaModel);
        WorkScenes.AddMotion(model, folders.AliciaMotion, last, skipsOthers: true);
        return new Project { Models = { model }, Physics = PhysicsNumber.One, GroundShadow = false };
    }
}
