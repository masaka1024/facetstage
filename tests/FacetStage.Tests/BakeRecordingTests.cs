using System.Numerics;
using System.Text.Json;
using FacetStage.Compare;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>
/// Baked projects and motions in the real MMD, against FacetStage: the first two tests, for recordings that tools\record.ps1 makes with the list of "tools\motions bake". One that is not there yet is skipped
/// by its name. All others show that these two see what they have to, with recordings that FacetStage wrote itself. Nothing here starts MMD.
/// </summary>
public sealed class BakeRecordingTests
{
    /// <summary>As in the chapter 9 of the design. The same for the place and for a point 1 beside it, which turns with the bone.</summary>
    private const float Limit = 0.001f;

    /// <summary>Two of the design are made from one start of MMD, as films one after the other.</summary>
    private const string MotionOff = "bake_vmd_off", MotionOnOff = "bake_vmd_onoff";

    private static void Say(string text) => TestContext.Current.TestOutputHelper!.WriteLine(text);

    private static (string Recording, int Film) Place(string name) => name switch { MotionOff => (BakeScenes.Motion, 0), MotionOnOff => (BakeScenes.Motion, 1), _ => (name, 0) };

    // ---- The real MMD ----

    [Theory]
    [InlineData(BakeScenes.Sample)]
    [InlineData(BakeScenes.Alicia)]
    [InlineData(BakeScenes.Hair)]
    [InlineData(BakeScenes.Motion)]
    [InlineData(BakeScenes.Part)]
    [InlineData(BakeScenes.Large)]
    [MemberData(nameof(SparesRecorded))]
    public void Recordings_AreComplete(string name)
    {
        var (wanted, folder) = Recorded(name);
        Assert.Null(RecordingCheck.Problem(wanted, folder));
        Assert.Null(PhysicsProblem(wanted, folder));
        Assert.Equal(wanted.Ranges.Length, FilmsOf(MotionLog.Read(Path.Combine(folder, "motion.bin")), wanted).Count);
    }

    [Theory]
    [InlineData(BakeScenes.Sample)]
    [InlineData(BakeScenes.Alicia)]
    [InlineData(BakeScenes.Hair)]
    [InlineData(MotionOff)]
    [InlineData(MotionOnOff)]
    [InlineData(BakeScenes.Part)]
    [InlineData(BakeScenes.Large)]
    [MemberData(nameof(SparesRecorded))]
    public void Mmd_MovesAsTheBaked(string name)
    {
        var (recording, film) = Place(name);
        var (wanted, folder) = Recorded(recording);
        var problem = Compare(wanted, film, MotionLog.Read(Path.Combine(folder, "motion.bin")));
        Assert.True(problem is null, problem);
    }

    /// <summary>
    /// MMD leaves out the moves of two bones of the tie, which are links of an IK; for <see cref="Mmd_MovesAsTheBaked"/> they are left out as well. That is needed, and the notice after the bake names just these two.
    /// </summary>
    [Theory]
    [InlineData(MotionOff)]
    [InlineData(MotionOnOff)]
    public void Mmd_LeavesOutMovesOfMotion_AsToldAfterTheBake(string name)
    {
        var (recording, film) = Place(name);
        var (wanted, folder) = Recorded(recording);
        var problem = Compare(wanted, film, MotionLog.Read(Path.Combine(folder, "motion.bin")), Opened(wanted, film, leavesOut: false));
        Say(problem ?? "");
        Assert.Contains("place: 0.241 (ﾈｸﾀｲ１, ", problem);
        IsToldOfTheTie(wanted);
    }

    private static void IsToldOfTheTie(WorkRecording wanted)
    {
        using var file = File.OpenRead(wanted.Motion!);
        var (model, motion) = (Assert.Single(ProjectFiles.Open(wanted.Project).Document.Models, m => m.ShownName == wanted.MotionModel), VmdReader.Read(file));
        Assert.Equal(["ﾈｸﾀｲ１", "ﾈｸﾀｲ２"], BakedMotions.MovesLostInMmd(model, motion).Select(b => model.BoneNames[b.Bone].Text));
        Assert.Contains("は 0.241 です（ﾈｸﾀｲ１、ﾈｸﾀｲ２）", BakedMotions.LostInMmd(model, motion));
    }

