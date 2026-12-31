using System.Collections.Immutable;
using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The window as the place to edit in: menus, keys, panels, and that no change is lost. What it does when it plays stands in <see cref="PlayerFormTests"/>.</summary>
[Collection(GpuCollection.Name)]
public sealed partial class MainFormTests : IDisposable
{
    private const int QueryEnd = 0x11, EndSession = 0x16, Power = 0x218, Suspend = 4, Resume = 7;

    /// <summary>MMD's, read from its window, in its order; "-" is a line. The last menu is our own.</summary>
    private const string Menus = """
        ファイル(&F)|新規(&N)|開く(&O)|上書き保存(&S)|名前を付けて保存(&A)|-|AVIファイルに出力(&V)|画像ファイルに出力(&B)|-|ポーズデータ読込(&P)|ポーズデータ保存(&Q)|-|モーションデータ読込(&M)|モーションデータ保存(&L)|-|WAVファイル読込(&W)|ﾌﾚｰﾑ移動時WAVを鳴らす(&F)|WAVファイルを鳴らさない(&D)|-|ﾃﾞﾌｫﾙﾄﾌｫﾙﾀﾞを前回位置とする(&E)|-|終了(&X)
        編集(&D)|ボーン・カメラ数値入力(&O)|ボーン・カメラ角度0化(&Z)|-|不要ﾌﾚｰﾑ削除(&D)|-|ｶﾒﾗﾌﾚｰﾑすべて選択(&C)|照明ﾌﾚｰﾑすべて選択(&L)|ｾﾙﾌ影ﾌﾚｰﾑすべて選択(&S)|重力ﾌﾚｰﾑすべて選択(&V)|ｱｸｾｻﾘﾌﾚｰﾑすべて選択(&A)|-|ｶﾒﾗﾌﾚｰﾑ位置角度補正(&G)|-|ﾎﾞｰﾝﾌﾚｰﾑすべて選択(&N)|表情ﾌﾚｰﾑすべて選択(&E)|表示･IK･外親ﾌﾚｰﾑすべて選択(&M)|-|別ﾌﾚｰﾑへﾍﾟｰｽﾄ(Fｷｰ)|-|空ﾌﾚｰﾑ挿入(ﾎﾞｰﾝorｶﾒﾗ)(Iｷｰ)|列ﾌﾚｰﾑ削除(ﾎﾞｰﾝorｶﾒﾗ)(Kｷｰ)|空ﾌﾚｰﾑ挿入(表情or照明)(Uｷｰ)|列ﾌﾚｰﾑ削除(表情or照明)(Jｷｰ)|-|ﾎﾞｰﾝﾌﾚｰﾑ位置角度補正(Rｷｰ)|表情大きさ補正(&T)|-|ｾﾝﾀｰ位置ﾊﾞｲｱｽ付加(&B)
        表示(&V)|出力サイズ(&O)|-|別窓(&W)|別窓最前列表示(&F)|-|ﾓﾃﾞﾙ編集時ｶﾒﾗ･照明追従(&C)|-|情報表示(&D)|座標軸表示(&G)|-|地面影表示(&S)|地面影色設定(&X)|地面影色透明化(&T)|-|半透明化(Vｷｰ)|モデル非表示(&A)|-|エッジ太さ(&E)|エッジ色(&B)|-|アンチエイリアス(&H)|-|ミップマップ(異方性フィルタ)(&M)|-|セルフシャドウ表示(&P)|-|ワイヤーフレーム表示(&R)|-|フルスクリーン表示(Alt+Enter)|-|fps無制限|30fps制限|60fps制限|-|省エネモード
        背景(&B)|アクセサリ編集(&S)|モデル描画順(&O)|モデル計算順(&C)|-|背景黒化(&D)|-|背景AVIファイル読込(&L)|背景画像ファイル読込(&R)|-|背景AVI表示(&A)|背景画像表示(&P)|-|ｽｸﾘｰﾝ用ｷｬﾌﾟﾁｬOFF(&V)|ON･モード１(全画面) (&M)|ON･モード２(4:3比率) (&N)|ON･モード３(背景AVI) (&B)
        表情(&M)|リップフレーム全て削除|vsqによるリップシンク|リップフレーム時間シフト|-|目フレーム全て削除|まばたきランダム登録|-|まゆフレーム全て削除|-|全ての表情リセット|-|全ての表情フレーム登録(Hｷｰ)
        物理演算(&P)|オン/オフモード(&O)|常に演算(&E)|トレースモード(&T)|演算しない(&N)|-|再生時は常にオン/オフモードにする(&P)|-|剛体表示(&D)|-|重力設定(&G)|剛体位置初期化(&I)|-|床(&F)|-|物理影響ボーン選択(&B)|全ての物理ONフレーム(X印)選択(&X)|物理ON/OFFフレーム変換(&C)|ベイク(&K)|-|物理エンジンについて(&A)
        ﾓｰｼｮﾝｷｬﾌﾟﾁｬ(&K)|Kinect(&K)|-|ｷｬﾌﾟﾁｬ(&C)|-|左右反転(&R)|ﾛｽﾄﾎﾞｰﾝ初期化(&L)|赤人表示(&D)|-|oniﾌｧｲﾙ読込(&O)
        ヘルプ(&H)|English Mode(&E)|-|モデル拡張(&M)<英語名編集(&E)|ﾄｩｰﾝﾃｸｽﾁｬ変更(&T)|物理演算編集(&B)|-|拡張モデル保存(&P)>|-|ﾃｸｽﾁｬ読直し(&R)|-|ﾊﾞｰｼﾞｮﾝ情報(&I)
        MMEffect|エフェクト割当(&M)|-|エフェクト使用(&E)|自動更新(&O)|割当ファイル自動保存(&S)|-|全て更新(&R)|ログウインドウ(&L)|-|MMEffectのバージョン情報(&A)
        設定(&S)|MMDのフォルダー(&M)…|再生だけの画面(&P)
        """;

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _settings, _mmd;

