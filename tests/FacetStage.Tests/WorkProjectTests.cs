using System.Numerics;
using System.Text;
using System.Text.Json;
using FacetStage.Formats;
using FacetStage.Motions;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Motions.Project;

namespace FacetStage.Tests;

/// <summary>What "tools\motions work" writes for the last recordings. Nothing here starts MMD.</summary>
public sealed class WorkProjectTests
{
    private static readonly Lazy<(Folders Folders, List<TestProject> Projects, List<WorkRecording> Recordings)?> Written = new(() =>
    {
        var data = FacetStage.Scene.TestData.Find(AppContext.BaseDirectory);
        if (data.Check is null || data.Alicia is null || !Directory.Exists(data.Check) || !Directory.Exists(data.Alicia))
        {
            return null;
        }

        var output = TempFolder.UntilTheEnd("work");
        var folders = new Folders(Path.GetFullPath(Path.Combine(data.Check, "..", "MMD_記録用")), "", output) { Recordings = "", Alicia = data.Alicia, V4x = Directory.Exists(data.V4x) ? data.V4x : null };
        var (projects, recordings) = FacetStage.Motions.Program.WriteWork(folders);
        return (folders, projects, recordings);
    });

    private static (Folders Folders, List<TestProject> Projects, List<WorkRecording> Recordings) All()
    {
        Assert.SkipUnless(Written.Value is not null, "確認用のフォルダーか、ニコニ立体ちゃんのフォルダー（testdata.json の alicia）がありません。");
        return Written.Value!.Value;
    }

    private static FacetStage.Scene.Project Open(string name) => ProjectFiles.Open(Path.Combine(All().Folders.Out, name + ".pmm"));

    /// <summary>The work has nothing that FacetStage cannot do; the tool counts a frame for the expressions of a model without any, which is mended and said. The small ones have, as each asks for one thing that no recording has shown yet.</summary>
    [Fact]
    public void Projects_OpenWithoutUnexpectedWarnings()
    {
        foreach (var name in new[]
        {
            "alicia", "alicia_ray", "ik_bones", "look_materials", "look_shadow", "look_ground_half", "look_ground_solid", "look_noself", "look_additive", "look_edge",
        })
        {
            var warnings = Open(name).Warnings;
            if (name is "ik_bones" or "look_materials")
            {
                Assert.Contains("表示枠の数", Assert.Single(warnings));
            }
            else
            {
                Assert.Empty(warnings);
            }
        }
    }

    /// <summary>The first link of the hair of Tda式初音ミクV4X has no body, the seven others have, and the head turns fast in it. Without the model the project is not in the plan.</summary>
    [Fact]
    public void Hair_IsAChainThatSwingsInPart()
    {
        var (folders, projects, recordings) = All();
        if (folders.V4x is null)
        {
            Assert.DoesNotContain(projects, p => p.Name == WorkScenes.Hair);
            Assert.DoesNotContain(recordings, r => r.Name == WorkScenes.Hair);
            Assert.Skip("Tda式初音ミクV4Xのフォルダー（testdata.json の v4x）がありません。計画に v4x_hair は入りません。");
        }

        var recording = recordings.Single(r => r.Name == WorkScenes.Hair);
        Assert.True(recording.Physics && !recording.IsTrial);
        Assert.Equal([0, 151], Assert.Single(recording.Ranges));
        Assert.Equal([30, 145], recording.Images);
        var project = Open(WorkScenes.Hair);
        Assert.Empty(project.Warnings);
        Assert.Equal(150, project.LastFrame);
        var model = Assert.Single(project.Models).Model;
        var swinging = model.Data.RigidBodies.Where(b => b.Mode != 0).Select(b => b.Bone).ToHashSet();
        foreach (var name in new[] { "右髪ＩＫ", "左髪ＩＫ" })
        {
            var links = model.Data.Bones[model.IndexOf(name)].Ik!.Links;
            Assert.Equal([true, true, true, true, true, true, true, false], links.Select(l => swinging.Contains(l.Bone)));
        }

        var turns = new List<Matrix4x4>();
        for (var frame = 0; frame <= project.LastFrame; frame++)
        {
            project.Solve(frame);
            turns.Add(model.World("頭"));
        }

        Assert.All(new[] { 25, 140 }, f => Assert.InRange(SwingTests.Degrees(turns[f - 5], turns[f + 5]), 50, 180));
    }