    /// <summary>The smaller projects are only recorded when MMD does not open the large one, so that they are missing says nothing. Whoever needs them sees that the large one is skipped.</summary>
    public static TheoryData<string> SparesRecorded() => [.. TestData.Find(AppContext.BaseDirectory).Motion is { } motion ? SparesIn(motion) : []];

    private static IEnumerable<string> SparesIn(string motion) => new[] { BakeScenes.Half, BakeScenes.Quarter }.Where(name => Directory.Exists(Path.Combine(motion, name, "run")));

    /// <summary>With another setting of 物理演算 the bones could be the same, so what the menu had is asked as well.</summary>
    /// <returns>Null when each film was made with what the list says, and the menu still had it afterwards.</returns>
    private static string? PhysicsProblem(WorkRecording wanted, string folder)
    {
        var file = Path.Combine(folder, "physics.txt");
        var expected = wanted.Ranges.Zip(wanted.PhysicsModes!, (range, mode) => $"frames {range[0]} to {range[1]}: before {mode}, after {mode}").ToArray();
        string[] said = File.Exists(file) ? File.ReadAllLines(file) : [];
        return said.SequenceEqual(expected) ? null : $"physics.txt says \"{string.Join(" | ", said)}\", the list \"{string.Join(" | ", expected)}\"";
    }

    /// <summary>Skips the test as long as there is no recording.</summary>
    private static (WorkRecording Wanted, string Folder) Recorded(string name)
    {
        var motion = TestPaths.Require("motion:");
        var folder = Path.Combine(motion, name, "run");
        Assert.SkipUnless(File.Exists(Path.Combine(folder, "done.txt")), $"MMDの記録 {name} がまだありません（tools\\record.ps1 -Plan）。比べていません。");
        var plan = Path.Combine(motion, BakeScenes.FolderName, BakeScenes.PlanFile);
        Assert.True(File.Exists(plan), $"{plan} がありません（dotnet run --project tools\\motions -- bake）。");
        return (Assert.Single(WorkRecording.Read(File.ReadAllText(plan)), r => r.Name == name), folder);
    }

    // ---- How they are compared ----

    /// <summary>The films in the order of the list, each whole. MMD also draws while it stands between them, mostly at frame 0; when a film begins later, that picture is in front of it in the same run.</summary>
    private static List<IReadOnlyList<MotionFrame>> FilmsOf(MotionLog log, WorkRecording wanted)
    {
        var films = new List<IReadOnlyList<MotionFrame>>();
        foreach (var run in log.Runs())
        {
            if (films.Count == wanted.Ranges.Length)
            {
                break;
            }

            var (first, last) = (wanted.Ranges[films.Count][0], wanted.Ranges[films.Count][1]);
            var film = run.SkipWhile((frame, i) => i == 0 && frame.Number < first).ToArray();
            if (film.Select(f => f.Number).SequenceEqual(Enumerable.Range(first, last - first + 1)))
            {
                films.Add(film);
            }
        }

        return films;
    }

    /// <summary>What MMD has at the time of the film: the project of the list, with the motion, and with the setting of the menu.</summary>
    /// <param name="leavesOut">Whether the moves that MMD does not take from a motion are gone. FacetStage itself takes them all.</param>
    private static Project Opened(WorkRecording wanted, int film, bool leavesOut = true)
    {
        var project = ProjectFiles.Open(wanted.Project);
        var document = project.Document;
        if (wanted.Motion is { } motion)
        {
            var model = Assert.Single(document.Models.Index(), m => m.Item.ShownName == wanted.MotionModel).Index;
            List<string> notes = [];
            using var file = File.OpenRead(motion);
            document = MotionFiles.LoadMotion(document with { View = document.View with { IsEditingCamera = false, SelectedModel = model } }, model, VmdReader.Read(file), 0, notes);
            Assert.Empty(notes);
            document = leavesOut ? document with { Models = document.Models.SetItem(model, AsInMmd(document.Models[model])) } : document;
        }

        return project.With(document with { Settings = document.Settings with { PhysicsMode = wanted.PhysicsModes![film] } });
    }