    public MainFormTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _settings = Path.Combine(_folder.Path, "設定", "settings.json");
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        _mmd = Path.Combine(_folder.Path, "MMD");
    }

    public void Dispose() => _folder.Dispose();

    /// <summary>Beside the settings, so never that of the user.</summary>
    private string AutoSaves => Path.Combine(_folder.Path, "設定", "AutoSave");

    private string Project(string name = "a") => ProjectPlayTests.Write(_folder, name);

    private PlayerWindow Window(string? project = null, Action<PlayerWindow.Answers>? answers = null) => new(_gpu.Gpu, _settings, project, _mmd, answers: answers);

    /// <summary>With the first model to be worked on.</summary>
    private PlayerWindow Opened(string project)
    {
        var window = Window();
        window.Open(project);
        window.Do(form => form.Editor.Select(document => document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } }));
        return window;
    }

    /// <summary>The first bone of the first model, at another place. Nothing is registered.</summary>
    private static void MoveBone(PlayerWindow window, float x = 1) => window.Do(form => form.Editor.Do("ボーンの移動", document =>
        PoseEdits.SetBone(document, 0, 0, new Vector3(x, 0, 0), Quaternion.Identity)));

    internal static PmmDocument Read(string file) => PmmFiles.Read(File.ReadAllBytes(file), _ => null);

    private static float MovedTo(PmmDocument document) => document.Models[0].Now.Bones[0].Move.X;

    internal static string Title(PlayerWindow window) => window.Get(form => form.Text);

    [Fact]
    public void Menu_HasEveryItem()
    {
        using var window = Opened(Project());
        var expected = Menus.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal(expected, window.Get(form => form.Menu.Items.Cast<ToolStripMenuItem>().Select(menu => $"{menu.Text}|{Inside(menu)}").ToArray()));
        window.Do(form =>
        {
            // Each command has one item. What does nothing yet is grey and says so; what works says nothing.
            form.Menu.Show(form.Editor.Edit);
            var items = form.Menu.Items.Cast<ToolStripMenuItem>().SelectMany(All).Where(item => item.Tag is Command).ToArray();
            Assert.Equal(Enum.GetValues<Command>().TakeWhile(command => command != Command.Undo), items.Select(item => (Command)item.Tag!));
            Command[] works = [Command.New, Command.Open, Command.Save, Command.SaveAs, Command.Quit, Command.ChooseMmd, Command.PlaybackOnly, Command.About, Command.AboutPhysics];
            Assert.All(items, item =>
            {
                var command = (Command)item.Tag!;
                Assert.True(!works.Contains(command) || item.Enabled, $"{item.Text} is grey.");
                Assert.Equal(form.Commands.IsAttached(command), string.IsNullOrEmpty(item.ToolTipText));
                Assert.False(item.Enabled && !form.Commands.IsAttached(command), $"{item.Text} does nothing.");
            });
            Assert.True(form.Menu.ItemOf(Command.EnglishMode).Enabled);
            Assert.Contains("Kinect", form.Menu.ItemOf(Command.KinectFile).ToolTipText);
            Assert.False(form.Menu.ItemOf(Command.EditPhysics).Enabled);
            Assert.All(["対応しません", "剛体", "ジョイント", "PMXエディター"], part => Assert.Contains(part, form.Menu.ItemOf(Command.EditPhysics).ToolTipText));

            // What the project says is marked: a new one of the tests has 60 fps.
            Assert.Equal((true, false), (form.Menu.ItemOf(Command.Rate60).Checked, form.Menu.ItemOf(Command.Rate30).Checked));
        });

        static string Inside(ToolStripMenuItem menu) => string.Join('|', menu.DropDownItems.Cast<ToolStripItem>().Select(item =>
            item is ToolStripMenuItem { HasDropDownItems: true } inner ? $"{inner.Text}<{Inside(inner)}>" : item is ToolStripSeparator ? "-" : item.Text));

        static IEnumerable<ToolStripMenuItem> All(ToolStripMenuItem item) => item.DropDownItems.OfType<ToolStripMenuItem>().SelectMany(All).Prepend(item);
    }

    [Fact]
    public void Title_SaysWhatIsNotSaved()
    {
        var file = Project();
        using var window = Opened(file);
        Assert.Equal("a.pmm - FacetStage", Title(window));
        MoveBone(window);
        Assert.Equal("*a.pmm - FacetStage", Title(window));
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        Assert.Equal("a.pmm - FacetStage", Title(window));
        window.Press(form => form.Picture, Keys.Control | Keys.Y);
        window.Press(form => form.Picture, Keys.Control | Keys.S);
        Assert.Equal(("a.pmm - FacetStage", 1), (Title(window), MovedTo(Read(file))));

        // To go to another frame is no change.
        window.Press(form => form.Picture, Keys.Right);
        Assert.Equal("a.pmm - FacetStage", Title(window));
        Assert.Empty(window.Dialogs.Said);
    }

    [Theory]
    [InlineData(nameof(SaveAnswer.Save))]
    [InlineData(nameof(SaveAnswer.Discard))]
    [InlineData(nameof(SaveAnswer.Cancel))]
    public void Close_Changed_Asks(string how)
    {
        var answer = Enum.Parse<SaveAnswer>(how);
        var file = Project();
        var before = File.ReadAllBytes(file);
        using var window = Opened(file);
        MoveBone(window);

        // A shutdown that did not come has left a copy on the disk. It must go with the changes.
        window.Tell(QueryEnd, 0);
        window.Tell(EndSession, 0);
        Assert.Single(Directory.GetFiles(AutoSaves, "*.pmm", SearchOption.AllDirectories));
        window.Dialogs.Save = answer;
        if (answer == SaveAnswer.Cancel)
        {
            Assert.False(window.TryClose());
            window.WaitForPictures(3);
            Assert.Equal("*a.pmm - FacetStage", Title(window));
            window.Dialogs.Save = SaveAnswer.Discard;
        }

        window.Close();
        Assert.Equal("保存しますか a.pmm", window.Dialogs.Said[0]);
        Assert.Equal(answer != SaveAnswer.Save, before.AsSpan().SequenceEqual(File.ReadAllBytes(file)));
        Assert.Equal(answer == SaveAnswer.Save ? 1 : 0, MovedTo(Read(file)));

        // And nobody is asked about it the next time.
        using var next = Window();
        Assert.Empty(next.Dialogs.Said);
    }

    [Fact]
    public void Close_Unchanged_AsksNothing()
    {
        using var window = Opened(Project());
        window.Press(form => form.Picture, Keys.Right);
        window.Close();
        Assert.Empty(window.Dialogs.Said);
    }

    [Fact]
    public void Close_SaveFails_StaysOpen()
    {
        var file = Project();
        using var window = Opened(file);
        MoveBone(window);
        window.Dialogs.Save = SaveAnswer.Save;
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(window.TryClose());
            Assert.Contains("保存できませんでした", window.Get(form => form.Notice.Message));
            Assert.Equal("*a.pmm - FacetStage", Title(window));
            window.WaitForPictures(3);
        }

        window.Close();
        Assert.Equal(1, MovedTo(Read(file)));
    }

    /// <summary>However another project comes, it takes the place of the present one only when the user wants that.</summary>
    [Theory]
    [InlineData("drop")]
    [InlineData("open")]
    [InlineData("new")]
    public void Drop_Changed_Asks(string how)
    {
        var (file, other) = (Project(), Project("b"));
        using var window = Opened(file);
        MoveBone(window);
        window.Dialogs.Project = other;
        window.Dialogs.Save = SaveAnswer.Cancel;
        Come();
        window.WaitUntil(_ => window.Dialogs.Said.Count == 1);
        window.WaitForPictures(3);
        Assert.Equal(("*a.pmm - FacetStage", false), window.Get(form => (form.Text, form.Notice.IsWaiting)));

        window.Dialogs.Save = SaveAnswer.Save;
        Come();
        var name = how == "new" ? "新しい作品" : "b.pmm";
        window.WaitUntil(form => form.Text == $"{name} - FacetStage" && !form.Notice.IsWaiting);
        Assert.Equal(1, MovedTo(Read(file)));
        Assert.Equal(["保存しますか a.pmm", "保存しますか a.pmm"], window.Dialogs.Said);

        void Come()
        {
            if (how == "drop")
            {
                window.Drop(other);
            }
            else
            {
                window.Run(how == "new" ? Command.New : Command.Open);
            }
        }
    }

    /// <summary>The other project cannot be opened: the present one is still there with its changes, though the user did not want to save them.</summary>
    [Fact]
    public void Discarded_ButTheOtherOneFails_ChangesAreStillThere()
    {
        using var window = Opened(Project());
        MoveBone(window);
        window.Drop(_folder.Write("x.pmm", [1, 2, 3]));
        window.WaitUntil(form => form.Notice.Message.Contains("開けませんでした"));
        Assert.Equal("*a.pmm - FacetStage", Title(window));
        Assert.Equal(1, window.Get(form => MovedTo(form.Editor.Edit!.Document)));
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        Assert.Equal("a.pmm - FacetStage", Title(window));
    }

    [Fact]
    public void New_IsEmpty_AndGetsItsNameWhenSaved()
    {
        using var window = Window();
        window.Run(Command.New);
        window.WaitUntil(form => form.Text == "新しい作品 - FacetStage" && !form.Notice.IsWaiting);
        window.WaitForPictures(3);
        window.Press(form => form.Picture, Keys.Control | Keys.S);
        Assert.Contains("新しい作品", window.Dialogs.ProposedName);
        Assert.Equal("新しい作品 - FacetStage", Title(window));
        window.Dialogs.SaveAs = Path.Combine(_folder.Path, "neu.pmm");
        window.Press(form => form.Picture, Keys.Control | Keys.S);
        Assert.Equal("neu.pmm - FacetStage", Title(window));
        Assert.Empty(PmmCompare.Differences(ModelEdits.NewProject(), Read(window.Dialogs.SaveAs)));
    }

    [Fact]
    public void SaveAs_GoesOnWithTheNewFile()
    {
        var file = Project();
        var before = File.ReadAllBytes(file);
        using var window = Opened(file);
        MoveBone(window);
        window.Dialogs.SaveAs = Path.Combine(_folder.Path, "neu.pmm");
        window.Run(Command.SaveAs);
        Assert.Equal("neu.pmm - FacetStage", Title(window));
        MoveBone(window, 2);
        window.Run(Command.Save);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Equal(2, MovedTo(Read(window.Dialogs.SaveAs)));
        window.Close();
        Assert.Empty(window.Dialogs.Said);
    }

    /// <summary>Another program has written the file: the user decides, and without a yes nothing happens to it.</summary>
    [Fact]
    public void Save_ChangedOutside_Asks()
    {
        var file = Project();
        using var window = Opened(file);
        MoveBone(window);
        File.WriteAllBytes(file, [.. File.ReadAllBytes(file), 0]);
        var outside = File.ReadAllBytes(file);
        window.Run(Command.Save);
        Assert.Contains("別のプログラムが書き換えています", Assert.Single(window.Dialogs.Said));
        Assert.Equal(outside, File.ReadAllBytes(file));
        Assert.Equal("*a.pmm - FacetStage", Title(window));
        window.Dialogs.Yes = true;
        window.Run(Command.Save);
        Assert.Equal(("a.pmm - FacetStage", 1), (Title(window), MovedTo(Read(file))));
    }

    /// <summary>In the old format nothing older than MMD 9 is left after saving.</summary>
    [Fact]
    public void Save_OverTheOldFormat_Asks()
    {
        var file = Project();
        var bytes = File.ReadAllBytes(file);
        "1"u8.CopyTo(bytes.AsSpan(23));
        Assert.Equal((byte)'1', bytes[23]);
        using var window = Opened(file);
        File.WriteAllBytes(file, bytes);
        MoveBone(window);
        window.Run(Command.Save);
        Assert.Contains("古いMMDの形式", window.Dialogs.Said[0]);
        Assert.Equal(bytes, File.ReadAllBytes(file));
    }

    /// <summary>What the window shows is saved without being a change: frame, panels and the range that is played.</summary>
    [Fact]
    public void Panels_OpenStateIsSaved()
    {
        var file = Project();
        using (var window = Opened(file))
        {
            window.Do(form =>
            {
                Assert.All(form.Panels.Boxes, box => Assert.True(box.IsOpen, box.Kind.ToString()));

                // Only these six have the button in MMD.
                Assert.Equal([PanelKind.Camera, PanelKind.Light, PanelKind.Shadow, PanelKind.Accessory, PanelKind.Bone, PanelKind.Morph],
                    form.Panels.Boxes.Where(box => box.CanFold).Select(box => box.Kind));
                var (bone, wide) = (form.Panels[PanelKind.Bone], form.Panels[PanelKind.Bone].Width);
                bone.FoldButton.PerformClick();
                form.Panels[PanelKind.Light].Fold(true);
                Assert.True(!bone.IsOpen && bone.Width < wide / 2);
                form.Bar.Repeats.Checked = true;
            });
            Assert.Equal("a.pmm - FacetStage", Title(window));
            for (var i = 0; i < 3; i++)
            {
                window.Press(form => form.Picture, Keys.Right);
            }

            window.Run(Command.Save);
        }

        var saved = Read(file);
        Assert.Equal([true, false, true, false, true, true], saved.View.OpenPanels);
        Assert.Equal((3, true, 0), (saved.Settings.CurrentFrame, saved.Settings.Repeats, saved.Settings.PlayTo));
        using var next = Opened(file);
        Assert.Equal([PanelKind.Light, PanelKind.Bone], next.Get(form => form.Panels.Boxes.Where(box => !box.IsOpen).Select(box => box.Kind).ToArray()));
        Assert.Equal(3, next.Playback.Frame);
    }

    /// <summary>Nothing lies on something else, every text has its room, and all parts are where MMD has them: rows on the left, the picture on the right, panels below.</summary>
    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void Layout_FitsAtEveryScaling(int dpi)
    {
        using var window = Opened(Project());
        foreach (var isCamera in new[] { false, true })
        {
            window.Do(form =>
            {
                form.Editor.Select(document => document with { View = document.View with { IsEditingCamera = isCamera } });
                form.Rescale(dpi);
            });

            // Wider first: what stood far to the right must leave no bar behind.
            window.ResizeBeyondTheScreen(1500 * dpi / 96, 900 * dpi / 96);
            window.ResizeBeyondTheScreen(1290 * dpi / 96, 900 * dpi / 96);
            window.Do(form =>
            {
                Assert.Equal(new Size(1290 * dpi / 96, 900 * dpi / 96), form.ClientSize);
                var stage = form.Picture.Parent!;
                Assert.True(form.Side.Right <= stage.Left && stage.Bottom <= form.Panels.Top && form.Panels.Bottom <= form.Bar.Top, $"{form.Side.Bounds} {stage.Bounds} {form.Panels.Bounds}");
                Assert.True(stage.Width > form.ClientSize.Width / 2 && stage.Height > form.ClientSize.Height / 2, $"{stage.Size}");
                PanelKind[] order = isCamera
                    ? [PanelKind.Curve, PanelKind.Model, PanelKind.Camera, PanelKind.Light, PanelKind.Shadow, PanelKind.Accessory, PanelKind.View]
                    : [PanelKind.Curve, PanelKind.Model, PanelKind.Bone, PanelKind.Morph, PanelKind.View];
                var shown = form.Panels.Boxes.Where(box => box.Visible).OrderBy(box => box.Left).ToArray();
                Assert.Equal(order, shown.Select(box => box.Kind));
                Assert.All(shown, box => Assert.True(form.Panels.RectangleToClient(box.RectangleToScreen(box.ClientRectangle)) is var place && form.Panels.ClientRectangle.Contains(place), $"{box.Kind}"));
                Assert.False(form.Panels.HorizontalScroll.Visible || form.Panels.VerticalScroll.Visible || form.Side.VerticalScroll.Visible || form.Values.HorizontalScroll.Visible || form.Values.VerticalScroll.Visible);
                Check(form.Side);
                Check(form.Head);
                Check(form.Values);
                Check(form.Panels);
            });
        }
    }

    internal static void Check(Control parent)
    {
        var parts = parent.Controls.Cast<Control>().Where(part => part.Visible).ToArray();
        foreach (var part in parts)
        {
            Assert.All(parts, other => Assert.True(other == part || !other.Bounds.IntersectsWith(part.Bounds), $"{part.Name}{part.Text} {part.Bounds} lies on {other.Name}{other.Text} {other.Bounds}"));
            if (part is Label or ButtonBase && part.Text.Length > 0)
            {
                var needs = TextRenderer.MeasureText(part.Text, part.Font);
                Assert.True(needs.Width <= part.Width + 1 && needs.Height <= part.Height + 1, $"{part.Text} needs {needs}, has {part.Size}");
            }

            Check(part);
        }
    }

    /// <summary>Also folded, at every width, the row scrolls to each panel and to each part of it.</summary>
    [Theory]
    [InlineData(1279)]
    [InlineData(800)]
    [InlineData(480)]
    public void NarrowScreen_ReachesEverything(int width)
    {
        using var window = Opened(Project());
        window.Resize(width, 640);
        foreach (var isCamera in new[] { false, true })
        {
            window.Do(form =>
            {
                form.Editor.Select(document => document with { View = document.View with { IsEditingCamera = isCamera } });
                form.PerformLayout();
                foreach (var part in form.Panels.Boxes.Where(box => box.Visible).Cast<Control>().Append(form.Side.LastButton).Append(form.Head.GoButton).Append(form.Values.ModeButton)
                    .Concat(isCamera ? [] : form.Values.Place.Concat(form.Values.Angle)))
                {
                    var scroller = part.Parent;
                    while (scroller is not (null or ScrollableControl { AutoScroll: true }))
                    {
                        scroller = scroller.Parent;
                    }

                    foreach (var edge in new[] { 0, part.Width - 1 })
                    {
                        (scroller as ScrollableControl)?.ScrollControlIntoView(part);
                        if (scroller is ScrollableControl { HorizontalScroll.Visible: true } scrolled)
                        {
                            var left = scrolled.RectangleToClient(part.RectangleToScreen(new Rectangle(edge, 0, 1, 1))).X - scrolled.AutoScrollPosition.X;
                            scrolled.AutoScrollPosition = new Point(Math.Max(left - 10, 0), 0);
                        }

                        var place = form.RectangleToClient(part.RectangleToScreen(new Rectangle(edge, 0, 1, 1)));
                        Assert.True(place.X >= 0 && place.X < form.ClientSize.Width, $"{part.Name}{part.Text} at {place}");
                    }
                }
            });
        }
    }

    [Fact]
    public void Undo_ByButtonAndKey_NamesTheStep()
    {
        using var window = Opened(Project());
        Assert.Equal((false, false), window.Get(form => (form.Side.UndoButton.Enabled, form.Side.RedoButton.Enabled)));
        MoveBone(window);
        Assert.Equal((true, false), window.Get(form => (form.Side.UndoButton.Enabled, form.Side.RedoButton.Enabled)));
        Assert.Contains("ボーンの移動", window.Get(form => form.Side.UndoTip));
        window.Do(form => form.Side.UndoButton.PerformClick());
        Assert.Equal((0, false, true), window.Get(form => (MovedTo(form.Editor.Edit!.Document), form.Side.UndoButton.Enabled, form.Side.RedoButton.Enabled)));
        window.Do(form => form.Side.RedoButton.PerformClick());
        window.WaitForPictures(3);
        Assert.Equal(1, window.Get(form => MovedTo(form.Editor.Edit!.Document)));
    }

    /// <summary>All ways to another frame lead there: the picture, the boxes and the project have the same one.</summary>
    [Fact]
    public void Frames_ByKeysButtonsAndBoxes()
    {
        using var window = Opened(Project());
        window.Press(form => form.Picture, Keys.Right);
        window.Press(form => form.Picture, Keys.Right, isRepeated: true);
        Is(2);
        window.Press(form => form.Picture, Keys.Left);
        Is(1);
        window.Press(form => form.Picture, Keys.Control | Keys.Right);
        Is(9000);
        window.Press(form => form.Picture, Keys.Control | Keys.Left);
        Is(0);
        window.Press(form => form.Picture, Keys.Left);
        Is(0);
        window.Do(form => form.Side.LastButton.PerformClick());
        Is(9000);
        window.Do(form => form.Side.FirstButton.PerformClick());
        Is(0);
        window.Type(form => form.Side.FrameBox, "123");
        window.Press(form => form.Side.FrameBox, Keys.Enter);
        Is(123);
        window.Press(form => form.Bar.Slider, Keys.Right);
        Is(124);

        // ｾｯﾄ keeps the frame, Go and the key G lead back.
        window.Do(form => form.Head.KeepButton.PerformClick());
        window.Press(form => form.Picture, Keys.Control | Keys.Left);
        window.Press(form => form.Picture, Keys.G);
        Is(124);
        Assert.Equal(124, window.Get(form => (int)form.Head.KeptBox.Value));

        void Is(int frame)
        {
            Assert.Equal((frame, frame), window.Get(form => ((int)form.Session.Playback!.Frame, form.Editor.Edit!.Frame)));
            window.WaitUntil(form => form.Side.FrameBox.Value == frame && form.Bar.FrameBox.Value == frame);
        }
    }

    /// <summary>What was changed and not registered stays while the film plays and comes back to its frame; at another frame it is gone, and undo brings it back.</summary>
    [Fact]
    public void Playing_ComesBackToTheUnregisteredPose()
    {
        using var window = Opened(Project());
        MoveBone(window);
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(5);

        // While it plays there is nothing to edit.
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        window.Press(form => form.Picture, Keys.Right);
        Assert.True(window.Playback.IsPlaying);
        window.Press(form => form.Picture, Keys.P);
        Assert.Equal((0, 1), window.Get(form => (form.Editor.Edit!.Frame, MovedTo(form.Editor.Edit!.Document))));
        window.Press(form => form.Picture, Keys.Right);
        Assert.Equal(0, window.Get(form => MovedTo(form.Editor.Edit!.Document)));
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        Assert.Equal((0, 0, 1), window.Get(form => (form.Editor.Edit!.Frame, (int)form.Session.Playback!.Frame, MovedTo(form.Editor.Edit!.Document))));
    }

    /// <summary>A later key makes the film longer, as long as the user has not set its end.</summary>
    [Fact]
    public void Range_FollowsTheEdits()
    {
        using var window = Opened(Project());
        Register(9500);
        window.WaitUntil(form => form.Session.Playback!.Range.Last == 9500);
        window.WaitUntil(form => form.Bar.LastBox.Value == 9500);
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        window.WaitUntil(form => form.Bar.LastBox.Value == 9000);
        window.Type(form => form.Bar.LastBox, "50");
        window.Press(form => form.Bar.LastBox, Keys.Enter);
        Register(9600);
        window.WaitForPictures(3);
        Assert.Equal(50, window.Playback.Range.Last);

        void Register(int frame) => window.Do(form =>
            form.Editor.Do("登録", document => KeyEdits.Register(document, [new TrackRef(TrackKind.Bone, 0, 0)], frame, EditProjects.Usual)));
    }

    /// <summary>The Enter key that closed a small window is still held down when the main window has the keys again: it comes as a repeat, and must not register.</summary>
    [Fact]
    public void DialogEnter_DoesNotRegister()
    {
        using var window = Opened(Project());
        MoveBone(window);
        window.Do(form => form.Editor.Select(document => EditProjects.WithModel(document, 0, model => model with
        {
            Now = model.Now with { Bones = model.Now.Bones.SetItem(0, model.Now.Bones[0] with { IsSelected = true }) },
        }) with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } }));
        window.Press(form => form.Picture, Keys.Enter, isRepeated: true);
        Assert.Equal(0, RegisteredAt0());
        window.Press(form => form.Picture, Keys.Enter);
        Assert.Equal(1, RegisteredAt0());

        // On a button Enter means the button.
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        window.Press(form => form.Side.FirstButton, Keys.Enter);
        Assert.Equal(0, RegisteredAt0());

        float RegisteredAt0() => window.Get(form => form.Editor.Edit!.Document.Models[0].Bones[0][0].Move.X);
    }

    /// <summary>By the place of the key, as the Japanese input says no more; also when the user writes in a box this belongs to the box.</summary>
    [Fact]
    public void ImeOn_ShortcutWorks()
    {
        const int p = 0x19, right = 0x14D, g = 0x22, enter = 0x1C;
        using var window = Opened(Project());
        window.PressWithIme(form => form.Picture, p);
        Assert.True(window.Playback.IsPlaying);
        window.PressWithIme(form => form.Picture, p);
        Assert.False(window.Playback.IsPlaying);
        window.PressWithIme(form => form.Picture, right);
        Assert.Equal(1, window.Get(form => form.Editor.Edit!.Frame));

        // In a box the same keys are of the box.
        SelectBone(window);
        window.Do(form => form.Head.KeptBox.Show(5));
        var before = window.Get(form => form.Editor.Edit!.Document);
        Assert.All(new[] { right, g, enter }, scan =>
        {
            window.PressWithIme(form => form.Side.FrameBox, scan);
            Assert.Same(before, window.Get(form => form.Editor.Edit!.Document));
        });
    }

    /// <summary>Somebody works at the PC while the tests run.</summary>
    [Theory]
    [InlineData(Keys.ControlKey)]
    [InlineData(Keys.ShiftKey)]
    public void KeysHeldByTheUser_DoNotReachTheTest(Keys held)
    {
        using var window = Opened(Project());
        window.Hold(held);
        window.Press(form => form.Picture, Keys.Right);
        Assert.Equal(1, window.Playback.Frame);
    }

    [Fact]
    public void Tab_ChoosesTheModel_OrMovesTheFocus()
    {
        using var window = Opened(TwoModels());
        window.Do(form => form.Editor.Select(document => document with { View = document.View with { IsEditingCamera = true } }));
        window.Press(form => form.Picture, Keys.Tab);
        Assert.Equal((false, 0), Mode());
        window.Press(form => form.Picture, Keys.Shift | Keys.Tab);
        Assert.Equal((true, 0), Mode());

        // ろ does what the Tab key does.
        Select(1);
        window.Press(form => form.Picture, Keys.OemBackslash);
        Assert.Equal((true, 1), Mode());
        window.Press(form => form.Picture, Keys.OemBackslash);
        Assert.Equal((false, 0), Mode());
        window.Press(form => form.Picture, Keys.Shift | Keys.OemBackslash);
        Assert.True(Mode().IsCamera);
        window.Do(form => form.Values.ModeButton.PerformClick());
        Assert.Equal((false, 0), Mode());
        Assert.Equal("two.pmm - FacetStage", Title(window));

        // Between the boxes it leads to the next one, as everywhere in Windows.
        window.Press(form => form.Bar.FirstBox, Keys.Tab);
        Assert.Equal((false, 0), Mode());

        void Select(int model) => window.Do(form =>
            form.Editor.Select(document => document with { View = document.View with { IsEditingCamera = false, SelectedModel = (byte)model } }));

        (bool IsCamera, int Model) Mode() => window.Get(form => (form.Editor.Edit!.Document.View.IsEditingCamera, (int)form.Editor.Edit!.Document.View.SelectedModel));
    }

    /// <summary>The PC goes to sleep while the film plays, and the clock goes on.</summary>
    [Theory]
    [InlineData(Suspend)]
    [InlineData(Resume)]
    public void Resume_StandsStill(int message)
    {
        using var window = Opened(Project());
        Assert.False(window.ScreenIsKeptOn);
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(10);
        window.WaitUntil(_ => window.ScreenIsKeptOn);
        window.Tell(Power, message);
        var frame = window.Playback.Frame;
        Assert.True(!window.Playback.IsPlaying && frame > 0);
        window.WaitForPictures(5);
        Assert.Equal((frame, false), (window.Playback.Frame, window.ScreenIsKeptOn));
        Assert.Equal(frame, window.Get(form => form.Editor.Edit!.Frame));
        window.Press(form => form.Picture, Keys.P);
        Assert.True(window.Playback.IsPlaying);
    }

    /// <summary>Windows ends the program: nobody is asked, and nothing is lost. When it does not end after all, the window goes on.</summary>
    [Fact]
    public void Shutdown_KeepsTheChanges()
    {
        var file = Project();
        using (var window = Opened(file))
        {
            MoveBone(window, 5);
            Assert.Equal(1, window.Tell(QueryEnd, 0));
            Assert.Single(Directory.GetFiles(AutoSaves, "*.pmm", SearchOption.AllDirectories));
            window.Tell(EndSession, 0);
            window.WaitForPictures(3);
            Assert.Equal("*a.pmm - FacetStage", Title(window));
            MoveBone(window, 6);
            Assert.Equal(1, window.Tell(QueryEnd, 0));
            window.Tell(EndSession, 1);
            window.WaitForEnd();
            Assert.Empty(window.Dialogs.Said);
        }

        Assert.Equal(0, MovedTo(Read(file)));
        using var next = Window(answers: answers => answers.LostWork = LostWorkAnswer.Restore);
        next.WaitUntil(form => form.Text == "*a.pmm - FacetStage" && !form.Notice.IsWaiting);
        Assert.Equal(6, next.Get(form => MovedTo(form.Editor.Edit!.Document)));
        next.Run(Command.Save);
        Assert.Equal(("a.pmm - FacetStage", 6), (Title(next), MovedTo(Read(file))));
        next.Close();
        using var last = Window();
        Assert.Empty(last.Dialogs.Said);
    }

    /// <summary>As a program that was ended by force: its copy stays.</summary>
    private void LeaveWork(string file, float x)
    {
        using var auto = new AutoSave(AutoSaves, TimeSpan.FromMinutes(5), TimeProvider.System);
        auto.Offer(file, EditProjects.WithModel(Read(file), 0, model => model with
        {
            Now = model.Now with { Bones = model.Now.Bones.SetItem(0, model.Now.Bones[0] with { Move = new Vector3(x, 0, 0), IsEdited = true }) },
        }), null);
        auto.WriteNow();
    }

    /// <summary>
    /// After a crash there is usually work to bring back too, and the user can have opened another project just now: that the program was ended by an error stays to be read beside all else
    /// that there is to say, until he has put it away.
    /// </summary>
    [Fact]
    public void Crash_IsSaidUntilItIsPutAway()
    {
        const string crash = "前回は、思わぬ問題が起きて終了しました。";
        var (file, other) = (Project(), Project("b"));
        LeaveWork(file, 3);
        new PlayerSettings(_settings).Errors.WriteLast(new InvalidOperationException("x"));
        using var window = Window(other, answers => answers.LostWork = LostWorkAnswer.Restore);
        window.WaitUntil(form => form.Text == "*a.pmm - FacetStage" && !form.Notice.IsWaiting && form.Notice.Message.Contains("b.pmm"));
        Assert.Contains(crash, Message());
        window.Do(form => form.Editor.Do("x", (PmmDocument _) => throw new EditException("だめ。")));
        Assert.Equal((true, true), (Message().Contains("だめ。"), Message().Contains(crash)));

        // Another project comes, whose own notice stands there meanwhile.
        window.Dialogs.Save = SaveAnswer.Discard;
        window.Do(form => _ = form.Open(other));
        window.WaitUntil(form => form.Text == "b.pmm - FacetStage" && !form.Notice.IsWaiting);
        Assert.Contains(crash, Message());
        window.Do(form => form.Notice.Button.PerformClick());
        Assert.Equal("", Message());
        window.Do(form => form.Editor.Do("x", (PmmDocument _) => throw new EditException("だめ。")));
        Assert.Equal("だめ。", Message());

        string Message() => window.Get(form => form.Notice.Message);
    }

    /// <summary>後で: it is asked again the next time. 消す: never again.</summary>
    [Fact]
    public void LostWork_LaterAndDiscard()
    {
        var file = Project();
        LeaveWork(file, 3);
        using (var window = Window(answers: answers => answers.LostWork = LostWorkAnswer.Later))
        {
            Assert.Equal("自動保存 " + file, Assert.Single(window.Dialogs.Said));
            Assert.Equal("FacetStage", Title(window));
        }

        using (var window = Window(answers: answers => answers.LostWork = LostWorkAnswer.Discard))
        {
            Assert.Single(window.Dialogs.Said);
        }

        using (var window = Window())
        {
            Assert.Empty(window.Dialogs.Said);
        }

        Assert.Equal(0, MovedTo(Read(file)));
    }

    /// <summary>Brought back, and the program ends without an answer: the copy is still there. The project was written later than the copy: that is said before it is overwritten.</summary>
    [Fact]
    public void LostWork_Restored_StaysUntilItIsSaved()
    {
        var file = Project();
        LeaveWork(file, 3);
        File.SetLastWriteTime(file, DateTime.Now.AddHours(1));
        using (var window = Restored())
        {
            window.Dialogs.Save = SaveAnswer.Cancel;
            Assert.False(window.TryClose());
            Assert.Equal("保存しますか a.pmm（自動保存も消える）", window.Dialogs.Said[^1]);

            // Now as if the PC stopped: nobody has decided anything about it.
            window.Tell(EndSession, 1);
            window.WaitForEnd();
        }

        using (var window = Restored())
        {
            window.Run(Command.Save);
            Assert.Contains("自動保存より後に書き換えられています", window.Dialogs.Said[^1]);
            Assert.Equal(("*a.pmm - FacetStage", 0), (Title(window), MovedTo(Read(file))));
            window.Dialogs.Yes = true;
            window.Run(Command.Save);
            Assert.Equal(("a.pmm - FacetStage", 3), (Title(window), MovedTo(Read(file))));
        }

        using var last = Window();
        Assert.Empty(last.Dialogs.Said);

        PlayerWindow Restored()
        {
            var window = Window(answers: answers => answers.LostWork = LostWorkAnswer.Restore);
            window.WaitUntil(form => form.Text == "*a.pmm - FacetStage" && !form.Notice.IsWaiting);
            return window;
        }
    }

    /// <summary>The PC stopped between the two steps of saving, so that only the version from before has its name.</summary>
    [Fact]
    public void OnlyTheBackup_IsOffered()
    {
        var file = Project();
        File.Move(file, file + ".bak");
        using var window = Window();
        window.Do(form => _ = form.Open(file));
        window.WaitUntil(form => form.Notice.Message.Contains("がありません"));
        Assert.Contains(".bak", Assert.Single(window.Dialogs.Said));
        window.Dialogs.Yes = true;
        window.Do(form => _ = form.Open(file));
        window.WaitUntil(form => form.Text == "*a.pmm - FacetStage" && !form.Notice.IsWaiting);
        window.Run(Command.Save);
        Assert.Equal((true, "a.pmm - FacetStage"), (File.Exists(file), Title(window)));
    }

    /// <summary>The drawing fails: the picture is gone, the changes are not, and can still be saved.</summary>
    [Fact]
    public void FaultInAPicture_KeepsTheChanges()
    {
        var file = Project();
        using var window = Opened(file);
        MoveBone(window);
        window.AtNextPicture((_, _) => throw new InvalidOperationException("Sequence contains no elements"));
        window.WaitUntil(form => form.StartText.Length > 0);
        Assert.Contains("保存", window.Get(form => form.StartText));
        Assert.Equal("*a.pmm - FacetStage", Title(window));
        window.Run(Command.Save);
        Assert.Equal(1, MovedTo(Read(file)));
        window.Close();
        Assert.Empty(window.Dialogs.Said);
    }

    /// <summary>As in stage 2: nothing but the picture and its controls, and no key changes anything.</summary>
    [Fact]
    public void PlaybackOnly_ShowsNoPanels()
    {
        using var window = Opened(Project());
        var before = window.Get(form => form.Picture.Width);
        window.Run(Command.PlaybackOnly);
        Assert.True(window.Get(form => !form.Side.Visible && !form.Panels.Visible && !form.Head.Visible && !form.Values.Visible && form.Picture.Width > before));
        window.Press(form => form.Picture, Keys.Tab);
        window.Press(form => form.Picture, Keys.P);
        Assert.True(window.Playback.IsPlaying);
        window.Press(form => form.Picture, Keys.P);
        window.Press(form => form.Picture, Keys.Escape);
        Assert.Equal((true, before), window.Get(form => (form.Panels.Visible, form.Picture.Width)));
    }
}
