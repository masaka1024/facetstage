using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using VsqNote = FacetStage.Formats.VsqNote;

namespace FacetStage.Tests;

/// <summary>All that can be done to a project, each with numbers and places by chance.</summary>
internal sealed partial class RoundTrip
{
    private KeyClipboard? _keys;
    private PoseCopy? _pose;

    /// <summary>Something that a user can do.</summary>
    /// <param name="Covers">The functions of FacetStage.Edit that it tries, as "class.function".</param>
    /// <param name="Make">Null when there is nothing to do it to. What it gives makes the same of the same project each time.</param>
    internal sealed record Operation(string Name, int Weight, string[] Covers, Func<RoundTrip, Func<PmmDocument, PmmDocument>?> Make)
    {
        /// <summary>No edit, only what is selected.</summary>
        public bool Selects { get; init; }

        /// <summary>Many can come while the button of the mouse is held.</summary>
        public bool IsDrag { get; init; }

        /// <summary>What it gives is there to be saved: each time that is done at once, and read again.</summary>
        public bool IsSaved { get; init; }

        /// <summary>In place of <see cref="Make"/> for what the session does itself.</summary>
        public Func<RoundTrip, Action<EditSession>>? Goes { get; init; }

        /// <summary>In place of <see cref="Make"/> for what changes a model itself, which no .pmm can have.</summary>
        public Func<RoundTrip, Func<ProjectContent, ProjectContent>?>? Drafts { get; init; }
    }