    [Fact]
    public void Settings_AreReadBackAsWritten()
    {
        var model = Folders.Load(Path.Combine(All().Folders.Out, WorkScenes.MaterialsFile));
        var written = new Project
        {
            Models = { new ProjectModel(model.Info, model.Path) { IsAdditive = true, EdgeSize = 0.5f, HasSelfShadow = false } },
            Accessories = { new ProjectAccessory(@"C:\a.x") { IsAdditive = true, Keys = { Project.FirstAccessory with { Shadow = true } } } },
            Sound = @"C:\音.wav", GroundShadow = false, GroundShadowStrength = 0.25f, GroundShadowTransparent = false, EdgeColor = (1, 2, 3),
        };
        var read = PmmFiles.Read(PmmWriter.Write(written));

        Assert.Empty(read.Unknown.Where(u => u.Where.Contains("モデル")));
        var (one, other) = (read.Models[0], read.Accessories[0]);
        Assert.Equal((true, 0.5f, false), (one.IsAdditive, one.EdgeSize, one.HasSelfShadow));
        Assert.True(other.IsAdditive && other.Keys[0].HasShadow);
        var settings = read.Settings;
        Assert.Equal((true, @"C:\音.wav"), (settings.PlaysSound, settings.SoundFile.Text));
        Assert.Equal((false, 0.25f, false, (1, 2, 3)), (settings.ShowsGroundShadow, settings.GroundShadowStrength, settings.IsGroundShadowTransparent, settings.EdgeColor));
    }

    /// <summary>The whole motion is in it, key for key, and none lies on a bone that physics moves.</summary>
    [Fact]
    public void Work_HasTheWholeMotion()
    {
        var (folders, projects, _) = All();
        using var stream = File.OpenRead(folders.AliciaMotion);
        var motion = VmdReader.Read(stream);
        var last = motion.Bones.Max(b => b.Keys[^1].Frame);
        var work = projects[0].Project;
        Assert.Equal((3616, 3616), (last, work.LastFrame));
        var model = work.Models[0];
        var swinging = ModelLoader.Load(folders.AliciaModel).RigidBodies.Where(b => b.Mode != 0 && b.Bone >= 0).Select(b => model.Info.Bones[b.Bone]).ToHashSet();
        Assert.True(swinging.Count > 40);
        Assert.Empty(swinging.Intersect(model.Bones.Keys));
        Assert.Equal(motion.Bones.Sum(b => b.Keys.Length), model.Bones.Sum(b => b.Value.Count));
        Assert.Equal(motion.Morphs.Sum(b => b.Keys.Length), model.Morphs.Sum(b => b.Value.Count));

        // As MMD reads them, by our own reader.
        var read = Open("alicia").Document.Models[0];
        foreach (var track in motion.Bones)
        {
            var keys = read.Bones[Array.FindIndex(model.Info.Bones, track.Name.Matches)];
            Assert.Equal(track.Keys.Select(k => (k.Frame, k.Move, k.Turn, KeyCurves.Of(k, BoneCurve.Rotation))), keys.Select(k => (k.Frame, k.Move, k.Turn, KeyCurves.Of(k, BoneCurve.Rotation))));
        }
    }