    /// <summary>The keys that were just loaded are the ones that are selected.</summary>
    private static PmmModel AsInMmd(PmmModel model)
    {
        var (places, takes) = (ProjectBones.PlacesInFile(model)!.Value.Bones, MmdAssumptions.TakesMoveFromMotion(model.Data!));
        return model with { Bones = [.. model.Bones.Select((keys, bone) => places[bone] < 0 || takes[places[bone]] ? keys : [.. keys.Select(key => key.IsSelected ? key with { Move = default } : key)])] };
    }

    private static ProjectMotionLog Player(Project project) => new(project, project.Document.Settings.PhysicsMode == (int)PhysicsMode.Off ? null : new ProjectPhysics(project));

    /// <summary>
    /// All bones that are baked are in every frame where FacetStage has them. Models that still swing do so as far as in FacetStage; there no frame is like the other, as MMD never does the same twice.
    /// What else is farther away than it should be is only said.
    /// </summary>
    /// <param name="opened">What is played in FacetStage; null for <see cref="Opened"/>.</param>
    /// <returns>Null when all is as it has to be.</returns>
    private static string? Compare(WorkRecording wanted, int film, MotionLog log, Project? opened = null)
    {
        var films = FilmsOf(log, wanted);
        if (films.Count != wanted.Ranges.Length)
        {
            return $"{films.Count} of {wanted.Ranges.Length} films are there";
        }

        var (project, run) = (opened ?? Opened(wanted, film), films[film]);
        var ours = Player(project).Like(run).Frames;
        var (bad, compared) = (new List<string>(), 0);
        var swinging = new List<int>();
        foreach (var (m, model) in project.Models.Index())
        {
            var moved = ProjectBones.MovedByPhysics(model.Source)!;
            if (!moved.Contains(true))
            {
                continue;
            }

            if (!BakeEdits.IsBaked(model.Source))
            {
                swinging.Add(m);
                continue;
            }

            var (place, turned, other) = (new Worst(), new Worst(), new Worst());
            foreach (var (mmd, own) in run.Zip(ours))
            {
                for (var bone = 0; bone < moved.Length; bone++)
                {
                    var (its, our) = (mmd.Models[m].Bones[bone], own.Models[m].Bones[bone]);
                    var (name, distance) = (model.Model.Data.Bones[bone].Name, BoneModels.Distance(its, our));
                    if (moved[bone])
                    {
                        place.Take(Vector3.Distance(its.Translation, our.Translation), name, mmd.Number);
                        turned.Take(distance, name, mmd.Number);
                    }
                    else
                    {
                        other.Take(distance, name, mmd.Number);
                    }
                }
            }

            compared += moved.Count(b => b);
            Say($"{model.Source.ShownName}: {moved.Count(b => b)} baked bones in {run.Count} frames, place {place}, with the turn {turned}; all others {other}");
            bad.AddRange(new[] { ("place", place), ("turn", turned) }.Where(w => !(w.Item2.Distance <= Limit)).Select(w => $"{model.Source.ShownName}, {w.Item1}: {w.Item2}"));
        }

        if (compared == 0)
        {
            return "no model is baked";
        }

        if (swinging.Count > 0)
        {
            // Each on its own: what hardly moves in MMD is left out there without a word, also when it should have swung.
            var isAnySeen = false;
            foreach (var m in swinging)
            {
                var (name, data) = (project.Models[m].Source.ShownName, project.Models[m].Model.Data);
                var (its, own) = (Only(run, m), Only(ours, m));
                if (!Sways(its, data))
                {
                    var isStill = Sways(own, data);
                    Say($"{name}: does not sway in MMD, {(isStill ? "but" : "nor")} in FacetStage");
                    if (isStill)
                    {
                        bad.Add($"{name}: sways in FacetStage, but not in MMD");
                    }

                    continue;
                }

                isAnySeen = true;
                var sway = SwayCompare.Compare(its, own, [data]);
                var text = string.Join('\n', sway.Problems.Concat(sway.Models.Select(s => $"{name}: sways {s.Median:F3} times as far as in MMD, {s.Bones.Count} bones, there up to {s.Bones.Max(b => b.Reference):F3}")));
                Say(text);
                if (!sway.Passed)
                {
                    bad.Add(text);
                }
            }

            if (!isAnySeen)
            {
                bad.Add("nothing sways in MMD");
            }
        }

        return bad.Count == 0 ? null : string.Join('\n', bad);

        static MotionLog Only(IEnumerable<MotionFrame> frames, int model) => new() { Frames = [.. frames.Select(f => f with { Models = [f.Models[model]] })] };

        static bool Sways(MotionLog log, ModelData model) => SwayCompare.Compare(log, log, [model]).Models.Count > 0;
    }

