using System.Reflection;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <content>What 元に戻す says of each step, after the language was switched.</content>
public sealed partial class LanguageTests
{
    /// <summary>What does not edit the project, or ends it.</summary>
    private static readonly Command[] NoEdits =
    [
        Command.New, Command.Open, Command.Save, Command.SaveAs, Command.ExportFilm, Command.ExportPicture, Command.SavePose, Command.SaveMotion, Command.Quit, Command.EnglishMode, Command.Undo, Command.Redo, Command.Play,
        Command.SaveAssignment, Command.SaveExtendedModel, Command.ChooseMmd, Command.FullScreen, Command.OtherWindow, Command.OtherWindowOnTop, Command.PlaybackOnly, Command.AssignEffects, Command.EffectLog, Command.UseEffects, Command.SwitchMode,
        Command.NextModel, Command.PreviousModel, Command.ReloadTextures, Command.UpdateEffects, Command.RefreshEffects, Command.HideModel, Command.Register, Command.CopyCurve,
    ];

    /// <summary>
    /// Everything that can be taken back is done in the Japanese window and again in the English one. Its name is that of the language of now, whichever it was when it was done: the two windows give the same two names,
    /// and in the English one there is no Japanese but for names out of files.
    /// </summary>
    [Fact]
    public void English_EveryUndo_Turns()
    {
        var (japanese, english) = (UndoNames(Language.Japanese), UndoNames(Language.English));
        None(japanese.Keys.Except(english.Keys).Concat(english.Keys.Except(japanese.Keys)).Select(what => $"{what} is done in one of them only"));
        None(japanese.Where(step => english[step.Key] != step.Value).Select(step => $"{step.Key}: {step.Value} but {english[step.Key]}"));
        None(japanese.Where(step => Japanese().IsMatch(step.Value.English)).Select(step => $"{step.Key}: {step.Value}"));

        // What the edits have in the table of texts. The mouse in the picture and on the timeline is left out here, and what needs a model that was saved.
        string[] byMouse = ["MovingBones", "TurningBones", "MovingCamera", "MovingKeys", "ChangingCurve", "UsingNewModel", "MovingFilm", "ResizingFilm", "MovingPicture", "ResizingPicture", "ChangingRate"];
        string[] noSteps = ["Lips", "Eyes", "Brows", "ReadingBeforeModels", "WritingPicture", "PreparingFiles", "UnexpectedLastTime", "CameraRow", "LightRow", "SelfShadowRow", "GravityRow", "LinesAreWide", "ModelsAreHidden", "IsCalculating", "WithoutMmd"];
        var seen = japanese.Values.Select(name => name.English).ToHashSet();
        None(typeof(Texts).GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(property => property.PropertyType == typeof(Wording) && !byMouse.Contains(property.Name) && !noSteps.Contains(property.Name))
            .Where(property => !seen.Contains(((Wording)property.GetValue(null)!).In(Language.English))).Select(property => $"{property.Name} was never done"));
    }