    [Fact]
    public void Work_Camera_HasAllThatItIsFor()
    {
        var (_, projects, _) = All();
        var keys = projects[0].Project.Camera;
        var cuts = keys.Zip(keys.Skip(1)).Where(p => p.Second.Frame == p.First.Frame + 1).ToList();
        Assert.Equal(20, cuts.Count);
        Assert.All(cuts, c => Assert.True((c.First.Position, c.First.Distance, c.First.Angle, c.First.ViewAngle) != (c.Second.Position, c.Second.Distance, c.Second.Angle, c.Second.ViewAngle)));
        Assert.True(keys.Select(k => k.Distance).Distinct().Count() > 10);
        Assert.True(keys.Select(k => k.ViewAngle).Distinct().Count() > 5);
        Assert.Equal(2, keys.Select(k => k.Perspective).Distinct().Count());
        Assert.Contains(keys, k => k.Angle.Z != 0);
        Assert.True(keys.Select(k => k.R).Distinct().Count() >= 4);

        // The same as a file of its own.
        using var stream = File.OpenRead(Path.Combine(All().Folders.Out, "alicia_カメラ.vmd"));
        var file = VmdReader.Read(stream);
        Assert.Empty(file.Bones);
        Assert.Equal(keys.Select(k => k.Frame).Order(), file.Camera.Select(k => k.Frame));

        // The pictures lie away from cuts, and one of them has no perspective.
        var camera = Open("alicia").Camera;
        Assert.All(WorkScenes.WorkImages, f => Assert.True(camera.At(f, (_, _) => Matrix4x4.Identity).IsPerspective));
        Assert.False(camera.At(WorkScenes.FlatImage, (_, _) => Matrix4x4.Identity).IsPerspective);
        Assert.All(projects[0].Images, f => Assert.DoesNotContain(cuts, c => Math.Abs(c.First.Frame - f) < 15));
    }

    [Fact]
    public void Ticks_BeginAtWholeSeconds()
    {
        var (folders, projects, _) = All();
        using var stream = File.OpenRead(projects[0].Project.Sound!);
        var sound = WavReader.Read(stream);
        Assert.Equal(Path.Combine(folders.Out, WorkScenes.TickFile), projects[1].Project.Sound);
        Assert.Equal(122, sound.Seconds);
        Assert.Equal(Enumerable.Range(0, 122).Select(i => (double)i), AviSound.TickTimes(sound), (a, b) => Math.Abs(a - b) < 0.0001);
    }

    [Fact]
    public void SmallPmds_AreReadAsTheyWereMeant()
    {
        using var folder = new TempFolder();
        var (bones, materials) = (ModelLoader.Load(folder.Write("a.pmd", SmallPmd.WriteBones())), ModelLoader.Load(folder.Write("b.pmd", SmallPmd.WriteMaterials())));
        foreach (var model in new[] { bones, materials })
        {
            Assert.Empty(model.Warnings);
            for (var i = 0; i < model.Indices.Length; i += 3)
            {
                Vertex At(int corner) => model.Vertices[model.Indices[i + corner]];
                Assert.True(Vector3.Dot(Vector3.Cross(At(1).Position - At(0).Position, At(2).Position - At(0).Position), At(0).Normal) > 0);
            }
        }

        int Bone(string name) => Array.FindIndex(bones.Bones, b => b.Name == name);
        var iks = bones.Bones.Where(b => b.Ik is not null).Select(b => b.Ik!).ToList();
        foreach (var (link, names) in new[] { (SmallPmd.Shin, SmallPmd.OnTheLink), (SmallPmd.SwingingShin, SmallPmd.OnTheSwingingLink) })
        {
            Assert.Contains(iks, ik => ik.Links.Any(l => l.Bone == Bone(link)));
            Assert.All(names, name =>
            {
                Assert.DoesNotContain(iks, ik => ik.Target == Bone(name) || ik.Links.Any(l => l.Bone == Bone(name)));
                Assert.Contains(bones.Bones[Bone(name)].Parent, new[] { Bone(link), Bone(names[0]) });
            });
        }

        // Both numbers and both kinds are there.
        var ik = Bone(SmallPmd.FootIk);
        Assert.Contains(SmallPmd.OnTheLink, n => Bone(n) < ik && bones.Bones[Bone(n)].Flags.HasFlag(BoneFlags.Visible));
        Assert.Contains(SmallPmd.OnTheLink, n => Bone(n) < ik && !bones.Bones[Bone(n)].Flags.HasFlag(BoneFlags.Visible));
        Assert.Contains(SmallPmd.OnTheLink, n => Bone(n) > ik && bones.Bones[Bone(n)].Flags.HasFlag(BoneFlags.Visible));
        Assert.Contains(SmallPmd.OnTheLink, n => Bone(n) > ik && !bones.Bones[Bone(n)].Flags.HasFlag(BoneFlags.Visible));
        Assert.Equal([0, 1], bones.RigidBodies.Select(b => (int)b.Mode));
        Assert.Equal(SmallPmd.Blocks, materials.Materials.Take(6).Select(m => (m.Diffuse.W, m.PmdEdgeByte != 0)));
    }