    private sealed class Worst
    {
        private string _where = "nowhere";

        public float Distance { get; private set; }

        /// <summary>What is no number is the worst of all.</summary>
        public void Take(float distance, string bone, int frame)
        {
            if (!float.IsNaN(Distance) && !(distance <= Distance))
            {
                (Distance, _where) = (distance, $"{bone}, frame {frame}");
            }
        }

        public override string ToString() => $"{Distance:G3} ({_where})";
    }

    // ---- What FacetStage recorded itself ----

    /// <summary>The small ones, baked as for MMD.</summary>
    private static readonly Lazy<(List<BakeWork> Works, Folders Folders, List<string> Said)?> Written = new(() =>
    {
        var data = TestData.Find(AppContext.BaseDirectory);
        if (new[] { data.Check, data.Ia, data.Alicia, data.V4x, data.Motion }.Any(folder => !Directory.Exists(folder)))
        {
            return null;
        }

        var folders = Folders.ForBaking(TempFolder.UntilTheEnd("bake")) with { Recordings = TempFolder.UntilTheEnd("bake") };
        List<string> said = [];
        return File.Exists(folders.Work(WorkScenes.Work)) && File.Exists(folders.Work(WorkScenes.Hair)) ? (BakeScenes.Write(folders, ViewerProgram.Run, said.Add, BakeScenes.Hair, BakeScenes.Motion, BakeScenes.Part), folders, said) : null;
    });

    private static (List<BakeWork> Works, Folders Folders, List<string> Said) All()
    {
        Assert.SkipUnless(Written.Value is not null, "testdata.json の check、ia、alicia、v4x、motion のどれかか、「作品」がありません。");
        return Written.Value!.Value;
    }

    private static WorkRecording Wanted(string name) => All().Works.Single(w => w.Recording.Name == name).Recording;

    /// <summary>As the recorder has it: MMD stands at the first frame, makes the films, and stands there again after each.</summary>
    /// <param name="open">Instead of what the list says.</param>
    private static List<MotionFrame> OwnFrames(WorkRecording wanted, Func<int, Project>? open = null)
    {
        var frames = new List<MotionFrame>();
        foreach (var (film, range) in wanted.Ranges.Index())
        {
            frames.Add(Player(Load()).Frame(0));
            var player = Player(Load());
            frames.AddRange(Enumerable.Range(range[0], range[1] - range[0] + 1).Select(f => player.Frame(f)));

            Project Load() => (open ?? (f => Opened(wanted, f)))(film);
        }

        frames.Add(frames[0]);
        return frames;
    }

    /// <summary>Through the file, as from the recorder.</summary>
    private static MotionLog ThroughFile(IEnumerable<MotionFrame> frames)
    {
        using var file = new MemoryStream();
        var writer = new MotionLogWriter(file);
        foreach (var frame in frames)
        {
            writer.Write(frame);
        }

        file.Position = 0;
        return MotionLog.Read(file);
    }

