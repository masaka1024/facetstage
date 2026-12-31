using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Exchange;

/// <summary>What MMD and MME were seen to change when they save a project again that FacetStage has written, so that something new stands out. Nothing gets in here because it is a nuisance: each line says where it was seen.</summary>
internal static class KnownDifferences
{
    private const string OldName = "段階3: 元の作品に入っていた仮の英語名を、MMDが書き直す", OldParents = "段階3: 元の作品に、段階2の道具が書いた古い一覧が入っている",
        OldRows = "段階3: 古い形式の作品にある表示枠の数を、MMDが開くときに数え直す", ByItself = "段階4: MMDは、開くときに、今のフレームのキーの値から計算し直す（reference_edit の control_stage、light_shadow_gravity）",
        Filled = "段階3: MMEが、省いた行を書き足す", Floor = "段階3: MMEが、床の「表示しない」を書き足す",
        NoPicture = "段階4: 背景画像のファイルがないと、MMDは場所と大きさに、起動してすぐなら 0、前に開いた作品の画像の値が残っていればそれを書く（10bの effects、2回）。絵には出ない";

    /// <summary>The name of the project, the place of the difference, and why.</summary>
    private static readonly (string Project, string Difference, string Reason)[] InProjects =
    [
        ("ik_bones", "モデル1 英語名", OldName), ("look_materials", "モデル1 英語名", OldName),
        ("look_edge", "モデル3 外部親を持てるボーン", OldParents), ("look_edge", "モデル3 表示とIK フレーム0 外部親", OldParents), ("look_edge", "モデル3 今の値 外部親", OldParents),
        ("v4x_hair", "モデル1 外部親を持てるボーン", OldParents), ("v4x_hair", "モデル1 表示とIK フレーム0 外部親", OldParents), ("v4x_hair", "モデル1 今の値 外部親", OldParents),
        ("sample2", "モデル7 表示行数", OldRows), ("sample2", "モデル7 表示枠の開閉", OldRows), ("sample3", "モデル7 表示行数", OldRows), ("sample3", "モデル7 表示枠の開閉", OldRows),
        ("sample2", "画面 タイムラインの幅", "段階3: MMDが250にする。理由は分かっていない"),
        ("own_motion", "設定 タイムラインの状態", "段階3: ボタンの状態だけが違う"),
    ];

    /// <summary>In these five tabs MME writes "show = false" for the floor of ray-mmd, also when it saves the original again.</summary>
    private static readonly string[] FloorTabs = ["MaterialMap", "PSSM1", "PSSM2", "PSSM3", "PSSM4"];

    /// <summary>What the floor is in the two projects.</summary>
    private static readonly (string Project, string Id)[] Floors = [("alicia_ray", "Acs1"), ("ray_changed", "Acs2")];

    /// <summary>The project to which a leek and a model came that its list said nothing of, with what MME then wrote for the two in each tab: all twenty lines that were seen.</summary>
    private const string FilledProject = "ray_changed", FilledLeek = "Acs1", FilledModel = "Pmd3";

    private const string Ambient = @"ray-mmd\shadow\SSAO visibility 1.0.fx";

    /// <summary>For the leek and for the model: the file, "" for no effect that is shown, and null for one that is not.</summary>
    private static readonly (string Tab, string? Leek, string? Model)[] FilledLines =
    [
        (EmmTab.MainName, "", ""), ("EnvLightMap", null, null), ("FogMap", null, null), ("LightMap", null, null), ("MaterialMap", null, @"ray-mmd\materials\material_2.0.fx"),
        ("PSSM1", null, @"ray-mmd\shadow\PSSM1.fx"), ("PSSM2", null, @"ray-mmd\shadow\PSSM2.fx"), ("PSSM3", null, @"ray-mmd\shadow\PSSM3.fx"), ("PSSM4", null, @"ray-mmd\shadow\PSSM4.fx"), ("SSAOMap", Ambient, Ambient),
    ];

    /// <summary>A light of 0 to 1 and a direction of about that length, and a range of a hundredth: as near as the keys give them, whose values between two are calculated.</summary>
    private const float SameLight = 1e-5f, SameRange = 1e-7f;