    /// <summary>It really swings, and what hangs under the swinging link goes along, as far as we know the rule.</summary>
    [Fact]
    public void SmallPmd_Swings()
    {
        var project = Open("ik_bones");
        var physics = new FacetStage.Physics.ProjectPhysics(project);
        physics.Jump(0);
        var bone = Array.FindIndex(project.Models[0].Model.Data.Bones, b => b.Name == SmallPmd.SwingingShin);
        var places = Enumerable.Range(1, 90).Select(f =>
        {
            physics.Play(f);
            return project.Models[0].Model.Worlds[bone].Translation;
        }).ToList();
        Assert.Empty(physics.Warnings);
        Assert.True((places.Max(p => p.X) - places.Min(p => p.X)) > 0.2f, $"{places.Min(p => p.X)} to {places.Max(p => p.X)}");
    }

    /// <summary>A mistake here would only show in MMD, after minutes.</summary>
    [Fact]
    public void Plan_CanBeRecorded()
    {
        var (folders, projects, recordings) = All();
        Assert.Equal(recordings.Count, recordings.Select(r => r.Name).Distinct().Count());
        Assert.Equal(["alicia", "alicia_pictures"], recordings.Where(r => r.IsTrial).Select(r => r.Name));
        Assert.All(projects, p => Assert.Contains(recordings, r => r.Project == Path.Combine(folders.Out, p.Name + ".pmm")));
        Assert.All(recordings, r =>
        {
            Assert.True(File.Exists(r.Project), r.Project);
            Assert.True(r.IsFrameLog == (r.Ranges.Length == 0));
            Assert.All(r.Images, f => Assert.Contains(r.Ranges, range => (range[0] == 0 || range[0] + 5 < f) && f >= range[0] && f < range[1]));

            // Beyond 2 GB nobody knows whether MMD goes on; the longest so far had 2.8.
            Assert.All(r.Ranges, range => Assert.True((range[1] - range[0] + 1L) * r.Width * r.Height * 4 < int.MaxValue));
        });
        var read = WorkRecording.Read(File.ReadAllText(Path.Combine(folders.Out, "記録.json")));
        Assert.Equal(JsonSerializer.Serialize(recordings), JsonSerializer.Serialize(read));

        // Every file that an assignment names is there, and the three substances are used.
        var emm = projects.Single(p => p.Name == "alicia_ray").Emm!;
        var named = emm.Split("\r\n").Where(l => l.EndsWith(".fx", StringComparison.Ordinal)).Select(l => l[(l.IndexOf(" = ", StringComparison.Ordinal) + 3)..]).Distinct().ToList();
        Assert.All(named, f => Assert.True(File.Exists(Path.Combine(folders.Mmd, f)), f));
        Assert.All(new[] { "material_skin.fx", "material_hair.fx", "material_cloth.fx" }, f => Assert.Contains(named, n => n.EndsWith(f, StringComparison.Ordinal)));
        Assert.Contains("Pmd3[8] = ray-mmd\\materials\\Skin\\material_skin.fx", emm);
    }

