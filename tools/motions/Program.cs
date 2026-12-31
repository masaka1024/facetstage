using System.Text;

namespace FacetStage.Motions;

/// <summary>Writes the test motions and projects from which the behaviour of the real MMD is recorded.</summary>
internal static class Program
{
    private const int Done = 0, Failed = 1, WrongArguments = 2;

    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args is ["edit", "--before", _] or ["edit", "--before", _, _])
        {
            return Restored(EditFiles.Restore(Folders.ForEditing(args.ElementAtOrDefault(3)), args[2]), args[2], "before.pmm ");
        }

        if (args is ["output", "--before", _] or ["output", "--before", _, _])
        {
            return Restored(OutputFolders.Restore(Folders.ForOutput(args.ElementAtOrDefault(3)), args[2]), args[2], "始まりのファイル");
        }

        if (args is ["rest", "--before", _] or ["rest", "--before", _, _])
        {
            return Restored(RestFolders.Restore(Folders.ForRest(args.ElementAtOrDefault(3)), args[2]), args[2], "始まりのファイル");
        }

        if (args is not (["write" or "work" or "edit" or "output" or "rest" or "bake"] or ["write" or "work" or "edit" or "output" or "rest" or "bake", _]))
        {
            Console.WriteLine("""
                使い方: FacetStage.Motions write [出力フォルダー]
                  MMDの動きを記録するためのPMM、VMD、.emm、エフェクトを書き出します。
                  出力フォルダーを省くと、testdata.json の check のフォルダーの中の「動き」に書きます。
                使い方: FacetStage.Motions work [出力フォルダー]
                  段階2の仕上げの作品と、残った疑問のためのプロジェクトを、同じように「作品」に書き出します。
                  記録の一覧（記録.json）は tools\record.ps1 が読みます。
                使い方: FacetStage.Motions edit [出力フォルダー]
                  MMDの編集の働きを記録するための作品と手順を書き出します。
                  出力フォルダーを省くと、testdata.json の edit のフォルダーに書きます。
                  記録した物があるフォルダーには、何も書きません。
                使い方: FacetStage.Motions edit --before 名前 [出力フォルダー]
                  その記録の before.pmm だけを、始まりと同じバイトに戻します。
                使い方: FacetStage.Motions output [出力フォルダー]
                  MMDの動画、画像、背景、エフェクトの割当を記録するための作品、絵、動画、手順を書き出します。
                  出力フォルダーを省くと、testdata.json の output のフォルダーに書きます。
                  記録した物があるフォルダーには、何も書きません。
                使い方: FacetStage.Motions output --before 名前 [出力フォルダー]
                  その記録の、始まりのファイルだけを、同じバイトに戻します。
                使い方: FacetStage.Motions rest [出力フォルダー]
                  MMDの残りの働き（表示、窓、口と目、剛体、ノイズ、モデルの変更、英語）を記録するための作品、歌、モデル、手順を書き出します。
                  出力フォルダーを省くと、testdata.json の rest のフォルダーに書きます。
                  記録した物があるフォルダーには、何も書きません。
                使い方: FacetStage.Motions rest --before 名前 [出力フォルダー]
                  その記録の、始まりのファイルだけを、同じバイトに戻します。
                使い方: FacetStage.Motions bake [出力フォルダー]
                  物理の揺れをキーにした（ベイクした）作品とVMDを、FacetStage.Viewer の命令 bake で作り、記録の一覧（記録.json）と一緒に書き出します。
                  先に work が要ります。出力フォルダーを省くと、testdata.json の motion のフォルダーの中の「bake_作品」に書きます。
                  記録した物がある作品には、何も書きません。
                """);
            return WrongArguments;
        }

        try
        {
            if (args[0] == "edit")
            {
                return WriteEdit(Folders.ForEditing(args.ElementAtOrDefault(1)));
            }

            if (args[0] == "output")
            {
                return WriteOutput(Folders.ForOutput(args.ElementAtOrDefault(1)));
            }

            if (args[0] == "rest")
            {
                return Say(RestFolders.Write(Folders.ForRest(args.ElementAtOrDefault(1))), args.ElementAtOrDefault(1) ?? "testdata.json の rest");
            }

            if (args[0] == "bake")
            {
                BakeScenes.Write(Folders.ForBaking(args.ElementAtOrDefault(1)), BakeScenes.RunViewer, Console.WriteLine);
                return Done;
            }

            var isWork = args[0] == "work";
            var folders = Folders.Find(args.ElementAtOrDefault(1), isWork ? Folders.WorkName : Folders.OutName);
            foreach (var project in isWork ? WriteWork(folders).Projects : WriteAll(folders))
            {
                Console.WriteLine($"{project.Name}.pmm（フレーム 0～{project.Project.LastFrame}、モデル {project.Project.Models.Count}、アクセサリ {project.Project.Accessories.Count}）");
            }

            Console.WriteLine($"書き出しました: {folders.Out}");
            return Done;
        }
        catch (Exception error) when (error is IOException or FormatException or ArgumentException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"書き出せません。{error.Message}");
            return Failed;
        }
    }

    private static int Restored(string? problem, string name, string what)
    {
        Console.WriteLine(problem ?? $"「{name}」の {what}を戻しました。");
        return problem is null ? Done : Failed;
    }

    private static int WriteOutput(Folders folders)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(7))
        {
            Console.Error.WriteLine("動画の部品を作るので、Windowsでだけ動きます。");
            return Failed;
        }

        return Say(OutputFolders.Write(folders), folders.Out);
    }

    private static int Say(List<(OutputRecipe Recipe, bool IsWritten)> recipes, string folder)
    {
        foreach (var (recipe, isWritten) in recipes)
        {
            Console.WriteLine($"{recipe.Name}（{(recipe.IsTimed ? $"約 {recipe.Minutes:0.0} 分" : "時間の目安なし")}）{(isWritten ? "" : " 記録した物があるので、触りませんでした")}");
        }

        Console.WriteLine($"記録 {recipes.Count} 個、目安のある物は約 {recipes.Where(r => r.Recipe.IsTimed).Sum(r => r.Recipe.Minutes):0} 分。書き出しました: {folder}");
        return Done;
    }

    private static int WriteEdit(Folders folders)
    {
        var recipes = EditFiles.Write(folders);
        foreach (var (recipe, isWritten) in recipes)
        {
            Console.WriteLine($"{recipe.Name}（{recipe.Scene}、約 {recipe.Minutes:0.0} 分）{(isWritten ? "" : " 記録した物があるので、触りませんでした")}");
        }

        Console.WriteLine($"記録 {recipes.Count} 個、約 {recipes.Sum(r => r.Recipe.Minutes):0} 分。書き出しました: {folders.Out}");
        return Done;
    }

    internal static List<TestProject> WriteAll(Folders folders)
    {
        Directory.CreateDirectory(folders.Out);
        var rig = Path.Combine(folders.Out, "rig.pmx");
        File.WriteAllBytes(rig, RigModel.Write());
        EffectScenes.WriteFiles(folders.Out);
        List<TestProject> projects =
        [
            BasicScene.Create(folders), PmxScenes.CreateIa(folders), PmxScenes.CreateRig(rig),
            ParentScene.Create(folders, swapped: false), ParentScene.Create(folders, swapped: true),
            CameraScene.Create(folders), .. PhysicsScenes.Create(folders),
            EffectScenes.CreateMisc(folders, rig), EffectScenes.CreateRay(folders), .. SizeScenes.Create(folders),
        ];

        WriteFiles(folders, projects);
        Inis.Write(folders, projects);
        return projects;
    }

    internal static (List<TestProject> Projects, List<WorkRecording> Recordings) WriteWork(Folders folders)
    {
        Directory.CreateDirectory(folders.Out);
        var (projects, recordings) = WorkScenes.Create(folders);
        WriteFiles(folders, projects);

        // Only the camera: the motion is somebody else's and stays where it is.
        File.WriteAllBytes(Path.Combine(folders.Out, projects[0].Name + "_カメラ.vmd"), VmdWriter.WriteCamera(projects[0].Project));
        File.WriteAllText(Path.Combine(folders.Out, "記録.json"), WorkRecording.Write(recordings), new UTF8Encoding(false));
        return (projects, recordings);
    }

    private static void WriteFiles(Folders folders, List<TestProject> projects)
    {
        var notes = new StringBuilder("動きの確認用ファイル。tools/motions が書き出したもの。直すときはプログラムを直して書き出し直す。\r\n");
        foreach (var (name, project, note, emm, vmd, images) in projects)
        {
            var path = Path.Combine(folders.Out, name);
            File.WriteAllBytes(path + ".pmm", PmmWriter.Write(project));
            if (emm is not null)
            {
                File.WriteAllBytes(path + ".emm", PmmWriter.Bytes(emm));
            }

            if (vmd)
            {
                File.WriteAllBytes(path + ".vmd", VmdWriter.Write(project.Models[0]));
                if (project.Camera.Count > 0)
                {
                    File.WriteAllBytes(path + "_カメラ.vmd", VmdWriter.WriteCamera(project));
                }
            }

            notes.Append($"\r\n■ {name}.pmm\r\n\r\n{note.ReplaceLineEndings("\r\n")}\r\n\r\n記録に残す画像: {string.Join("、", images)}\r\n");
        }

        File.WriteAllText(Path.Combine(folders.Out, "内容と読み方.txt"), notes.ToString(), new UTF8Encoding(true));
    }
}