    /// <summary>What was done, and its name in both.</summary>
    private Dictionary<string, (string Japanese, string English)> UndoNames(Language language)
    {
        var names = new Dictionary<string, (string, string)>();
        using var window = Opened();
        if (language == Language.English)
        {
            window.Run(Command.EnglishMode);
        }

        var accessory = PmmFiles.UserFile(@"Accessory\negi.x");
        window.Dialogs.File = accessory;
        window.Do(form => form.Editor.WorkOn(null));
        window.Run(Command.LoadAccessory);
        Ready(window);
        window.Dialogs.File = _model;
        window.Run(Command.LoadModel);
        Ready(window);
        Assert.Equal((2, 1), window.Get(form => (form.Editor.Edit!.Document.Models.Length, form.Editor.Edit.Document.Accessories.Length)));

        FacetStage.Motions.RestParts.Write(Path.Combine(_folder.Path, "parts"));
        window.Dialogs.Yes = true;
        window.Dialogs.Numbers = question => new NumbersAnswer([.. question.Rows.SelectMany(row => row.Fields).Select((field, i) => field.IsBlank ? 5 + (i * 300) : Math.Clamp(field.Start + 2, field.Least, field.Most))],
            [.. Enumerable.Repeat(true, question.Marks.Length)]) { Choice = (question.Choice?.Items.Length ?? 1) - 1 };
        window.Dialogs.Order = question => new OrderAnswer([.. question.Names.Select((name, i) => (i, question.CanRename ? name + "2" : name)).Reverse()], 0);
        window.Dialogs.Names = question => question.Names with { Model = "another" };
        window.Dialogs.Toons = question => ["own.bmp", .. question.Names.Skip(1)];

        foreach (var isCamera in new[] { false, true })
        {
            window.Do(form => form.Editor.WorkOn(isCamera ? null : 0));
            var files = new Dictionary<Command, string>
            {
                [Command.LoadModel] = _model, [Command.LoadAccessory] = accessory, [Command.LoadPose] = PmmFiles.UserFile(@"Pose\右手グー.vpd"), [Command.LoadSound] = _folder.Write("a.wav", ProjectPlayTests.Silence(1)),
                [Command.LoadPicture] = PmmFiles.UserFile(@"Accessory\negi.bmp"), [Command.LoadFilm] = Film(), [Command.LipSync] = Path.Combine(_folder.Path, "parts", "lip_vowels.vsq"),
                [Command.LoadMotion] = Path.Combine(_folder.Path, isCamera ? "camera.vmd" : "motion.vmd"),
            };

            // Keys of everything at two frames, all of them chosen.
            foreach (var frame in new[] { 0, 10, 20, 30 })
            {
                window.Do(form =>
                {
                    form.Editor.GoTo(frame);
                    form.Editor.Do(Texts.RegisteringRows, document => isCamera
                        ? KeyEdits.Register(Filmed(document), [.. TimelineRows.Of(document).SelectMany(row => row.Tracks)], frame, new RegisterOptions(SetsCurves: true, WithPhysics: true))
                        : MorphEdits.RegisterAll(KeyEdits.Register(Posed(document, frame), [.. document.Models[0].BoneNames.Select((_, i) => new TrackRef(TrackKind.Bone, 0, i))], frame, new RegisterOptions(SetsCurves: true, WithPhysics: true)), 0, new RegisterOptions(SetsCurves: true, WithPhysics: true)));
                });
                Ready(window);
            }

            Choose();
            window.Dialogs.SaveFile = files[Command.LoadMotion];
            window.Run(Command.SaveMotion);
            window.WaitUntil(_ => File.Exists(files[Command.LoadMotion]));
            window.Run(Command.Copy);
            window.Run(Command.CopyPose);
            window.Do(form => form.Editor.Do("x", document => Enum.GetValues<CurveTarget>().Aggregate(document, (all, target) => CurveEdits.Set(all, target, new KeyCurve(10, 50, 60, 100)))));
            window.Run(Command.CopyCurve);
            window.Run(Command.Undo);
            foreach (var keeps in new[] { false, true })
            {
                window.Dialogs.Parent = question => new ParentAnswer(question.First, 1, 0, keeps);
                Do($"{Command.OuterParent} {keeps}", Command.OuterParent);
            }

            foreach (var command in Enum.GetValues<Command>().Except(NoEdits).Where(command => window.Get(form => form.Commands.IsAttached(command))))
            {
                window.Dialogs.File = files.GetValueOrDefault(command);
                Do($"{command}", command);
            }

            // The keys of one bone for another one.
            if (!isCamera)
            {
                window.Do(form => form.Editor.Select(document => KeyRanges.SelectAll(document, track => track is { Kind: TrackKind.Bone, Item: 1 })));
                window.Run(Command.Copy);
                window.Do(form => form.Editor.Select(document => KeySelection.Bones(document, 0, [2], SelectMode.Only)));
                Do("another bone", Command.PasteToFrame, chooses: false);
            }

            // A row alone, by the button of the timeline.
            for (var i = 0; i < window.Get(form => form.Side.Timeline.View.Rows.Length); i++)
            {
                window.Do(form => form.Side.Timeline.View.ClickRow(form.Side.Timeline.View.Rows[i], isMark: false));
                Do($"row {i}", Command.Register, chooses: false);
            }

            // All of them, and what the camera follows.
            if (isCamera)
            {
                window.Do(form => Array.ForEach([.. form.Side.Timeline.View.Rows], row => form.Side.Timeline.View.ClickRow(row, isMark: false, adds: true)));
                Do("all rows", Command.Register, chooses: false);
                Step("a model to follow", _ => PanelTests.Pick(window, f => f.Panels.Camera.Models, window.Get(f => f.Panels.Camera.Models.Items.Cast<string>().Last())), _ => true);
            }

            // Each box of a panel, as if a number were typed into it.
            var boxes = window.Get(form => form.Panels.Boxes.SelectMany(box => Parts(box)).OfType<ValueBox>().ToArray());
            foreach (var (i, box) in boxes.Index())
            {
                Step($"box {i}", _ => (typeof(ValueBox).GetField(nameof(ValueBox.Entered), BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(box) as Action<float>)?.Invoke(0.25f), _ => box.Enabled);
            }

            // Each slider, taken by the mouse and moved: that is one step from its beginning to its end.
            var sliders = window.Get(form => form.Panels.Boxes.SelectMany(box => Parts(box)).OfType<FrameSlider>().ToArray());
            foreach (var (i, slider) in sliders.Index())
            {
                Step($"slider {i}", _ =>
                {
                    (EventOf(nameof(FrameSlider.Grabbed)) as Action)?.Invoke();
                    (EventOf(nameof(FrameSlider.Moved)) as Action<int>)?.Invoke(1);
                    (EventOf(nameof(FrameSlider.LetGo)) as Action)?.Invoke();
                    object? EventOf(string name) => typeof(FrameSlider).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(slider);
                }, _ => slider.Enabled);
            }

            void Do(string what, Command command, bool chooses = true)
            {
                if (chooses)
                {
                    Choose();
                }

                if (command == Command.ScaleRange)
                {
                    var others = window.Dialogs.Numbers;
                    window.Dialogs.Numbers = _ =>
                    {
                        window.Dialogs.Numbers = others;
                        return new NumbersAnswer([0, 20, 2], [true, true, true]);
                    };
                }

                Step(what, form => form.Commands.Run(command), form => form.Commands.CanRun(command));
            }

            void Choose() => window.Do(form => form.Editor.Select(document => KeyRanges.SelectAll(isCamera ? document : KeySelection.AllBones(document, 0), _ => true)));

            void Step(string what, Action<MainForm> action, Func<MainForm, bool> isPossible)
            {
                if (!window.Get(isPossible))
                {
                    return;
                }

                var before = window.Get(StateOf);
                window.Do(action);
                window.WaitUntil(form => form.Editor.CanEdit && !form.Editor.IsReading);
                window.Do(form =>
                {
                    if (StateOf(form) != before)
                    {
                        names[$"{(isCamera ? "camera" : "model")} {what}"] = (Speech.In(Language.Japanese, () => form.Editor.Edit!.UndoName!), Speech.In(Language.English, () => form.Editor.Edit!.UndoName!));
                        form.Editor.Undo();
                    }
                });
                window.WaitUntil(form => form.Editor.CanEdit);
            }
        }

        // The window of the effects.
        window.Do(form => form.Editor.WorkOn(0));
        window.Run(Command.AssignEffects);
        var effects = window.Get(form => form.OwnedForms.OfType<EffectForm>().Single());
        foreach (var action in new[] { EffectAction.ChooseFile, EffectAction.Toggle, EffectAction.Toggle, EffectAction.Remove, EffectAction.SaveAll, EffectAction.LoadAll, EffectAction.SaveObject, EffectAction.LoadObject, EffectAction.Reset })
        {
            window.Dialogs.File = action switch
            {
                EffectAction.ChooseFile => _folder.Write("red.fx", System.Text.Encoding.UTF8.GetBytes(EffectEditTests.Fills("1, 0, 0"))),
                EffectAction.LoadAll => Path.Combine(_folder.Path, "all.emm"),
                _ => Path.Combine(_folder.Path, "one.emd"),
            };
            window.Dialogs.SaveFile = action == EffectAction.SaveAll ? Path.Combine(_folder.Path, "all.emm") : Path.Combine(_folder.Path, "one.emd");
            var before = window.Get(form => form.Editor.Edit!.Edits);
            window.Do(_ =>
            {
                effects.ChooseRows([1]);
                Assert.True(effects.CanDo(action), $"{action}");
                effects.Do(action);
            });
            if (action is EffectAction.SaveAll or EffectAction.SaveObject)
            {
                window.WaitUntil(_ => File.Exists(window.Dialogs.SaveFile));

                // Something else, so that to load it changes it.
                window.Do(_ => effects.Do(EffectAction.Toggle));
            }

            window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Edits != before);
            window.Do(form => names[$"effects {action} {names.ContainsKey($"effects {action} ")}"] = (Speech.In(Language.Japanese, () => form.Editor.Edit!.UndoName!), Speech.In(Language.English, () => form.Editor.Edit!.UndoName!)));
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, names));
        Speech.Current = Language.Japanese;
        return names;

