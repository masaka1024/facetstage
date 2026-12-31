using System.Collections.Immutable;
using System.Globalization;

namespace FacetStage.Formats;

/// <param name="Place">Such as "モデル2 右腕 フレーム30 回転".</param>
/// <param name="Expected">The value there, for people; empty when the place says it all, as for a missing key.</param>
/// <param name="Actual">As <paramref name="Expected"/>. Of lists both have only the first that differs.</param>
public sealed record PmmDifference(string Place, string Expected, string Actual)
{
    public override string ToString() => Expected.Length == 0 && Actual.Length == 0 ? Place : $"{Place}: {Expected} → {Actual}";
}

/// <summary>
/// Says in what two projects differ, for checking a file that was saved. Not compared are the notes and warnings, the version, the
/// numbers that keys have in the file, and the model files; the bytes that nobody
/// understands only between two of version 0002.
/// </summary>
public static class PmmCompare
{
    /// <summary>
    /// One text for each difference, such as "モデル2 右腕 フレーム30 回転"; empty when there is none. Models and accessories are named by their
    /// place from 1, bones and morphs as in the expected one.
    /// </summary>
    public static ImmutableArray<string> Differences(PmmDocument expected, PmmDocument actual) => [.. WithValues(expected, actual).Select(difference => difference.Place)];

    /// <summary>The same, with what stands there in each of them.</summary>
    public static ImmutableArray<PmmDifference> WithValues(PmmDocument expected, PmmDocument actual)
    {
        var found = new Found();
        CompareView(found.At("画面"), expected.View, actual.View);
        found.Same("モデルの数", expected.Models.Length, actual.Models.Length);
        for (var i = 0; i < Math.Min(expected.Models.Length, actual.Models.Length); i++)
        {
            CompareModel(found, $"モデル{i + 1}", expected.Models[i], actual.Models[i]);
        }

        found.Same("アクセサリの数", expected.Accessories.Length, actual.Accessories.Length);
        found.Same("アクセサリ 選択", expected.AccessoryPanel.Selected, actual.AccessoryPanel.Selected);
        found.Same("アクセサリ 一覧の位置", expected.AccessoryPanel.Scroll, actual.AccessoryPanel.Scroll);
        for (var i = 0; i < Math.Min(expected.Accessories.Length, actual.Accessories.Length); i++)
        {
            CompareAccessory(found, $"アクセサリ{i + 1}", expected.Accessories[i], actual.Accessories[i]);
        }

        CompareStage(found, expected, actual);
        CompareSettings(found.At("設定"), expected.Settings, actual.Settings);
        if (expected.Version == 2 && actual.Version == 2)
        {
            CompareUnknown(found, expected, actual);
        }

        return found.ToImmutable();
    }

    private static void CompareView(Found found, PmmView e, PmmView a)
    {
        found.Same("大きさ", (e.Width, e.Height), (a.Width, a.Height));
        found.Same("タイムラインの幅", e.TimelineWidth, a.TimelineWidth);
        found.Same("視野角", e.ViewAngle, a.ViewAngle);
        found.Same("カメラの編集中", e.IsEditingCamera, a.IsEditingCamera);
        found.SameAll("開いているパネル", e.OpenPanels, a.OpenPanels);
        found.Same("選択中のモデル", e.SelectedModel, a.SelectedModel);
    }