    /// <summary>Why this difference of a .pmm was to be expected; null when it is new.</summary>
    /// <param name="difference">From <see cref="PmmCompare"/>.</param>
    /// <param name="ours">What FacetStage has saved.</param>
    /// <param name="saved">What MMD has saved.</param>
    public static string? InProject(string project, string difference, PmmDocument ours, PmmDocument saved)
    {
        // Two values of now MMD takes from the keys when it opens a project (control_stage). Any other value would be a new difference.
        var (frame, light) = (saved.Settings.CurrentFrame, saved.LightNow);
        return difference switch
        {
            "照明 今の値 色" => Vector3.Distance(new ProjectLight(saved.Light).At(frame).Color, light.Color) <= SameLight ? ByItself : null,
            "照明 今の値 向き" => Vector3.Distance(new ProjectLight(saved.Light).At(frame).Direction, light.Direction) <= SameLight ? ByItself : null,
            "設定 セルフシャドウの距離" => Math.Abs(new ProjectSelfShadow(saved.SelfShadow).At(frame).Distance - saved.Settings.SelfShadowDistance) <= SameRange ? ByItself : null,

            // Only where neither has a file. The film was not seen so, and stays new.
            "設定 背景画像" => HasNoFile(ours.Settings.Picture) && HasNoFile(saved.Settings.Picture) && ours.Settings.Picture.IsShown == saved.Settings.Picture.IsShown ? NoPicture : null,
            _ => InProjects.FirstOrDefault(known => known.Project == project && difference == known.Difference).Reason,
        };

        static bool HasNoFile(PmmBackground background) => background.File.Text.Length == 0;
    }

    /// <summary>All differences of two lists of effects, each with the reason when it was to be expected.</summary>
    public static List<(string Difference, string? Reason)> InEffects(string project, EmmData ours, EmmData saved)
    {
        List<(string, string?)> found = [];
        if (EffectNumbers.AreSame(ours, saved))
        {
            return found;
        }

        Lines("オブジェクト", ours.Objects.Select(o => $"{o.Id} = {o.File}"), saved.Objects.Select(o => $"{o.Id} = {o.File}"));
        Lines("分からない行", ours.Unknown.Select(u => $"[{u.Section}] {u.Line}"), saved.Unknown.Select(u => $"[{u.Section}] {u.Line}"));
        foreach (var name in ours.Tabs.Concat(saved.Tabs).Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (mine, theirs) = (Find(ours, name), Find(saved, name));
            if (mine is null || theirs is null)
            {
                found.Add(($"[{name}] のタブが、{(mine is null ? "MMDが保存した方" : "FacetStageの方")}にだけある", null));
                continue;
            }

            if (mine.Owner != theirs.Owner)
            {
                found.Add(($"[{name}] 持ち主: {mine.Owner} → {theirs.Owner}", null));
            }

            if (mine.Default != theirs.Default)
            {
                found.Add(($"[{name}] Default: {Says(mine.Default)} → {Says(theirs.Default)}", null));
            }

            var (first, second) = (mine.Entries.ToDictionary(e => (e.Id, e.Material)), theirs.Entries.ToDictionary(e => (e.Id, e.Material)));
            foreach (var place in first.Keys.Union(second.Keys))
            {
                var (before, after) = (first.GetValueOrDefault(place), second.GetValueOrDefault(place));
                if (before == after)
                {
                    continue;
                }

                var what = $"[{name}] {place.Id}{(place.Material is { } material ? $"[{material}]" : "")}: {Says(before)} → {Says(after)}";
                var isFloor = Floors.Contains((project, place.Id)) && FloorTabs.Contains(name) && before is { IsShown: null } && after == before with { IsShown = false };
                found.Add((what, before is null && project == FilledProject && IsFilled(name, after!) ? Filled : isFloor ? Floor : null));
            }
        }

        // The files are the same for whoever reads them, but not how they are written.
        if (found.Count == 0)
        {
            found.Add(("割り当ては同じだが、書き方か順番が違う", null));
        }

        return found;

        void Lines(string what, IEnumerable<string> mine, IEnumerable<string> theirs)
        {
            found.AddRange(mine.Except(theirs).Select(line => ($"{what} FacetStageだけ: {line}", (string?)null)));
            found.AddRange(theirs.Except(mine).Select(line => ($"{what} MMDだけ: {line}", (string?)null)));
        }

        static bool IsFilled(string tab, EmmEntry line)
        {
            var seen = Array.Find(FilledLines, l => l.Tab == tab);
            if (seen.Tab is null || line is not { Material: null, Id: FilledLeek or FilledModel })
            {
                return false;
            }

            var file = line.Id == FilledLeek ? seen.Leek : seen.Model;
            return string.IsNullOrEmpty(file)
                ? line.Effect == EmmEffect.None && line.IsShown == (file is null ? false : null)
                : line.Effect == EmmEffect.File && line.IsShown is null && line.File!.Equals(file, StringComparison.OrdinalIgnoreCase);
        }

        static EmmTab? Find(EmmData list, string name) => list.Tabs.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        static string Says(EmmEntry? entry) => entry is null ? "行がない" : $"{entry.Effect} {entry.File}{(entry.IsShown is { } isShown ? isShown ? "（表示）" : "（表示しない）" : "")}";
    }
}