        // What only a model has is no edit of the project.
        static (long, object) StateOf(MainForm form) => (form.Editor.Edit!.Edits, form.Editor.Edit.Content.Drafts);

        static PmmDocument Filmed(PmmDocument document) =>
            SceneEdits.ChangeCamera(document, camera => camera with { Angle = System.Numerics.Vector3.One }) with { LightNow = document.LightNow with { Direction = System.Numerics.Vector3.UnitX } };

        static PmmDocument Posed(PmmDocument document, int frame)
        {
            // Two that are the same leave one between them that nobody needs.
            var posed = PoseEdits.SetBone(document, 0, 1, new System.Numerics.Vector3(1 + Math.Min(frame, 10), 2, 3), System.Numerics.Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0));
            return Enumerable.Range(0, document.Models[0].MorphNames.Length).Aggregate(posed, (all, morph) => PoseEdits.SetMorph(all, 0, morph, 0.5f));
        }

        string Film()
        {
            var (file, video) = (Path.Combine(_folder.Path, "film.avi"), AviVideo.Uncompressed(64, 64, 24, 30, 1));
            using var writer = new AviWriter(File.Create(file), video, null, 1);
            writer.Add([.. Enumerable.Repeat((byte)40, AviFormat.PictureSize(video))], true);
            writer.Finish();
            return file;
        }
    }
}