    private static void CompareModel(Found all, string name, PmmModel e, PmmModel a)
    {
        var found = all.At(name);
        found.Same("番号", e.Number, a.Number);
        var (theirs, ours) = (ProjectNames.ToWrite(e), ProjectNames.ToWrite(a));
        found.Same("名前", theirs.Name.ForProject(), ours.Name.ForProject());
        found.Same("英語名", e.NameEnglish.ForProject(), a.NameEnglish.ForProject());
        found.Same("場所", e.File, a.File);
        found.SameAll("ボーンの名前", Names(theirs.Bones), Names(ours.Bones));
        found.SameAll("モーフの名前", Names(theirs.Morphs), Names(ours.Morphs));
        found.SameAll("IKのボーン", e.IkBones, a.IkBones);
        found.SameAll("外部親を持てるボーン", e.ParentableBones, a.ParentableBones);
        found.Same("描画順", e.DrawOrder, a.DrawOrder);
        found.Same("計算順", e.CalculationOrder, a.CalculationOrder);
        found.Same("表示", e.IsVisible, a.IsVisible);
        found.Same("加算合成", e.IsAdditive, a.IsAdditive);
        found.Same("輪郭線の太さ", e.EdgeSize, a.EdgeSize);
        found.Same("セルフシャドウ", e.HasSelfShadow, a.HasSelfShadow);
        found.Same("最後のフレーム", e.LastFrame, a.LastFrame);
        found.Same("表示行数", e.Panel.FrameRows, a.Panel.FrameRows);
        found.Same("選択ボーン", e.Panel.SelectedBone, a.Panel.SelectedBone);
        found.SameAll("選択モーフ", e.Panel.SelectedMorphs, a.Panel.SelectedMorphs);
        found.SameAll("表示枠の開閉", e.Panel.OpenFrames, a.Panel.OpenFrames);
        found.Same("縦の位置", e.Panel.Scroll, a.Panel.Scroll);

        // As the file has them, whatever a model file said.
        static ImmutableArray<Cp932Text> Names(ImmutableArray<Cp932Text> names) => names.IsDefault ? [] : [.. names.Select(n => n.ForProject())];
        string Bone(int i) => i < e.BoneNames.Length && ShownNames.Bones(e)[i] is { Length: > 0 } its ? its : $"ボーン{i + 1}";
        string Morph(int i) => i < e.MorphNames.Length && ShownNames.Morphs(e)[i] is { Length: > 0 } its ? its : $"モーフ{i + 1}";
        found.Same("ボーンのキーの列の数", e.Bones.Length, a.Bones.Length);
        found.Same("モーフのキーの列の数", e.Morphs.Length, a.Morphs.Length);
        found.Same("ボーンの今の値の数", e.Now.Bones.Length, a.Now.Bones.Length);
        found.Same("モーフの今の値の数", e.Now.Morphs.Length, a.Now.Morphs.Length);
        Each(e.Bones, a.Bones, (i, x, y) => CompareTrack(all.At($"{name} {Bone(i)}"), x, y, (at, k, l) =>
        {
            at.Same("移動", k.Move, l.Move);
            at.Same("回転", k.Turn, l.Turn);
            at.SameAll("補間曲線", k.Interpolation, l.Interpolation);
            at.Same("物理オフ", k.IsPhysicsOff, l.IsPhysicsOff);
        }));
        Each(e.Morphs, a.Morphs, (i, x, y) => CompareTrack(all.At($"{name} {Morph(i)}"), x, y, (at, k, l) => at.Same("量", k.Weight, l.Weight)));
        CompareTrack(all.At($"{name} 表示とIK"), e.Display, a.Display, (at, k, l) =>
        {
            at.Same("表示", k.IsVisible, l.IsVisible);
            at.SameAll("IK", k.Ik, l.Ik);
            at.SameAll("外部親", k.Parents, l.Parents);
        });

        Each(e.Now.Bones, a.Now.Bones, (i, x, y) =>
        {
            var at = all.At($"{name} {Bone(i)} 今の値");
            at.Same("移動", x.Move, y.Move);
            at.Same("回転", x.Turn, y.Turn);
            at.Same("未登録の変更", x.IsEdited, y.IsEdited);
            at.Same("物理オフ", x.IsPhysicsOff, y.IsPhysicsOff);
            at.Same("選択", x.IsSelected, y.IsSelected);
        });
        Each(e.Now.Morphs, a.Now.Morphs, (i, x, y) => all.Same($"{name} {Morph(i)} 今の値 量", x, y));
        found.SameAll("今の値 IK", e.Now.Ik, a.Now.Ik);
        found.SameAll("今の値 外部親", e.Now.Parents, a.Now.Parents);
    }

    private static void CompareAccessory(Found all, string name, PmmAccessory e, PmmAccessory a)
    {
        var found = all.At(name);
        found.Same("番号", e.Number, a.Number);
        found.Same("名前", e.Name, a.Name);
        found.Same("場所", e.File, a.File);
        found.Same("描画順", e.DrawOrder, a.DrawOrder);
        found.Same("加算合成", e.IsAdditive, a.IsAdditive);
        CompareTrack(found, e.Keys, a.Keys, Values);
        Values(all.At($"{name} 今の値"), e.Now, a.Now);

        static void Values(Found at, PmmAccessoryKey k, PmmAccessoryKey l)
        {
            at.Same("表示", k.IsVisible, l.IsVisible);
            at.Same("透明度", k.Transparency, l.Transparency);
            at.Same("親", k.Parent, l.Parent);
            at.Same("位置", k.Position, l.Position);
            at.Same("回転", k.Turn, l.Turn);
            at.Same("大きさ", k.Size, l.Size);
            at.Same("影", k.HasShadow, l.HasShadow);
        }
    }