    /// <summary>What counts as done: a recording that only says so would never be made again.</summary>
    [Fact]
    public void Recording_IsDoneOnlyWhenAllIsThere()
    {
        var recordings = All().Recordings;
        using var folder = new TempFolder();
        string Make(params string[] parts) => Directory.CreateDirectory(Path.Combine([folder.Path, .. parts])).FullName;
        var motion = Make("動き");
        List<(string Name, bool IsDone)> expected = [];

        Add("alicia_pictures", _ => { }, isDone: true);
        Add("alicia_sound", _ => { }, isDone: true);
        Add("alicia", f =>
        {
            File.Delete(Path.Combine(f, "motion.bin"));
            Done(f, 1);
        });
        Add("look_edge", f => Array.ForEach(Directory.GetFiles(f, "*.png"), p => File.WriteAllBytes(p, [])));
        Add("look_shadow", f => PngWriter.Save(Path.Combine(f, "image_000030.png"), new Image(480, 270, new byte[480 * 270 * 4])));
        Add("look_noself", f => File.Delete(Path.Combine(f, "motion.bin")));
        Add("look_additive", f => Done(f, 40));
        // As many frames as asked for, but one of them twice and another one never.
        Add("look_materials", f => File.WriteAllBytes(Path.Combine(f, "motion.bin"), Motion([.. Enumerable.Range(0, 32).Select(i => i == 7 ? 6 : i)])));
        Add("ik_bones", f =>
        {
            using var file = File.OpenWrite(Path.Combine(f, "motion.bin"));
            file.SetLength(file.Length - 5);
        });
        Add("sample1_noaa", f => File.WriteAllText(Path.Combine(f, "done.txt"), "failures=1\r\nframes=102\r\n"));

        Assert.All(expected, e => Assert.Equal(e.IsDone, RecordingCheck.Problem(recordings.Single(r => r.Name == e.Name), Path.Combine(motion, e.Name, "run")) is null));

        // MMD leaves the sound out without a word when a film does not begin with frame 0.
        var film = Path.Combine(motion, "alicia_sound", "run", "sound.avi");
        using (var file = File.OpenWrite(film))
        {
            file.Write("RIFF    AVI strh    vidsstrh    text"u8);
        }

        Assert.Contains("no sound", RecordingCheck.Problem(recordings.Single(r => r.Name == "alicia_sound"), Path.Combine(motion, "alicia_sound", "run")));

        // One without its sound, which is the last thing to be put there.
        File.WriteAllBytes(film, []);
        Assert.NotNull(RecordingCheck.Problem(recordings.Single(r => r.Name == "alicia_sound"), Path.Combine(motion, "alicia_sound", "run")));

        void Add(string name, Action<string> spoil, bool isDone = false)
        {
            var run = Make("動き", name, "run");
            MakeRecording(run, recordings.Single(r => r.Name == name));
            spoil(run);
            expected.Add((name, isDone));
        }

        static void Done(string folder, int frames) => File.WriteAllText(Path.Combine(folder, "done.txt"), $"failures=0\r\nframes={frames}\r\nunpresented=0\r\n");
    }

    /// <summary>The menu is always set, and to what the PMM of the recording has, unless something else is tried.</summary>
    [Fact]
    public void Plan_SaysWhatTheMenuIsSetTo()
    {
        var recordings = All().Recordings;
        Assert.Equal(["sample1_noaa", "sample1_framelog"], recordings.Where(r => !r.Antialiasing).Select(r => r.Name));
        Assert.All(recordings.Where(r => r.Name is not ("sample1_framelog" or "sample1_tall")), r => Assert.Equal(PmmFiles.Read(File.ReadAllBytes(r.Project)).Settings.ScreenCapture, r.ScreenCapture));
    }

    /// <summary>What the recorder and the script leave behind, with nothing in the frames.</summary>
    private static void MakeRecording(string folder, WorkRecording recording)
    {
        int[] frames = [.. recording.Ranges.SelectMany(r => Enumerable.Range(r[0], r[1] - r[0] + 1)), 0];
        File.WriteAllBytes(Path.Combine(folder, "motion.bin"), Motion(frames));
        File.WriteAllText(Path.Combine(folder, "done.txt"), $"failures=0\r\nframes={frames.Length}\r\nunpresented=0\r\n");
        foreach (var image in recording.Images)
        {
            PngWriter.Save(Path.Combine(folder, $"image_{image:D6}.png"), new Image(recording.Width, recording.Height, new byte[recording.Width * recording.Height * 4]));
        }

        if (recording.KeepsSound)
        {
            using var film = File.Create(Path.Combine(folder, "sound.avi"));
            film.Write("RIFF    AVI strh    vidsstrh    auds"u8);
            film.SetLength((frames.Length * (long)recording.Width * recording.Height * 4) + 1000);
        }
    }

