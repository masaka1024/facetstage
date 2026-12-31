using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.PanelTests;

namespace FacetStage.Tests;

/// <summary>Motions, poses and sounds from files and into files, dropped files, and reading textures and effects again: by the commands of the window and with its real drawing.</summary>
[Collection(GpuCollection.Name)]
public sealed class FileWindowTests : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public FileWindowTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        foreach (var kind in new[] { "Motion", "Pose", "Wave" })
        {
            Directory.CreateDirectory(Path.Combine(_folder.Path, "MMD", "UserFile", kind));
        }
    }

    public void Dispose() => _folder.Dispose();

    private string In(string name) => Path.Combine(_folder.Path, name);

    private PlayerWindow Opened(string? effect = null, bool worksOnModel = true)
    {
        var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        window.Open(ProjectPlayTests.Write(_folder, "a", effect, hasSound: false));
        window.Do(form => form.Editor.WorkOn(worksOnModel ? 0 : null));
        return window;
    }

    private static void Ready(PlayerWindow window)
    {
        window.WaitUntil(form => !form.Editor.IsReading && !form.Notice.Message.Contains("読み込んでいます"));
        window.WaitForPictures(2);
    }

    private static void Load(PlayerWindow window, string? file, Command command)
    {
        window.Dialogs.File = file;
        Assert.True(CanRun(window, command), $"{command} is grey.");
        window.Run(command);
        Ready(window);
    }

    private static bool CanRun(PlayerWindow window, Command command) => window.Get(form => form.Commands.CanRun(command));

    private static bool IsOn(PlayerWindow window, Command command) => window.Get(form => form.Menu.IsOn(command, form.Editor.Edit?.Document));

    private static string Notice(PlayerWindow window) => window.Get(form => form.Notice.Message);

    private static (string? Undo, bool IsChanged) Steps(PlayerWindow window) => window.Get(form => (form.Editor.Edit!.UndoName, form.Editor.Edit.IsChanged));

    /// <summary>One bone with two keys.</summary>
    private string Motion(string name, string bone, string? model = null, int frames = 5)
    {
        var straight = new KeyCurve(20, 20, 107, 107);
        var curves = KeyCurves.ToVmdBone([straight, straight, straight, straight], false);
        var keys = new[] { 0, frames }.Select(frame => new VmdBoneKey(frame, new Vector3(0, frame, 0), Quaternion.Identity, curves));
        return Write(name, stream => VmdWriter.Write(stream, new VmdData
        {
            ModelName = model ?? ModelLoader.Load(In("a.pmx")).Name, Bones = [new(VmdName.ToWrite(bone, VmdName.TrackSize), [.. keys])], Morphs = [], Camera = [], Light = [], SelfShadow = [], Display = [], Warnings = [],
        }));
    }

    private string CameraMotion(string name) => Write(name, stream => VmdWriter.Write(stream, new VmdData
    {
        ModelName = "カメラ・照明", Bones = [], Morphs = [], Camera = [], Light = [new VmdLightKey(0, Vector3.One, Vector3.UnitX)], SelfShadow = [], Display = [], Warnings = [],
    }));

    private string Pose(string name, string bone) =>
        Write(name, stream => VpdWriter.Write(stream, new VpdData("a.osm", [new VpdBone(bone, new Vector3(1, 2, 3), Quaternion.Identity)], [])));

    private string Write(string name, Action<Stream> write)
    {
        using var stream = new MemoryStream();
        write(stream);
        return _folder.Write(name, stream.ToArray());
    }

    private static string FirstBone(PlayerWindow window) => Document(window).Models[0].BoneNames[0].Text;

    private static int[] KeysOf(PlayerWindow window, int model = 0) => [.. Document(window).Models[model].Bones[0].Select(k => k.Frame)];

    /// <summary>At the frame of now, as one step; and the way back into a file. What lies in the file is what was selected.</summary>
    [Fact]
    public void Motion_IsLoadedAndSaved()
    {
        using var window = Opened();
        var before = Document(window);
        window.Do(form => form.Editor.GoTo(20));
        Load(window, Motion("踊り.vmd", FirstBone(window)), Command.LoadMotion);
        Assert.Equal([0, 20, 25, 9000], KeysOf(window));
        Assert.Equal(("モーションデータの読込", true, ""), (Steps(window).Undo, Steps(window).IsChanged, Notice(window)));
        Assert.Equal("モーションデータ読込", window.Dialogs.FileQuestions[^1].Title);
        Assert.Empty(window.Dialogs.Said);

        window.Dialogs.SaveFile = In("保存.vmd");
        window.Run(Command.SaveMotion);
        using (var stream = File.OpenRead(In("保存.vmd")))
        {
            Assert.Equal([0, 5], Assert.Single(VmdReader.Read(stream).Bones).Keys.Select(k => k.Frame));
        }

        Assert.EndsWith(".vmd", window.Dialogs.FileQuestions[^1].Name);
        Assert.Contains("保存.vmd", Notice(window));
        window.Run(Command.Undo);
        Assert.Equal([0, 9000], KeysOf(window));
        Assert.Equal(before.Models[0].Bones[0].AsEnumerable(), Document(window).Models[0].Bones[0]);

        // Nothing is selected: said before a file is asked for.
        window.Do(form => form.Editor.Select(document => AllTracks(document).Aggregate(document, (now, track) => now.Select(track))));
        var asked = window.Dialogs.FileQuestions.Count;
        window.Run(Command.SaveMotion);
        Assert.Contains("選んで", Notice(window));
        Assert.Equal(asked, window.Dialogs.FileQuestions.Count);
        _gpu.CheckDebugLayer();
    }

    /// <summary>MMD's own question first; then what did not fit.</summary>
    [Fact]
    public void Motion_ForAnotherModel_AsksAndTells()
    {
        using var window = Opened();
        var file = Write("他.vmd", stream =>
        {
            using var own = File.OpenRead(Motion("own.vmd", FirstBone(window), "他の人"));
            var motion = VmdReader.Read(own);
            VmdWriter.Write(stream, motion with { Bones = motion.Bones.Add(motion.Bones[0] with { Name = VmdName.ToWrite("尻尾", VmdName.TrackSize) }) });
        });
        Load(window, file, Command.LoadMotion);
        Assert.Contains("他の人用のモーションデータ", Assert.Single(window.Dialogs.Said));
        Assert.False(Steps(window).IsChanged);

        window.Dialogs.Yes = true;
        Load(window, file, Command.LoadMotion);
        Assert.Equal([0, 5, 9000], KeysOf(window));
        Assert.Contains("1個", Notice(window));
        Assert.Contains("尻尾", Notice(window));
    }

    /// <summary>What a file cannot have is told before it is written, and the user can still leave it.</summary>
    [Fact]
    public void Save_WithLoss_AsksFirst()
    {
        using var window = Opened();
        var data = FacetStage.Motions.RigModel.Write();
        var (from, to) = (System.Text.Encoding.Unicode.GetBytes("全ての親"), System.Text.Encoding.Unicode.GetBytes("全ての♥"));
        to.CopyTo(data, data.AsSpan().IndexOf(from));
        window.Drop(_folder.Write("名.pmx", data));
        window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Document.Models.Length == 2);
        window.Do(form => form.Editor.Select(document => document.Select(new TrackRef(TrackKind.Bone, 1, 0), 0)));
        var asked = window.Dialogs.FileQuestions.Count;
        window.Dialogs.SaveFile = In("失.vmd");
        foreach (var command in new[] { Command.SaveMotion, Command.SavePose })
        {
            window.Run(command);
            Assert.Contains("♥", window.Dialogs.Said[^1]);
            Assert.Equal(asked, window.Dialogs.FileQuestions.Count);
        }

        window.Dialogs.Yes = true;
        window.Run(Command.SaveMotion);
        using var stream = File.OpenRead(In("失.vmd"));
        Assert.Equal("全ての?", Assert.Single(VmdReader.Read(stream).Bones).Name.Text);
    }

    /// <summary>What does not belong there is refused with the reason, and a damaged file leaves all as it was.</summary>
    [Fact]
    public void Files_ThatDoNotFit_AreRefused()
    {
        using var window = Opened();
        var (motion, camera) = (Motion("a.vmd", FirstBone(window)), CameraMotion("c.vmd"));
        foreach (var (file, command, reason) in new[]
        {
            (camera, Command.LoadMotion, "カメラ編"), (_folder.Write("壊.vmd", [.. File.ReadAllBytes(motion)[..40]]), Command.LoadMotion, "壊.vmd"),
            (_folder.Write("壊.vpd", "Hallo"u8.ToArray()), Command.LoadPose, "壊.vpd"), (In("ない.vmd"), Command.LoadMotion, "ない.vmd"), (_folder.Write("壊.wav", "RIFF"u8.ToArray()), Command.LoadSound, "壊.wav"),
            (@"\\facetstage.invalid\a.vmd", Command.LoadMotion, "ドライブ"), (@"\\facetstage.invalid\a.vpd", Command.LoadPose, "ドライブ"), (@"\\facetstage.invalid\a.wav", Command.LoadSound, "ドライブ"),
            (_folder.Write("né.wav", ProjectPlayTests.Silence(1)), Command.LoadSound, "書けない文字"),
        })
        {
            Load(window, file, command);
            Assert.Contains(reason, Notice(window));
            Assert.Equal((null, false), Steps(window));
        }

        window.Do(form => form.Editor.WorkOn(null));
        Assert.False(CanRun(window, Command.LoadPose) || CanRun(window, Command.SavePose));
        Load(window, motion, Command.LoadMotion);
        Assert.Contains("モデル編", Notice(window));
        Load(window, camera, Command.LoadMotion);
        Assert.Equal((("モーションデータの読込", true), ""), (Steps(window), Notice(window)));
        Assert.Equal(Vector3.UnitX, Document(window).Light[0].Direction);
        window.Dialogs.SaveFile = In("カメラ.vmd");
        window.Run(Command.SaveMotion);
        Assert.Equal(new FileInfo(camera).Length, new FileInfo(In("カメラ.vmd")).Length);
    }

    /// <summary>A pose changes no key. Saving over a file that nobody may write leaves it as it was.</summary>
    [Fact]
    public void Pose_IsLoadedAndSaved()
    {
        using var window = Opened();
        Load(window, Pose("立.vpd", FirstBone(window)), Command.LoadPose);
        Assert.Equal(new Vector3(1, 2, 3), Document(window).Models[0].Now.Bones[0].Move);
        Assert.Equal([0, 9000], KeysOf(window));
        Assert.Equal(("ポーズデータの読込", true), Steps(window));
        window.WaitUntil(form => form.Session.Pose!.Document == form.Editor.Edit!.Document);

        window.Dialogs.SaveFile = _folder.Write("前.vpd", [1, 2, 3]);
        using (File.Open(In("前.vpd"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            window.Run(Command.SavePose);
            Assert.Contains("前.vpd", Notice(window));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(In("前.vpd")));
        }

        window.Run(Command.SavePose);
        using var stream = File.OpenRead(In("前.vpd"));
        Assert.Contains(VpdReader.Read(stream).Bones, bone => bone.Move == new Vector3(1, 2, 3));
    }

    /// <summary>The project gets the sound as one step, and undo takes it away. A sound that is on can be switched off below the picture and in the menu, which is the same.</summary>
    [Fact]
    public void Sound_IsLoaded()
    {
        using var window = Opened();
        Assert.False(window.Get(form => form.Bar.Sound.Enabled));
        var file = _folder.Write("曲.wav", ProjectPlayTests.Silence(5));
        Load(window, file, Command.LoadSound);
        Assert.Equal(("WAVファイルの読込", true), Steps(window));
        Assert.Equal((true, file), (Document(window).Settings.PlaysSound, Document(window).Settings.SoundFile.Text));
        window.WaitUntil(form => form.Bar.Sound.Enabled);
        window.Run(Command.Play);
        window.WaitUntil(_ => window.Sound.IsPlaying);
        Assert.False(CanRun(window, Command.LoadSound) || CanRun(window, Command.LoadMotion) || CanRun(window, Command.SaveMotion) || CanRun(window, Command.LoadPose));
        window.Run(Command.SilenceSound);
        Assert.False(window.Sound.IsPlaying || window.Get(form => form.Bar.Sound.Checked));
        Assert.True(IsOn(window, Command.SilenceSound));
        window.Do(form => form.Bar.Sound.Checked = true);
        Assert.False(IsOn(window, Command.SilenceSound));
        window.WaitUntil(_ => window.Sound.IsPlaying);
        window.Run(Command.Play);
        window.WaitUntil(form => form.Editor.CanEdit);

        // The same file, made longer by another program meanwhile, is read again.
        File.WriteAllBytes(file, ProjectPlayTests.Silence(9));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
        Load(window, file, Command.LoadSound);
        window.WaitUntil(form => form.Session.Project!.Sound!.Seconds == 9);

        window.Run(Command.Undo);
        Ready(window);
        window.WaitUntil(form => !form.Bar.Sound.Enabled);
        Assert.Null(window.Session.Project!.Sound);
        _gpu.CheckDebugLayer();
    }

    /// <summary>ﾌﾚｰﾑ移動時WAVを鳴らす: a short piece at each other frame, and then it is quiet again.</summary>
    [Fact]
    public void Sound_WhenStepping()
    {
        using var window = Opened();
        Load(window, _folder.Write("曲.wav", ProjectPlayTests.Silence(50)), Command.LoadSound);
        window.Do(form => form.Editor.GoTo(10));
        Assert.Equal(0, window.Sound.Plays);
        Assert.False(IsOn(window, Command.SoundWhenStepping));
        window.Run(Command.SoundWhenStepping);
        Assert.True(IsOn(window, Command.SoundWhenStepping));
        window.Run(Command.NextFrame);
        Assert.Equal(1, window.Sound.Plays);
        window.WaitUntil(_ => !window.Sound.IsPlaying);
        window.Do(form => form.Editor.GoTo(11));
        Assert.Equal(1, window.Sound.Plays);
        Assert.True(CanRun(window, Command.LoadMotion));

        window.Run(Command.SilenceSound);
        window.Run(Command.NextFrame);
        Assert.Equal(1, window.Sound.Plays);
    }

    /// <summary>ﾃﾞﾌｫﾙﾄﾌｫﾙﾀﾞを前回位置とする is on as in MMD. All three are remembered.</summary>
    [Fact]
    public void Folder_BeginsWhereItWas()
    {
        using (var window = Opened())
        {
            var own = In(@"MMD\UserFile\Motion");
            Assert.True(IsOn(window, Command.KeepLastFolder));
            var file = Motion(@"別\a.vmd", FirstBone(window));
            Load(window, file, Command.LoadMotion);
            Load(window, file, Command.LoadMotion);
            Assert.Equal([own, In("別")], window.Dialogs.FileQuestions.Select(question => question.Folder));
            window.Run(Command.KeepLastFolder);
            Load(window, file, Command.LoadMotion);
            Assert.Equal(own, window.Dialogs.FileQuestions[^1].Folder);
            window.Run(Command.SilenceSound);
            window.Run(Command.SoundWhenStepping);
        }

        using var again = Opened();
        Assert.Equal((false, true, true, false),
            (IsOn(again, Command.KeepLastFolder), IsOn(again, Command.SilenceSound), IsOn(again, Command.SoundWhenStepping), again.Get(form => form.Bar.Sound.Checked)));
    }

    /// <summary>Each kind goes the way of its command.</summary>
    [Fact]
    public void Drop_TakesEachKind()
    {
        using var window = Opened();
        window.Do(form => form.Editor.WorkOn(null));
        Assert.Equal(DragDropEffects.Copy, window.Drop(PmmFiles.UserFile(@"Accessory\negi.x")));
        window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Document.Accessories.Length == 1);

        // All of a dance at once, in the wrong order: the model comes first, and the motion and the pose are for it.
        var second = _folder.Write("b.pmx", FacetStage.Motions.RigModel.Write());
        var bone = FirstBone(window);
        window.Drop(Pose("p.vpd", bone), Motion("m.VMD", bone), _folder.Write("曲.wav", ProjectPlayTests.Silence(5)), second);
        window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.UndoName == "ポーズデータの読込");
        Assert.Equal((2, 1), (Document(window).Models.Length, Document(window).View.SelectedModel));
        Assert.Equal([0, 5], KeysOf(window, 1));
        Assert.Equal(new Vector3(1, 2, 3), Document(window).Models[1].Now.Bones[0].Move);
        Assert.EndsWith("曲.wav", Document(window).Settings.SoundFile.Text);
        Assert.Equal("", Notice(window));

        // Four steps.
        foreach (var _ in Enumerable.Range(0, 4))
        {
            window.Run(Command.Undo);
            Ready(window);
        }

        Assert.Equal((1, 1), (Document(window).Models.Length, Document(window).Accessories.Length));
        _gpu.CheckDebugLayer();
    }

    /// <summary>When one does not work out, what follows could go to the wrong model: so it stops there and says what is left.</summary>
    [Fact]
    public void Drop_StopsAtTheFirstThatFails()
    {
        using var window = Opened();
        var before = Document(window);
        window.Drop(Motion("m.vmd", FirstBone(window)), _folder.Write("壊.pmx", [1, 2, 3]), _folder.Write("歌.mp3", [1]));
        window.WaitUntil(form => form.Editor.CanEdit && form.Notice.Message.Contains("m.vmd"));
        Assert.Contains("壊.pmx", Notice(window));
        Assert.Contains("歌.mp3", Notice(window));
        Assert.Same(before, Document(window));
    }

    /// <summary>What went wrong before is no business of these: neither a motion nor a pose needs anything read for the picture, so nothing would say that all is well again.</summary>
    [Fact]
    public async Task Drop_AfterAFailure_TakesAll()
    {
        using var window = Opened();
        var broken = _folder.Write("壊れた.x", "xof 0303txt 0032 Mesh {"u8.ToArray());
        window.Do(form => form.Editor.Do("後", document => ModelEdits.AddAccessory(document, broken)));
        window.WaitUntil(form => !form.Editor.IsReading);
        Assert.Contains("壊れた.x", Notice(window));
        Assert.Empty(Document(window).Accessories);
        var failed = window.Get(form => form.Editor.Loading);
        Assert.False(await failed);

        window.Drop(Motion("m.vmd", FirstBone(window)), Pose("p.vpd", FirstBone(window)));
        window.WaitUntil(form => form.Editor.CanEdit && (form.Editor.Edit!.UndoName == "ポーズデータの読込" || form.Notice.Message.Contains("p.vpd")));
        Assert.Equal("", Notice(window));
        Assert.Equal([0, 5, 9000], KeysOf(window));
        Assert.Equal(new Vector3(1, 2, 3), Document(window).Models[0].Now.Bones[0].Move);
        Assert.Same(failed, window.Get(form => form.Editor.Loading));
        window.Drop(PmmFiles.UserFile(@"Accessory\negi.x"));
        window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Loading != failed);
        Assert.True(await window.Get(form => form.Editor.Loading));
    }

    /// <summary>
    /// The user opens another project while the first of the dropped files is read. The others are for a model that goes, so they stay out, and that is said also when the other one does not come. Until
    /// then the notice belongs to the opening, with the button to give it up.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Drop_WhenAnotherProjectIsOpened_SaysWhatIsLeftOut(bool comes)
    {
        using var window = Opened();
        using var goesOn = new ManualResetEventSlim();
        window.Dialogs.WhileOpening = () => goesOn.Wait(PlayerWindow.Patience);
        var other = ProjectPlayTests.Write(_folder, "b");
        var bone = FirstBone(window);
        var (motion, pose) = (Motion("m.vmd", bone), Pose("p.vpd", bone));
        window.Do(form =>
        {
            // Both before the window hears that the motion is read.
            window.Drop(motion, pose);
            Assert.True(form.Editor.IsReading);
            _ = form.Open(other);
        });
        window.WaitUntil(form => !form.Editor.IsReading);
        Assert.True(window.Get(form => form.Editor.IsOpening && form.Notice is { IsWaiting: true, Visible: true } && form.Notice.Message.Contains("b.pmm")), Notice(window));
        if (!comes)
        {
            window.Do(form => form.Notice.Button.PerformClick());
        }

        goesOn.Set();
        window.WaitUntil(form => !form.Editor.IsOpening && !form.Notice.IsWaiting && form.Notice.Message.Length > 0);
        Assert.Contains("m.vmd", Notice(window));
        Assert.Contains("p.vpd", Notice(window));
        Assert.Equal((comes ? "b.pmm - FacetStage" : "a.pmm - FacetStage", (string?)null), window.Get(form => (form.Text, form.Editor.Edit!.UndoName)));
        _gpu.CheckDebugLayer();
    }

    /// <summary>The same for a model that the picture does not have yet: also when it is the last, as nobody can see it in the project that comes.</summary>
    [Fact]
    public void Drop_WhenAnotherProjectComesBeforeTheModel_SaysSo()
    {
        using var window = Opened();
        var (other, second) = (ProjectPlayTests.Write(_folder, "b", hasSound: false), _folder.Write("c.pmx", FacetStage.Motions.RigModel.Write()));
        using (var goesOn = window.Stop())
        {
            window.Drop(second);
            window.WaitUntil(form => form.Editor.Edit!.Document.Models.Length == 2);
            window.Do(form => _ = form.Open(other));

            // When all of the other one is read, it is the first that the drawing takes.
            window.WaitUntil(form => form.Session.IsNextRead);
            goesOn.Set();
        }

        window.WaitUntil(form => form.Text == "b.pmm - FacetStage" && !form.Notice.IsWaiting);
        window.WaitUntil(form => form.Notice.Message.Contains("c.pmx"));
        Assert.Single(Document(window).Models);
        _gpu.CheckDebugLayer();
    }

    /// <summary>A .vac can name a model, which is known only when it is read. That is said after the opening, whose notice has the button to give it up.</summary>
    [Fact]
    public void Drop_OfWhatIsNoAccessory_LeavesTheNoticeOfAnOpening()
    {
        using var window = Opened();
        using var goesOn = new ManualResetEventSlim();
        window.Dialogs.WhileOpening = () => goesOn.Wait(PlayerWindow.Patience);
        var other = ProjectPlayTests.Write(_folder, "b");
        _folder.Write("c.pmx", FacetStage.Motions.RigModel.Write());
        var place = _folder.Write("d.vac", Cp932.Encoding.GetBytes("飾り\r\nc.pmx\r\n1\r\n0,0,0\r\n0,0,0\r\n\r\n"));
        window.Do(form =>
        {
            window.Drop(place);
            Assert.True(form.Editor.IsReading);
            _ = form.Open(other);
        });
        window.WaitUntil(form => !form.Editor.IsReading);
        window.Do(_ => { });
        Assert.True(window.Get(form => form.Editor.IsOpening && form.Notice is { IsWaiting: true } && form.Notice.Message.Contains("b.pmm")), Notice(window));
        goesOn.Set();
        window.WaitUntil(form => !form.Editor.IsOpening && !form.Notice.IsWaiting && form.Notice.Message.Contains("d.vac"));
        _gpu.CheckDebugLayer();
    }

    /// <summary>What it cannot take now, or never, it says; nothing is lost and nothing begins.</summary>
    [Fact]
    public void Drop_ThatCannotBeTaken_IsSaid()
    {
        using var window = Opened();
        var before = Document(window);
        var motion = Motion("m.vmd", FirstBone(window));
        window.Drop(_folder.Write("歌.mp3", [1]), _folder.Path);
        window.WaitUntil(form => form.Notice.Message.Contains("歌.mp3") && form.Notice.Message.Contains("フォルダー"));

        window.Run(Command.Play);
        window.Drop(motion);
        window.WaitUntil(form => form.Notice.Message.Contains("m.vmd") && form.Notice.Message.Contains("再生"));
        window.Run(Command.Play);
        window.WaitUntil(form => form.Editor.CanEdit);

        IDisposable? drag = null;
        window.Do(form => drag = form.Editor.BeginGesture("引く"));
        window.Drop(motion);
        window.WaitUntil(form => form.Notice.Message.Contains("m.vmd") && form.Notice.Message.Contains("操作"));
        window.Do(_ => drag!.Dispose());

        using (var stands = window.Stop())
        {
            window.Do(form => _ = form.Editor.Read<string>(_ =>
            {
                stands.Wait(PlayerWindow.Patience);
                return "";
            }));
            window.Drop(motion);
            window.WaitUntil(form => form.Notice.Message.Contains("m.vmd") && form.Notice.Message.Contains("読み込み"));
            stands.Set();
        }

        window.WaitUntil(form => form.Editor.CanEdit);
        Assert.Same(before, Document(window));
        Assert.Equal((null, false), Steps(window));
    }

    /// <summary>A project goes alone, after the question about what is not saved; without one the others have nowhere to go.</summary>
    [Fact]
    public void Drop_AProject_LeavesTheOthersOut()
    {
        using var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        var project = ProjectPlayTests.Write(_folder, "a", hasSound: false);
        window.Drop(Motion("m.vmd", "全ての親"));
        window.WaitUntil(form => form.Notice.Message.Contains("m.vmd") && form.Notice.Message.Contains("作品"));
        window.Drop(In("m.vmd"), project);
        window.WaitUntil(form => form.Text == "a.pmm - FacetStage" && form.Notice.Message.Contains("m.vmd"));
        Assert.Equal((null, false), Steps(window));
    }

    /// <summary>A picture that was painted anew is seen after ﾃｸｽﾁｬ読直し or 全て更新, and not before. エフェクト使用 is a switch. Nothing of it is a step.</summary>
    [Fact]
    public void Textures_AreReadAgain()
    {
        const string effect = """
            float4x4 M : WORLDVIEWPROJECTION;
            texture T < string ResourceName = "t.bmp"; >;
            sampler S = sampler_state { texture = <T>; };
            float4 VS(float4 p : POSITION) : POSITION { return mul(p, M); }
            float4 PS() : COLOR0 { return tex2D(S, float2(0.5, 0.5)); }
            technique T0 < string MMDPass = "object"; > { pass P { VertexShader = compile vs_2_0 VS(); PixelShader = compile ps_2_0 PS(); } }
            technique T1 < string MMDPass = "object_ss"; > { pass P { VertexShader = compile vs_2_0 VS(); PixelShader = compile ps_2_0 PS(); } }
            """;
        _folder.Write("t.bmp", Bitmap(255, 0));
        using var window = Opened(effect);
        Assert.True(CanRun(window, Command.ReloadTextures) && CanRun(window, Command.UpdateEffects) && CanRun(window, Command.UseEffects));
        Assert.True(IsOn(window, Command.UseEffects));
        window.WaitForPictures(3);
        var red = window.Picture();
        _folder.Write("t.bmp", Bitmap(0, 255));
        window.WaitForPictures(3);
        Assert.Equal(red.Rgba, window.Picture().Rgba);
        window.Run(Command.ReloadTextures);
        window.WaitForPictures(3);
        var blue = window.Picture();
        Assert.NotEqual(red.Rgba, blue.Rgba);

        // 全て更新 does it too.
        _folder.Write("t.bmp", Bitmap(255, 0));
        window.Run(Command.UpdateEffects);
        window.WaitForPictures(3);
        Assert.Equal(red.Rgba, window.Picture().Rgba);

        // Without effects the model is drawn as MMD does it; and with them again as before.
        window.Run(Command.UseEffects);
        window.WaitForPictures(3);
        Assert.False(IsOn(window, Command.UseEffects));
        Assert.NotEqual(red.Rgba, window.Picture().Rgba);
        window.Run(Command.UseEffects);
        window.WaitForPictures(3);
        Assert.Equal(red.Rgba, window.Picture().Rgba);
        Assert.Equal((null, false), Steps(window));
        _gpu.CheckDebugLayer();
    }

    /// <summary>One pixel.</summary>
    private static byte[] Bitmap(byte red, byte blue)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("BM"u8);
        w.Write(58);
        w.Write(0);
        w.Write(54);
        w.Write(40);
        w.Write(1);
        w.Write(1);
        w.Write((ushort)1);
        w.Write((ushort)24);
        w.Write(0);
        w.Write(4);
        w.Write(0L);
        w.Write(0L);
        w.Write([blue, 0, red, 0]);
        return stream.ToArray();
    }
}