    /// <summary>Camera, light, gravity and self shadow.</summary>
    private static void CompareStage(Found found, PmmDocument expected, PmmDocument actual)
    {
        CompareTrack(found.At("カメラ"), expected.Camera, actual.Camera, (at, k, l) =>
        {
            at.Same("距離", k.Distance, l.Distance);
            at.Same("位置", k.Position, l.Position);
            at.Same("角度", k.Angle, l.Angle);
            at.Same("追従", k.Follow, l.Follow);
            at.SameAll("補間曲線", k.Interpolation, l.Interpolation);
            at.Same("遠近", k.IsPerspectiveOff, l.IsPerspectiveOff);
            at.Same("視野角", k.ViewAngle, l.ViewAngle);
        });
        var (camera, e, a) = (found.At("カメラ 今の値"), expected.CameraNow, actual.CameraNow);
        camera.Same("位置", e.Position, a.Position);
        camera.Same("目のX", e.Eye.X, a.Eye.X);
        camera.Same("目のY", e.Eye.Y, a.Eye.Y);
        camera.Same("距離", e.Eye.Z, a.Eye.Z);
        camera.Same("角度", e.Angle, a.Angle);
        camera.Same("遠近", e.IsPerspectiveOff, a.IsPerspectiveOff);
        camera.Same("追従", e.Follow, a.Follow);

        CompareTrack(found.At("照明"), expected.Light, actual.Light, (at, k, l) =>
        {
            at.Same("色", k.Color, l.Color);
            at.Same("向き", k.Direction, l.Direction);
        });
        found.Same("照明 今の値 色", expected.LightNow.Color, actual.LightNow.Color);
        found.Same("照明 今の値 向き", expected.LightNow.Direction, actual.LightNow.Direction);

        CompareTrack(found.At("重力"), expected.Gravity, actual.Gravity, (at, k, l) =>
        {
            at.Same("強さ", k.Strength, l.Strength);
            at.Same("ノイズ", (k.UsesNoise, k.Noise), (l.UsesNoise, l.Noise));
            at.Same("向き", k.Direction, l.Direction);
        });
        var (gravity, g, h) = (found.At("重力 今の値"), expected.GravityNow, actual.GravityNow);
        gravity.Same("強さ", g.Strength, h.Strength);
        gravity.Same("ノイズ", (g.UsesNoise, g.Noise), (h.UsesNoise, h.Noise));
        gravity.Same("向き", g.Direction, h.Direction);

        CompareTrack(found.At("セルフシャドウ"), expected.SelfShadow, actual.SelfShadow, (at, k, l) =>
        {
            at.Same("モード", k.Mode, l.Mode);
            at.Same("距離", k.Distance, l.Distance);
        });
    }