    internal static readonly ImmutableArray<Operation> Operations =
    [
        // What is selected, and where the user is.
        Selecting("select keys", 8, ["KeySelection.Keys"], run =>
        {
            var (tracks, from, mode) = (run.SomeTracks(), run.Frame(), run.Any<SelectMode>());
            var to = run.OneIn(3) ? int.MaxValue : from + run._random.Next(40);
            return d => KeySelection.Keys(d, tracks, from, to, mode);
        }),
        Selecting("select none", 2, ["KeySelection.None"], _ => KeySelection.None),
        Selecting("toggle keys", 2, ["KeySelection.Toggle"], run => (run.SomeTracks(), run.Frame()) is var (tracks, frame) ? d => KeySelection.Toggle(d, tracks, frame) : null),
        Selecting("choose a row", 2, ["KeySelection.Row"], run => run.Of(TimelineRows.Of(run.Document)) is { } row ? d => KeySelection.Row(d, row) : null),
        Selecting("open a group", 6, ["TimelineRows.SetOpen"], run =>
            !run.Document.View.IsEditingCamera && run.Of([.. TimelineRows.Of(run.Document).Where(r => r.IsGroup && r.Group < run.Document.Models[run.Document.View.SelectedModel].Panel.OpenFrames.Length)]) is { } row
                ? d => TimelineRows.SetOpen(d, TimelineMarks.None, row.Group, !row.IsOpen).Document : null),
        Selecting("select bones", 5, ["KeySelection.Bones"], run =>
            run.Model() is { } m && run.SomeBones(m) is { Length: > 0 } bones && run.Any<SelectMode>() is var mode ? d => KeySelection.Bones(d, m, bones, mode) : null),
        Selecting("select all bones", 2, ["KeySelection.AllBones"], run => run.Model() is { } m ? d => KeySelection.AllBones(d, m) : null),
        Selecting("select changed bones", 2, ["KeySelection.Unregistered"], run => run.Model() is { } m ? d => KeySelection.Unregistered(d, m) : null),
        // Often, as there are few and mostly the one is taken that is chosen already.
        Selecting("choose an expression", 9, ["KeySelection.Morph"], run => run.Model() is { } m && run.Morph(m) is { } morph ? d => KeySelection.Morph(d, m, morph) : null),
        Selecting("select a range", 3, ["KeyRanges.Select"], run =>
            run.Of(KeyRanges.Targets(run.Document, 0)) is { } target && (run.Frame(), run.Frame()) is var (from, to) ? d => KeyRanges.Select(d, target, from, to) : null),
        Selecting("select all keys", 3, ["KeyRanges.SelectAll"], run => run.Any<TrackKind>() is var kind && run.OneIn(2) is var isAll ? d => KeyRanges.SelectAll(d, t => isAll || t.Kind == kind) : null),
        Selecting("select columns", 2, ["KeyRanges.SelectColumns"], _ => KeyRanges.SelectColumns),
        Selecting("select bones with bodies", 2, ["PhysicsKeys.SelectBones"], run => run.Model() is { } m ? d => PhysicsKeys.SelectBones(d, m) : null),
        Selecting("select keys with physics", 2, ["PhysicsKeys.SelectKeys"], run => run.Model() is { } m ? d => PhysicsKeys.SelectKeys(d, m) : null),
        new("go to a frame", 5, [], _ => null) { Goes = run => run.Frame() is var frame ? edit => edit.GoTo(frame) : throw new InvalidOperationException() },
        new("work on another", 5, [], _ => null)
        {
            Goes = run => run._random.Next(-1, run.Document.Models.Length) is var place && place < 0 ? edit => edit.WorkOn(null) : edit => edit.WorkOn(place),
        },

        // Keys.
        new("register", 9, ["KeyEdits.Register"], run =>
        {
            var (tracks, frame, options) = (run.SomeTracks(), run.OneIn(3) ? run.Frame() : run.Document.Settings.CurrentFrame, run.Options());
            return d => KeyEdits.Register(d, tracks, frame, options);
        }),
        new("delete keys", 2, ["KeyEdits.Delete"], run => run.OneIn(2) is var sets ? d => KeyEdits.Delete(d, sets) : null),
        new("move keys", 4, ["KeyEdits.Move"], run => run._random.Next(-30, 31) is var frames ? d => KeyEdits.Move(d, frames) : null) { IsDrag = true },
        new("move keys of some rows", 2, ["KeyEdits.MoveOnly"], run => (run.SomeTracks(), run._random.Next(1, 20)) is var (tracks, frames) ? d => KeyEdits.MoveOnly(d, frames, tracks) : null),
        new("scale", 3, ["KeyBatches.Scale"], run =>
            (run._random.Next(60), run._random.Next(1, 60), run._random.Next(2, 40) / 10m, run.Any<KeyParts>()) is var (from, length, factor, parts) ? d => KeyBatches.Scale(d, from, from + length, factor, parts) : null),
        new("insert a frame", 2, ["KeyBatches.InsertFrame"], run => (run.Frame(), run.Any<KeyParts>()) is var (frame, parts) ? d => KeyBatches.InsertFrame(d, frame, parts) : null),
        new("remove a frame", 2, ["KeyBatches.RemoveFrame"], run => (run.Frame(), run.Any<KeyParts>()) is var (frame, parts) ? d => KeyBatches.RemoveFrame(d, frame, parts) : null),
        new("remove needless keys", 2, ["KeyBatches.RemoveNeedless"], _ => d => KeyBatches.RemoveNeedless(d, out var _)),
        new("copy and paste", 6, ["KeyClipboard.Paste"], run =>
        {
            // Often what was copied long ago, from another model or one that has gone.
            run._keys = run._keys is null || run.OneIn(2) ? KeyClipboard.Copy(run.Document) : run._keys;
            var (keys, frame, kind) = (run._keys, run.Frame(), run.Any<PasteKind>());
            return d => keys.IsEmpty ? d : keys.Paste(d, frame, kind);
        }),
        new("curves", 4, ["CurveEdits.Set"], run =>
        {
            var (target, curve) = (run.Any<CurveTarget>(), new KeyCurve(run.Byte(), run.Byte(), run.Byte(), run.Byte()));
            return d => CurveEdits.Set(d, target, curve);
        }) { IsDrag = true },
        new("correct bones", 3, ["KeyCorrections.Correct"], run =>
        {
            var (times, plus, turns, more) = (Vector3.One + run.Vector(0.5f), run.Vector(3), run.OneIn(2) ? Vector3.One : Vector3.One + run.Vector(0.5f), run.OneIn(2) ? Vector3.Zero : run.Vector(30));
            return d => KeyCorrections.Correct(d, times, plus, turns, more);
        }),
        new("correct expressions", 2, ["KeyCorrections.CorrectMorphs"], run => (run.Number(2), run.Number(1)) is var (times, plus) ? d => KeyCorrections.CorrectMorphs(d, times, plus) : null),
        new("correct the camera", 2, ["KeyCorrections.CorrectCamera"], run =>
        {
            var by = new CameraCorrection((Vector3.One, run.Vector(5)), (Vector3.One + run.Vector(0.5f), run.Vector(20)), (1 + run.Number(1), run.Number(5)), (1, run._random.Next(-20, 20)));
            return d => KeyCorrections.CorrectCamera(d, by);
        }),
        new("add to the centre", 3, ["KeyCorrections.AddCentreBias"], run => run.Vector(4) is var move ? d => KeyCorrections.AddCentreBias(d, move) : null),
        new("physics keys", 3, ["PhysicsKeys.Convert"], run => run.Model() is { } m && run.OneIn(2) is var isOff ? d => PhysicsKeys.Convert(d, m, isOff) : null),

        // A pose.
        new("a bone", 7, ["PoseEdits.SetBone"], run => run.Model() is { } m && run.Bone(m) is { } bone && (run.Vector(9), run.Turn()) is var (move, turn) ? d => PoseEdits.SetBone(d, m, bone, move, turn) : null)
            { IsDrag = true },
        new("an expression", 4, ["PoseEdits.SetMorph"], run => run.Model() is { } m && run.Morph(m) is { } morph && run._random.NextSingle() is var weight ? d => PoseEdits.SetMorph(d, m, morph, weight) : null)
            { IsDrag = true },
        new("mirror bones", 2, ["PoseEdits.Mirror"], run => run.Model() is { } m && run.SomeBones(m) is { Length: > 0 } bones ? d => PoseEdits.Mirror(d, m, bones) : null),
        new("reset bones", 2, ["PoseEdits.Reset"], run => run.Model() is { } m && run.SomeBones(m) is { Length: > 0 } bones ? d => PoseEdits.Reset(d, m, bones) : null),
        new("copy and paste a pose", 3, ["PoseCopy.Paste"], run =>
        {
            if (run.Model() is not { } from || run.Model() is not { } to)
            {
                return null;
            }

            run._pose = run._pose is null || run.OneIn(2) ? PoseCopy.Of(run.Document, from, run.SomeBones(from)) : run._pose;
            var (pose, isMirrored) = (run._pose, run.OneIn(2));
            return d => pose.Paste(d, to, isMirrored);
        }),
        Dragging("drag along an axis", ["BoneDrags.Along"], run =>
            (run.Any<DragAxis>(), run.Number(50), run.Any<DragSpace>()) is var (axis, amount, space) ? (drag, d) => drag.Along(d, axis == DragAxis.Free ? DragAxis.MoveX : axis, amount, space) : throw new InvalidOperationException()),
        Dragging("drag bones", ["BoneDrags.Move"], run => run.Vector(5) is var way ? (drag, d) => drag.Move(d, way) : throw new InvalidOperationException()),
        Dragging("turn bones", ["BoneDrags.Turn"], run => (Vector3.Normalize(run.Vector(1) + new Vector3(0, 0, 2)), run.Number(3)) is var (axis, angle) ? (drag, d) => drag.Turn(d, axis, angle) : throw new InvalidOperationException()),
        new("register all expressions", 2, ["MorphEdits.RegisterAll"], run => run.Model() is { } m && run.Options() is var options ? d => MorphEdits.RegisterAll(d, m, options) : null),
        new("reset expressions", 2, ["MorphEdits.Reset"], run => run.Model() is { } m ? d => MorphEdits.Reset(d, m) : null),
        new("remove keys of a part", 2, ["MorphEdits.RemoveKeys"], run => run.Model() is { } m && run._random.Next(4) is var part ? d => MorphEdits.RemoveKeys(d, m, part) : null),

        // Songs and eyes. The window has them for the model that is worked on, and only when that can: so they are tried often.
        new("lips to a song", 8, ["LipSync.Apply"], run => run.WorkedOn is { } m && LipSync.HasMouth(run.Document, m) && run.Song() is var song ? d => LipSync.Apply(d, m, song, 0).Document : null),
        new("shift the lips", 8, ["LipSync.Shift"], run => run.WorkedOn is { } m && (run.OneIn(8) ? run._random.Next(-KeyEdits.LastFrame, KeyEdits.LastFrame + 1) : run._random.Next(-40, 41)) is var frames
            ? d => LipSync.Shift(d, m, frames) : null),
        new("blink", 7, ["Blink.Apply"], run => run.WorkedOn is { } m && Blink.IsPossible(run.Document, m) && new BlinkOptions(run.Frame(), run.Frame(), run._random.Next()) is var options
            ? d => Blink.Apply(d, m, options) : null),

        // Models.
        new("add a model", 4, ["ModelEdits.AddModel"], run => run.Document.Models.Length < MostModels && run.Of([.. run._files.OrderBy(f => f.Key, StringComparer.Ordinal)]) is var (file, data) && file is not null
            ? d => ModelEdits.AddModel(d, file, data) : null),
        new("remove a model", 2, ["ModelEdits.RemoveModel"], run => run.Model() is { } m ? d => ModelEdits.RemoveModel(d, m) : null),
        new("show a model", 2, ["ModelEdits.Show"], run => run.Model() is { } m ? d => ModelEdits.Show(d, m, !d.Models[m].IsVisible) : null),
        new("add up a model", 2, ["ModelEdits.SetAdditive"], run => run.Model() is { } m ? d => ModelEdits.SetAdditive(d, m, !d.Models[m].IsAdditive) : null),
        new("shadow of a model", 2, ["ModelEdits.SetSelfShadow"], run => run.Model() is { } m ? d => ModelEdits.SetSelfShadow(d, m, !d.Models[m].HasSelfShadow) : null),
        new("edge", 2, ["ModelEdits.SetEdgeSize"], run => run.Model() is { } m && run._random.NextSingle() * 3 is var size ? d => ModelEdits.SetEdgeSize(d, m, size) : null) { IsDrag = true },
        new("IK", 3, ["ModelEdits.SetIk"], run => run.Model() is { } m && run.Document.Models[m].IkBones.Length is > 0 and var count && run._random.Next(count) is var ik
            ? d => ModelEdits.SetIk(d, m, ik, !d.Models[m].Now.Ik[ik]) : null),
        new("outer parent", 5, ["ModelEdits.SetParent"], run =>
        {
            if (run.Model() is not { } m)
            {
                return null;
            }

            var (bone, parent, options) = (run.Of(run.Document.Models[m].ParentableBones), run.Parent(), run.Options());
            var pose = run.OneIn(3) ? run.Pose() : null;
            return d => ModelEdits.SetParent(d, m, bone, parent, pose, options);
        }),
        new("order of drawing", 2, ["ModelEdits.SetDrawOrder"], run => run.Mixed(run.Document.Models.Length) is var order ? d => ModelEdits.SetDrawOrder(d, order) : null),
        new("order of calculating", 2, ["ModelEdits.SetCalculationOrder"], run => run.Mixed(run.Document.Models.Length) is var order ? d => ModelEdits.SetCalculationOrder(d, order) : null),

        // Accessories.
        new("add an accessory", 4, ["ModelEdits.AddAccessory"], run =>
        {
            if (run.Document.Accessories.Length >= MostAccessories)
            {
                return null;
            }

            var file = run.Of(run._accessories)!;
            var place = file.EndsWith(".vac", StringComparison.Ordinal) ? new VacData("飾り", "a.x", 2, run.Vector(5), run.Vector(1), "センター") : null;
            return d => ModelEdits.AddAccessory(d, file, null, place);
        }),
        new("remove an accessory", 2, ["ModelEdits.RemoveAccessory"], run => run.Accessory() is { } a ? d => ModelEdits.RemoveAccessory(d, a) : null),
        new("list of accessories", 3, ["ModelEdits.SetAccessories"], run =>
        {
            var (order, first, name) = (run.Mixed(run.Document.Accessories.Length), run._random.Next(run.Document.Accessories.Length + 2), $"名前{run._random.Next(9)}");
            return d => ModelEdits.SetAccessories(d, [.. order.Select((place, i) => (place, i == 0 ? name : d.Accessories[place].Name.Text))], first);
        }),
        new("an accessory", 5, ["SceneEdits.SetAccessory"], run =>
        {
            if (run.Accessory() is not { } a)
            {
                return null;
            }

            var now = new PmmAccessoryKey(0, run.OneIn(2), run._random.Next(101), run.Parent(), run.Vector(20), run.Vector(3), run._random.NextSingle() * 10, run.OneIn(2), false);
            return d => SceneEdits.SetAccessory(d, a, now);
        }) { IsDrag = true },
        new("add up an accessory", 2, ["SceneEdits.SetAdditive"], run => run.Accessory() is { } a ? d => SceneEdits.SetAdditive(d, a, !d.Accessories[a].IsAdditive) : null),

        // What is around them.
        new("camera", 4, ["SceneEdits.SetCamera"], run =>
        {
            var now = new PmmCameraNow(run.Vector(20), new Vector3(0, 0, run.Number(90)), run.Vector(3), run.OneIn(4), run.Document.CameraNow.Follow);
            var angle = run._random.Next(SceneEdits.LeastViewAngle, SceneEdits.MostViewAngle + 1);
            return d => SceneEdits.SetCamera(d, now, angle);
        }) { IsDrag = true },
        new("place of the camera", 2, ["SceneEdits.ChangeCamera"], run => run.Vector(9) is var place ? d => SceneEdits.ChangeCamera(d, now => now with { Position = place }) : null),
        new("camera follows", 3, ["SceneEdits.Follow"], run => (run.Parent(), run.Vector(9)) is var (parent, place) ? d => SceneEdits.Follow(d, parent, place) : null),
        new("reset the camera", 2, ["SceneEdits.ResetCamera"], _ => SceneEdits.ResetCamera),
        new("camera from a side", 2, ["CameraDrags.Look"], run => run.Any<ViewSide>() is var side ? d => CameraDrags.Look(d, side) : null),
        new("drag the camera", 3, ["CameraDrags.Change"], run =>
        {
            var (x, y, way) = (run.Number(200), run.Number(200), run._random.Next(3));
            return d => CameraDrags.Change(d, view => way switch { 0 => CameraDrags.Turned(view, x, y, false), 1 => CameraDrags.Slid(view, x, y, 1), _ => CameraDrags.Zoomed(view, x / 50) });
        }) { IsDrag = true },
        // Often, as the light mostly stands as it is reset to: undo and other frames bring that back.
        new("light", 5, ["SceneEdits.SetLight"], run => new PmmLightNow(run.Vector(1), run.Vector(1)) is var now ? d => SceneEdits.SetLight(d, now) : null) { IsDrag = true },
        new("reset the light", 6, ["SceneEdits.ResetLight"], _ => SceneEdits.ResetLight),
        new("self shadow", 2, ["SceneEdits.SetSelfShadow"], run => (run._random.Next(3), SceneEdits.ShadowDistance(run._random.Next(SceneEdits.MostShadowRange + 1))) is var (mode, distance)
            ? d => SceneEdits.SetSelfShadow(d, mode, distance) : null),
        new("gravity", 2, ["SceneEdits.SetGravity"], run => new PmmGravityNow(run.Number(20), run._random.Next(100), run.Vector(1), run.OneIn(2)) is var now ? d => SceneEdits.SetGravity(d, now) : null),
        new("settings", 4, ["SceneEdits.SetSettings"], run =>
        {
            var (which, number, isOn, sound) = (run._random.Next(14), run._random.Next(256), run.OneIn(2), run.Of(run._sounds)!);
            return d => SceneEdits.SetSettings(d, s => which switch
            {
                0 => s with { PhysicsMode = number % 4 },
                1 => s with { ShowsAxes = isOn },
                2 => s with { ShowsGroundShadow = isOn, IsGroundShadowTransparent = !isOn },
                3 => s with { ShowsSelfShadow = isOn },
                4 => s with { EdgeColor = (number, 255 - number, number / 2) },
                5 => s with { GroundShadowStrength = number / 100f },
                6 => s with { HasBlackBackground = isOn },
                7 => s with { HasPhysicsFloor = isOn },
                8 => s with { PlaysSound = isOn, SoundFile = isOn ? sound : "" },
                9 => s with { Film = new PmmBackground(@"C:\動画.avi", number, -number, 1.5f, isOn) },
                10 => s with { Picture = new PmmBackground(@"C:\背景.bmp", -number, number, 0.5f, isOn) },
                11 => s with { FrameRate = isOn ? 30 : 60 },
                12 => s with { ShowsInformation = isOn, ScreenCapture = number % 4 },
                _ => s with { Repeats = isOn, StaysWhereStopped = !isOn, PlayFrom = number, PlayTo = number * 2 },
            });
        }),
        new("size of the picture", 2, ["SceneEdits.SetOutputSize"], run => (run._random.Next(1, 4000), run._random.Next(1, 3000)) is var (width, height) ? d => SceneEdits.SetOutputSize(d, width, height) : null),

        // What is behind the scene.
        new("load a background", 2, ["BackdropEdits.Load"], run => (run.OneIn(2), $@"C:\背景\{run._random.Next(3)}.avi", run._random.Next(1, 4000), run._random.Next(1, 3000)) is var (isFilm, file, width, height)
            ? d => BackdropEdits.Load(d, isFilm, file, width, height) : null),
        new("show a background", 2, ["BackdropEdits.Show"], run => (run.OneIn(2), run.OneIn(2)) is var (isFilm, isShown) ? d => BackdropEdits.Show(d, isFilm, isShown) : null),
        new("place a background", 4, ["BackdropEdits.Place"], run => (run.OneIn(2), run._random.Next(-2000, 2000), run._random.Next(-2000, 2000), run.Number(9)) is var (isFilm, x, y, size)
            ? d => BackdropEdits.Place(d, isFilm, x, y, size) : null) { IsDrag = true },
        new("drag a background", 4, ["BackdropDrag.Change"], run =>
        {
            var isFilm = run.OneIn(2);
            var drag = new BackdropDrag(BackdropEdits.Of(run.Document, isFilm), isFilm, (320, 180), 930);
            drag.Move(run._random.Next(-9, 9), run._random.Next(-9, 9));
            drag.Resize(run._random.Next(-9, 9));
            return drag.Change;
        }) { IsDrag = true },

        // Files.
        new("motion of a model", 4, ["MotionFiles.LoadMotion"], run =>
        {
            if (run.Model() is not { } from || run.WorkedOn is not { } to || run.Saved("m.vmd", file => MotionFiles.Save(file, MotionFiles.SaveMotion(run.Document, from)), VmdReader.Read) is not { } motion)
            {
                return null;
            }

            var frame = run.Frame();
            return d => MotionFiles.LoadMotion(d, to, motion, frame, []);
        }),
        new("bake", 4, ["BakeEdits.Apply"], run =>
        {
            // As the program: some models or all, and only with physics.
            if (run.Document.Settings.PhysicsMode == (int)PhysicsMode.Off || run.SwingingModels() is not { Length: > 0 } swinging)
            {
                return null;
            }

            int[] some = [.. swinging.Where(_ => run.OneIn(2))];
            var (baked, last, mode) = run.Bake(run.Document, some.Length > 0 ? some : swinging);
            return d =>
            {
                var after = BakeEdits.Apply(d, baked, last, mode);
                Assert.All(baked, model => Assert.True(BakeEdits.IsBaked(after.Models[model.Model])));
                return after;
            };
        }) { IsSaved = true },
        new("motion with the swing", 4, ["BakeEdits.WithOnOffMode"], run =>
        {
            if (run.WorkedOn is not { } model || !run.SwingingModels().Contains(model))
            {
                return null;
            }

            // The motion of the baked model, through its file, into the model as it is here.
            var document = run.Document with { Settings = run.Document.Settings with { PhysicsMode = (int)PhysicsMode.Always } };
            var (baked, last, mode) = run.Bake(document, [model]);
            var (after, part) = (BakeEdits.Apply(document, baked, last, mode), run.Any<BakedPart>());
            var motion = run.Saved("b.vmd", file => MotionFiles.Save(file, BakedMotions.Of(after, baked[0], part)), VmdReader.Read)!;
            Assert.True(BakeEdits.NeedsOnOffMode(document, model, motion));
            var frame = run.OneIn(2) ? 0 : run.Frame();
            return d => BakeEdits.WithOnOffMode(MotionFiles.LoadMotion(d, model, motion, frame, []));
        }) { IsSaved = true },
        new("motion of the camera", 4, ["MotionFiles.LoadCamera"], run =>
        {
            if (run.WorkedOn is not null || run.Saved("c.vmd", file => MotionFiles.Save(file, MotionFiles.SaveCamera(run.Document)), VmdReader.Read) is not { } motion)
            {
                return null;
            }

            var frame = run.Frame();
            return d => MotionFiles.LoadCamera(d, motion, frame);
        }),
        new("pose from a file", 4, ["MotionFiles.LoadPose"], run =>
            run.Model() is { } from && run.WorkedOn is { } to && run.Saved("p.vpd", file => MotionFiles.Save(file, MotionFiles.SavePose(run.Document, from)), VpdReader.Read) is { } pose
                ? d => MotionFiles.LoadPose(d, to, pose, []) : null),

        // The models themselves.
        Drafting("english names", 4, "ModelDraftEdits.SetNames", run => run.Model() is { } m && run.Document.Models[m].Data is { } data && run.OneIn(4) is var isBack && $"Name {run._random.Next(99)}" is var name ? content =>
        {
            var names = EnglishNames.Of(isBack ? data.Original : data);
            return ModelDraftEdits.SetNames(content, m, isBack ? names : names with { Model = name, Bones = [.. names.Bones.Select((bone, i) => i % 3 == 0 ? name : bone)] });
        } : null),
        Drafting("toons", 6, "ModelDraftEdits.SetToons", run =>
        {
            if (run.Model() is not { } m || run.Document.Models[m].Data?.Original is not { } data || run.Of([.. ModelToons.NumberOfMaterials(data).Where(number => number >= 0).Distinct()]) is var number && data.Materials.Length == 0)
            {
                return null;
            }

            var name = ModelToons.NameOf(run._random.Next(ModelToons.Count));
            return content => ModelDraftEdits.SetToons(content, m, (ModelDraftEdits.Of(content, m).Toons ?? ModelToons.Of(data)).SetItem(number, name));
        }),
        Drafting("use the saved model", 4, "ModelDraftEdits.Use", run =>
        {
            if (run.Model() is not { } m || run.Document.Models[m].Data is not { } data)
            {
                return null;
            }

            var (file, saved) = run.SavedModel(data, ModelDraftEdits.Of(run._session.Content, m));
            run._files[file] = saved;
            return content => ModelDraftEdits.Use(content, m, file, saved);
        }),
    ];