    private static byte[] Motion(int[] frames)
    {
        using var file = new MemoryStream();
        file.Write("MMDMOT01"u8);
        foreach (var frame in frames)
        {
            var record = new byte[8 + (3 * 4) + (3 * 64) + (15 * 4) + 8];
            BitConverter.TryWriteBytes(record, 3);
            BitConverter.TryWriteBytes(record.AsSpan(4), record.Length - 8);
            BitConverter.TryWriteBytes(record.AsSpan(8), frame / 30f);
            file.Write(record);
        }

        return file.ToArray();
    }

    [Fact]
    public void Emm_NamesMaterialsAfterTheirObject()
    {
        var (a, b) = (new ProjectAccessory(@"C:\mmd\a.x"), new ProjectAccessory(@"C:\mmd\b.x"));
        var emm = new Emm(@"C:\mmd", new Project { Accessories = { a, b } });
        emm.Offscreen("Map", a.Path, [(b.Path, @"C:\mmd\b.fx")], [(b.Path, 3, @"C:\mmd\c.fx"), (b.Path, 1, @"C:\mmd\d.fx")]);

        Assert.EndsWith("Owner = Acs1\r\nAcs1.show = false\r\nAcs2 = b.fx\r\nAcs2.show = true\r\nAcs2[1] = d.fx\r\nAcs2[3] = c.fx\r\n\r\n", emm.ToString());
    }

    /// <summary>
    /// ray-mmd hides in EnvLightMap all whose names are not like sky*box*.*. MME wrote this line for Time of day.pmx when it got an effect there; without
    /// it nothing lights the scene, and what is transparent glows.
    /// </summary>
    [Fact]
    public void Emm_ShowsWhatHasAnEffect_AlsoWhenTheTargetHidesItByItself()
    {
        var (ray, sky) = (new ProjectAccessory(@"C:\mmd\ray.x"), new ProjectAccessory(@"C:\mmd\Time of day.x"));
        var emm = new Emm(@"C:\mmd", new Project { Accessories = { ray, sky } });
        emm.Offscreen("EnvLightMap", ray.Path, (sky.Path, @"C:\mmd\Time of lighting.fx"));

        Assert.EndsWith("Owner = Acs1\r\nAcs1.show = false\r\nAcs2 = Time of lighting.fx\r\nAcs2.show = true\r\n\r\n", emm.ToString());
    }

    /// <summary>A film as MMD writes it: pieces of sound between the pictures.</summary>
    [Fact]
    public void AviSound_IsPutTogether()
    {
        static byte[] Chunk(string name, params byte[][] parts)
        {
            byte[] body = [.. parts.SelectMany(p => p)];
            return [.. Encoding.ASCII.GetBytes(name), .. BitConverter.GetBytes(body.Length), .. body, .. new byte[body.Length & 1]];
        }

        static byte[] Text(string text) => Encoding.ASCII.GetBytes(text);
        byte[] format = [1, 0, 1, 0, .. BitConverter.GetBytes(8000), .. BitConverter.GetBytes(16000), 2, 0, 16, 0];
        byte[] Stream(string kind, byte[] what) => Chunk("LIST", Text("strl"), Chunk("strh", Text(kind), new byte[52]), Chunk("strf", what));
        using var folder = new TempFolder();
        var film = folder.Write("a.avi", Chunk("RIFF", Text("AVI "),
            Chunk("LIST", Text("hdrl"), Chunk("avih", new byte[56]), Stream("vids", new byte[40]), Stream("auds", format)),
            Chunk("LIST", Text("movi"), Chunk("00db", new byte[12]), Chunk("01wb", [1, 2, 3, 4]), Chunk("00db", new byte[12]), Chunk("01wb", [5, 6]))));

        var (sound, pictures) = AviSound.Read(film);

        Assert.Equal((1, 8000, 16, 2), (sound.Channels, sound.SampleRate, sound.BitsPerSample, pictures));
        Assert.Equal<byte>([1, 2, 3, 4, 5, 6], sound.Samples);
    }
}