    private static void CompareSettings(Found found, PmmSettings e, PmmSettings a)
    {
        found.Same("今のフレーム", e.CurrentFrame, a.CurrentFrame);
        found.SameAll("タイムラインの状態", e.TimelineState, a.TimelineState);
        found.Same("視点の追従", e.LookMode, a.LookMode);
        found.Same("くり返し", e.Repeats, a.Repeats);
        found.Same("ﾌﾚ･ｽﾀｰﾄ", e.StartsAtShownFrame, a.StartsAtShownFrame);
        found.Same("ﾌﾚ･ｽﾄｯﾌﾟ", e.StaysWhereStopped, a.StaysWhereStopped);
        found.Same("再生の開始と終了", (e.PlayFrom, e.PlayTo), (a.PlayFrom, a.PlayTo));
        found.Same("音", (e.PlaysSound, e.SoundFile), (a.PlaysSound, a.SoundFile));
        found.Same("背景AVI", e.Film, a.Film);
        found.Same("背景画像", e.Picture, a.Picture);
        found.Same("情報表示", e.ShowsInformation, a.ShowsInformation);
        found.Same("座標軸", e.ShowsAxes, a.ShowsAxes);
        found.Same("地面影", e.ShowsGroundShadow, a.ShowsGroundShadow);
        found.Same("fps", e.FrameRate, a.FrameRate);
        found.Same("画面取り込み", e.ScreenCapture, a.ScreenCapture);
        found.Same("モデルの後に描くアクセサリ", e.FirstAccessoryAfterModels, a.FirstAccessoryAfterModels);
        found.Same("地面影の濃さ", e.GroundShadowStrength, a.GroundShadowStrength);
        found.Same("地面影の透明", e.IsGroundShadowTransparent, a.IsGroundShadowTransparent);
        found.Same("物理演算の種類", e.PhysicsMode, a.PhysicsMode);
        found.Same("セルフシャドウ", e.ShowsSelfShadow, a.ShowsSelfShadow);
        found.Same("セルフシャドウの距離", e.SelfShadowDistance, a.SelfShadowDistance);
        found.Same("輪郭線の色", e.EdgeColor, a.EdgeColor);
        found.Same("黒い背景", e.HasBlackBackground, a.HasBlackBackground);
        found.Same("物理の床", e.HasPhysicsFloor, a.HasPhysicsFloor);
        found.Same("フレーム位置", e.FramePosition, a.FramePosition);
        found.Same("範囲の有無", e.Ranges is null, a.Ranges is null);
        found.SameAll("範囲", e.Ranges ?? [], a.Ranges ?? []);
    }

    /// <summary>What the file has for them, so a project that says nothing is the same as one with MMD's start values.</summary>
    private static void CompareUnknown(Found found, PmmDocument expected, PmmDocument actual)
    {
        foreach (var where in PmmUnknown.Places)
        {
            found.SameAll($"意味の分からないデータ（{where}）", PmmUnknown.InNewFile(expected, where), PmmUnknown.InNewFile(actual, where));
        }
    }

    /// <summary>Keys on the same frame belong together.</summary>
    private static void CompareTrack<T>(Found found, ImmutableArray<T> expected, ImmutableArray<T> actual, Action<Found, T, T> compare) where T : PmmKey
    {
        for (int e = 0, a = 0; e < expected.Length || a < actual.Length;)
        {
            var (first, second) = (e < expected.Length ? expected[e] : null, a < actual.Length ? actual[a] : null);
            if (second is null || (first is not null && first.Frame < second.Frame))
            {
                found.Add($"フレーム{first!.Frame} キーがない");
                e++;
            }
            else if (first is null || second.Frame < first.Frame)
            {
                found.Add($"フレーム{second.Frame} 余分なキー");
                a++;
            }
            else
            {
                var at = found.At($"フレーム{first.Frame}");
                compare(at, first, second);
                at.Same("選択", first.IsSelected, second.IsSelected);
                e++;
                a++;
            }
        }
    }

    private static void Each<T>(ImmutableArray<T> expected, ImmutableArray<T> actual, Action<int, T, T> compare)
    {
        for (var i = 0; i < Math.Min(expected.Length, actual.Length); i++)
        {
            compare(i, expected[i], actual[i]);
        }
    }

    /// <summary>The differences so far, and the place that is compared now.</summary>
    private sealed class Found
    {
        private readonly List<PmmDifference> _all;
        private readonly string _where;

        public Found()
            : this([], "")
        {
        }

        private Found(List<PmmDifference> all, string where) => (_all, _where) = (all, where);

        public Found At(string where) => new(_all, _where + where + " ");

        public void Add(string what, string expected = "", string actual = "") => _all.Add(new PmmDifference(_where + what, expected, actual));

        public void Same<T>(string what, T expected, T actual)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                Add(what, Says(expected), Says(actual));
            }
        }

        public void SameAll<T>(string what, ImmutableArray<T> expected, ImmutableArray<T> actual)
        {
            if (expected.AsSpan().SequenceEqual(actual.AsSpan(), EqualityComparer<T>.Default))
            {
                return;
            }

            var at = expected.AsSpan().CommonPrefixLength(actual.AsSpan(), EqualityComparer<T>.Default);
            Add(what, Item(expected), Item(actual));

            string Item(ImmutableArray<T> items) => $"{items.Length}個の{at + 1}番目が {(at < items.Length ? Says(items[at]) : "ない")}";
        }

        private static string Says<T>(T value) => string.Create(CultureInfo.InvariantCulture, $"{value}");

        public ImmutableArray<PmmDifference> ToImmutable() => [.. _all];
    }
}