    private static Operation Drafting(string name, int weight, string covers, Func<RoundTrip, Func<ProjectContent, ProjectContent>?> make) => new(name, weight, [covers], _ => null) { Drafts = make };

    /// <summary>One that is in no file is only made again, as if it had been read.</summary>
    private (string File, ModelData Data) SavedModel(ModelData data, ModelDraft draft)
    {
        var name = $"保存{_files.Count}{ModelSaver.EndingOf(data)}";
        if (data.SourceFile is null)
        {
            return ($@"C:\{name}", new ModelData
            {
                Name = data.Name, NameEnglish = data.NameEnglish, HasEnglish = data.HasEnglish, Bones = data.Bones, IkOrder = data.IkOrder, Morphs = data.Morphs, Materials = data.Materials, DisplayFrames = data.DisplayFrames,
                RigidBodies = data.RigidBodies, Joints = data.Joints,
            });
        }

        var file = Path.Combine(_folder.Path, name);
        ModelSaver.Save(data, draft, file, [], path => _files.ContainsKey(path) ? "使っている" : null, mayReplace: true);
        return (file, ModelLoader.Load(file));
    }

    private static Operation Selecting(string name, int weight, string[] covers, Func<RoundTrip, Func<PmmDocument, PmmDocument>?> make) => new(name, weight, covers, make) { Selects = true };