    [Theory]
    [InlineData(BakeScenes.Hair)]
    [InlineData(MotionOff)]
    [InlineData(MotionOnOff)]
    [InlineData(BakeScenes.Part)]
    public void Own_Agrees(string name)
    {
        var (recording, film) = Place(name);
        var wanted = Wanted(recording);
        var frames = OwnFrames(wanted);
        Assert.Null(Compare(wanted, film, ThroughFile(frames)));

        // The same folder as the recorder leaves it.
        using var folder = new TempFolder();
        using (var file = File.Create(Path.Combine(folder.Path, "motion.bin")))
        {
            var writer = new MotionLogWriter(file);
            frames.ForEach(writer.Write);
        }

        folder.Write("done.txt", System.Text.Encoding.ASCII.GetBytes($"failures=0\r\nframes={frames.Count}\r\nunpresented=0\r\n"));
        Assert.Null(RecordingCheck.Problem(wanted with { Images = [] }, folder.Path));
    }

    /// <summary>One bone in one frame, a little more than is allowed: the last frame of the second film, by its place or only by its turn.</summary>
    [Theory]
    [InlineData(0.0011f, 0, "place")]
    [InlineData(0, 0.0015f, "turn")]
    [InlineData(float.NaN, 0, "place")]
    public void OneBoneElsewhere_IsSeen(float move, float turn, string says)
    {
        var wanted = Wanted(BakeScenes.Motion);
        var frames = OwnFrames(wanted);
        var at = frames.FindLastIndex(f => f.Number == wanted.Ranges[1][1]);
        var state = frames[at].Models[0];
        var bone = Array.IndexOf(state.Model.Bones, "右髪５");
        var bones = state.Bones.ToArray();
        bones[bone] = Matrix4x4.CreateRotationZ(turn) * bones[bone] * Matrix4x4.CreateTranslation(move, 0, 0);
        frames[at] = frames[at] with { Models = [state with { Bones = bones }] };
        Assert.Null(Compare(wanted, 0, ThroughFile(frames)));
        var problem = Compare(wanted, 1, ThroughFile(frames));
        Assert.Contains($"{says}: ", problem);
        Assert.Contains($"右髪５, frame {wanted.Ranges[1][1]}", problem);
    }

    /// <summary>If MMD took all moves of the motion, that would be seen as well, in both films; and the command says the same about the motion that it writes now.</summary>
    [Fact]
    public void AllMovesTaken_IsSeen()
    {
        var wanted = Wanted(BakeScenes.Motion);
        var frames = ThroughFile(OwnFrames(wanted, film => Opened(wanted, film, leavesOut: false)));
        Assert.All(new[] { 0, 1 }, film => Assert.Contains("place: 0.241 (ﾈｸﾀｲ１, ", Compare(wanted, film, frames)));
        IsToldOfTheTie(wanted);
        var told = Assert.Single(All().Said, line => line.Contains("移動を使いません"));
        Assert.Contains("は 0.241 です（ﾈｸﾀｲ１、ﾈｸﾀｲ２）", told);
    }

    /// <summary>What could go wrong in MMD: it does not load the motion, or leaves the IKs of the hair on. That it calculates the swing anew cannot be tried here, as FacetStage has the same swing again; in MMD no two are the same.</summary>
    [Fact]
    public void WrongMotion_IsSeen()
    {
        var wanted = Wanted(BakeScenes.Motion);
        Assert.NotNull(Of(film => Opened(wanted with { Motion = null }, film), 0));
        Assert.NotNull(Of(film => Changed(film, model => model with { Display = [.. model.Display.Select(key => key with { Ik = [.. key.Ik.Select(_ => true)] })] }), 0));

        string? Of(Func<int, Project> open, int film)
        {
            var problem = Compare(wanted, film, ThroughFile(OwnFrames(wanted, open)));
            Say($"{problem}\n");
            return problem;
        }

        Project Changed(int film, Func<PmmModel, PmmModel> change)
        {
            var project = Opened(wanted, film);
            return project.With(project.Document with { Models = [.. project.Document.Models.Select(change)] });
        }
    }

    /// <summary>The models that are not baked have to swing, and as far as they do in FacetStage.</summary>
    [Fact]
    public void OthersSwingLess_IsSeen()
    {
        var wanted = Wanted(BakeScenes.Part);
        var still = OwnFrames(wanted, film =>
        {
            var project = Opened(wanted, film);
            return project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = (int)PhysicsMode.Off } });
        });
        Assert.Contains("sways", Compare(wanted, 0, ThroughFile(still)));
    }

    /// <summary>One of the five that stands still, while all others swing: it has to be missed, whichever it is.</summary>
    [Fact]
    public void OneOfTheOthersIsStill_IsSeen()
    {
        var wanted = Wanted(BakeScenes.Part);
        var frames = OwnFrames(wanted);
        var project = Opened(wanted, 0);
        int[] others = [.. project.Models.Index().Where(m => !BakeEdits.IsBaked(m.Item.Source) && ProjectBones.MovedByPhysics(m.Item.Source)!.Contains(true)).Select(m => m.Index)];
        Assert.Equal(5, others.Length);
        Assert.All(others, m =>
        {
            // Hair and clothes stay to the bones that bear them as they are when the model stands.
            var stands = Player(project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = (int)PhysicsMode.Off } }));
            List<MotionFrame> still = [.. frames.Select(f => f with { Models = [.. f.Models.Select((model, i) => i == m ? stands.Frame(f.Number).Models[i] : model)] })];
            var problem = Compare(wanted, 0, ThroughFile(still));
            Assert.StartsWith($"{project.Models[m].Source.ShownName}: sways ", problem);
            Assert.DoesNotContain("\n", problem);
        });
    }

    [Fact]
    public void Physics_WasAsWanted()
    {
        var wanted = Wanted(BakeScenes.Motion);
        using var folder = new TempFolder();
        Assert.Contains("says \"\"", PhysicsProblem(wanted, folder.Path));

        // As tools\record.ps1 writes it.
        Write("frames 0 to 151: before 0, after 0\r\nframes 0 to 151: before 2, after 2\r\n");
        Assert.Null(PhysicsProblem(wanted, folder.Path));
        Write("frames 0 to 151: before 0, after 0\r\nframes 0 to 151: before 0, after 0\r\n");
        Assert.NotNull(PhysicsProblem(wanted, folder.Path));
        Write("frames 0 to 151: before 0, after 0\r\nframes 0 to 151: before 2, after 1\r\n");
        Assert.NotNull(PhysicsProblem(wanted, folder.Path));
        Write("frames 0 to 151: before 0, after 0\r\n");
        Assert.NotNull(PhysicsProblem(wanted, folder.Path));

        void Write(string text) => folder.Write("physics.txt", System.Text.Encoding.UTF8.GetBytes(text));
    }

    [Fact]
    public void Spares_AreComparedOnceRecorded()
    {
        using var folder = new TempFolder();
        Assert.Empty(SparesIn(folder.Path));
        Directory.CreateDirectory(Path.Combine(folder.Path, BakeScenes.Half, "run"));
        Assert.Equal([BakeScenes.Half], SparesIn(folder.Path));
    }

    /// <summary>A film that is not whole is none, and nothing takes the place of the second one.</summary>
    [Fact]
    public void Films_AreFoundInTheirOrder()
    {
        var wanted = Wanted(BakeScenes.Motion);
        var frames = OwnFrames(wanted);
        Assert.Equal(2, FilmsOf(new MotionLog { Frames = frames }, wanted).Count);
        var second = frames.FindLastIndex(f => f.Number == 70);
        frames.RemoveAt(second);
        Assert.Equal("1 of 2 films are there", Compare(wanted, 0, new MotionLog { Frames = frames }));

        // And in what the recorder wrote from MMD, which made six films one after the other.
        var real = Path.Combine(TestPaths.Require("motion:"), "alicia_pictures", "run", "motion.bin");
        var plan = Path.Combine(TestPaths.Require("check:" + Folders.WorkName), BakeScenes.PlanFile);
        Assert.SkipUnless(File.Exists(real) && File.Exists(plan), "MMDの記録 alicia_pictures がありません。");
        var pictures = WorkRecording.Read(File.ReadAllText(plan)).Single(r => r.Name == "alicia_pictures");
        Assert.Equal(6, FilmsOf(MotionLog.Read(real), pictures).Count);
    }

    // ---- The list ----

    /// <summary>A mistake here would only show in MMD.</summary>
    [Fact]
    public void Plan_CanBeRecorded()
    {
        var (works, folders, _) = All();
        Assert.Equal([BakeScenes.Sample, BakeScenes.Alicia, BakeScenes.Hair, BakeScenes.Motion, BakeScenes.Part, BakeScenes.Large, BakeScenes.Half, BakeScenes.Quarter], works.Select(w => w.Recording.Name));
        Assert.Equal(BakeScenes.Sample, Assert.Single(works, w => w.Recording.IsTrial).Recording.Name);
        Assert.Equal([BakeScenes.Half, BakeScenes.Quarter], works.Where(w => w.Recording.IsSpare == true).Select(w => w.Recording.Name));
        Assert.All(works, w =>
        {
            Assert.StartsWith("bake_", w.Recording.Name);
            Assert.Equal(w.Recording.Ranges.Length, w.Recording.PhysicsModes!.Length);
            Assert.All(w.Recording.Ranges, range => Assert.True((range[1] - range[0] + 1L) * w.Recording.Width * w.Recording.Height * 4 < int.MaxValue));
            Assert.All(w.Recording.Ranges, range => Assert.Equal(w.Last + 1, range[1]));
        });
        var read = WorkRecording.Read(File.ReadAllText(Path.Combine(folders.Out, BakeScenes.PlanFile)));
        Assert.Equal(JsonSerializer.Serialize(works.Select(w => w.Recording)), JsonSerializer.Serialize(read));

        // MMD plays the projects as FacetStage says that they are to be played.
        foreach (var work in works.Where(w => w.Recording.Name is BakeScenes.Hair or BakeScenes.Part))
        {
            var project = ProjectFiles.Open(work.Baked);
            Assert.Equal(project.Document.Settings.PhysicsMode, Assert.Single(work.Recording.PhysicsModes!));
            Assert.Equal(work.Recording.Name == BakeScenes.Part ? ["初音ミク"] : ["Tda式初音ミクV4X"], project.Document.Models.Where(BakeEdits.IsBaked).Select(m => m.ShownName));
        }

        // The motion loses no bone, and MMD does not ask for which model it is.
        using var file = File.OpenRead(Wanted(BakeScenes.Motion).Motion!);
        var motion = VmdReader.Read(file);
        Assert.Equal((96, Wanted(BakeScenes.Motion).MotionModel), (motion.Bones.Length, motion.ModelName));
        Assert.Contains(Assert.Single(motion.Display.Take(1)).Ik, ik => !ik.IsOn);
    }

    /// <summary>The same bytes again, and nothing at all once there is a recording.</summary>
    [Fact]
    public void Write_Again()
    {
        var (_, folders, _) = All();
        using var folder = new TempFolder();
        var again = folders with { Out = folder.Path, Recordings = folder.Path };
        BakeScenes.Write(again, ViewerProgram.Run, _ => { }, BakeScenes.Hair, BakeScenes.Motion);
        foreach (var file in new[] { "bake_pmm_hair.pmm", "v4x_hair_Tda式初音ミクV4X_ベイク.vmd" })
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(folders.Out, file)), File.ReadAllBytes(Path.Combine(folder.Path, file)));
        }

        Directory.CreateDirectory(Path.Combine(folder.Path, BakeScenes.Hair));
        List<string> said = [];
        BakeScenes.Write(again, _ => throw new InvalidOperationException("baked again"), said.Add, BakeScenes.Hair);
        Assert.Contains(said, line => line.Contains("触りませんでした", StringComparison.Ordinal));
    }
}