    /// <summary>In the picture, with the bones that are selected. Often, as mostly none is that could be dragged.</summary>
    private static Operation Dragging(string name, string[] covers, Func<RoundTrip, Func<BoneDrags, PmmDocument, PmmDocument>> make) => new(name, 6, covers, run =>
    {
        if (run.Model() is not { } model || run.Pose() is not { } pose)
        {
            return null;
        }

        var (drag, change) = (BoneDrags.Take(run.Document, pose, model, moves: !name.StartsWith("turn", StringComparison.Ordinal)), make(run));
        return drag is null ? null : d => change(drag, d);
    });

    private bool OneIn(int count) => _random.Next(count) == 0;

    private byte Byte() => (byte)_random.Next(128);

    private float Number(float most) => (_random.NextSingle() * 2 * most) - most;

    private Vector3 Vector(float most) => new(Number(most), Number(most), Number(most));

    private Quaternion Turn() => Quaternion.Normalize(new Quaternion(Vector(1), 1.5f));

    /// <summary>Mostly where the keys are, and now and then far away.</summary>
    private int Frame() => OneIn(12) ? _random.Next(KeyEdits.LastFrame + 1) : _random.Next(60);

    /// <summary>Notes of any length, that can overlap, with breath and what is no sound of Japanese among them; now and then up to behind the last frame, or none at all.</summary>
    private VsqTrack Song()
    {
        string[] sounds = ["a", "k a", "i", @"p\' i", "M", "s M", "e", "4 e", "o", "w o", "n", @"N\", "br1", "Sil", "-", "V"];
        var longest = OneIn(20) ? 25_000 : 5;
        return new VsqTrack("", [.. Enumerable.Range(0, _random.Next(30)).Select(_ => _random.NextDouble() * longest).Order()
            .Select(start => new VsqNote(start, start + (_random.NextDouble() * _random.NextDouble()), "ら", Of(sounds)!))]);
    }

    private RegisterOptions Options() => new(OneIn(2), OneIn(2));

    private T Any<T>() where T : struct, Enum => Of(Enum.GetValues<T>());

    private T? Of<T>(IReadOnlyList<T> items) => items.Count == 0 ? default : items[_random.Next(items.Count)];

    /// <summary>What a file is for: in カメラ編 none.</summary>
    private int? WorkedOn => Document.View is { IsEditingCamera: false, SelectedModel: var model } && model < Document.Models.Length ? model : null;

    private int? Model() => Document.Models.IsEmpty ? null : _random.Next(Document.Models.Length);

    private int? Accessory() => Document.Accessories.IsEmpty ? null : _random.Next(Document.Accessories.Length);

    private int? Bone(int model) => Document.Models[model].Bones.IsEmpty ? null : _random.Next(Document.Models[model].Bones.Length);

    private int? Morph(int model) => Document.Models[model].Morphs.IsEmpty ? null : _random.Next(Document.Models[model].Morphs.Length);

    private int[] SomeBones(int model) => [.. Enumerable.Range(0, Document.Models[model].Bones.Length).Where(_ => OneIn(3))];

    private TrackRef[] SomeTracks()
    {
        var often = _random.Next(1, 6);
        return [.. AllTracks().Where(_ => OneIn(often))];
    }

    private IEnumerable<TrackRef> AllTracks() => EditProjects.AllTracks(Document);

    /// <summary>What something can hang on; also what is no such thing, which has to be refused.</summary>
    private PmmBoneRef Parent() => _random.Next(5) switch
    {
        0 => PmmBoneRef.None,
        1 => PmmBoneRef.Ground,
        _ => Model() is { } model && Bone(model) is { } bone ? new PmmBoneRef(Document.Models[model].Number, bone) : PmmBoneRef.None,
    };

    private int[] Mixed(int count)
    {
        var places = Enumerable.Range(0, count).ToArray();
        _random.Shuffle(places);
        return places;
    }

    private int[] SwingingModels() => [.. Document.Models.Index().Where(m => !PhysicsKeys.BonesOf(m.Item).IsEmpty).Select(m => m.Index)];

    /// <summary>What physics makes of the first frames, up to one by chance.</summary>
    private (ImmutableArray<BakedModel> Baked, int Last, int Mode) Bake(PmmDocument document, int[] models)
    {
        var last = _random.Next(1, 30);
        var project = FacetStage.Scene.Project.Create(File, document with { Settings = document.Settings with { PlaysSound = false } }, new AssetLocator(PmmFiles.Recording, File));
        return (SwingBake.Run(project, models, last, PlayOptions.Usual, _ => { }, [], default), last, (int)SwingBake.ModeOf(project, PlayOptions.Usual));
    }

    /// <summary>The picture of now.</summary>
    private PoseState? Pose() => Document.Models.IsEmpty ? null : ObjectEditTests.PoseOf(Document, File);

    /// <summary>Written into a file and read from there.</summary>
    /// <returns>Null when there is nothing to be saved.</returns>
    private T? Saved<T>(string name, Action<string> save, Func<Stream, T> read) where T : class
    {
        var file = Path.Combine(_folder.Path, name);
        try
        {
            save(file);
        }
        catch (EditException)
        {
            return null;
        }

        using var stream = System.IO.File.OpenRead(file);
        return read(stream);
    }
}
