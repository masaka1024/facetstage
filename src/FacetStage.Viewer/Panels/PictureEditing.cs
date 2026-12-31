using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// What the mouse does in the picture. The left button chooses, moves and turns bones, the middle and right ones and the wheel turn the view, or in camera mode the camera. A drag counts
/// from where the button was pressed, goes on outside the window, and is one step of undo. It ends when the button is let go, the mouse is taken away or something else is done; only
/// with Esc all is as before. The cursor never jumps, other than MMD's. The two marks above the picture are held in the same way; they move the view, too, or what is behind the scene.
/// </summary>
internal sealed class PictureEditing
{
    /// <param name="Source">Where the button was pressed, and whose the mouse is until it is let go.</param>
    /// <param name="Move">Gets the place of the mouse.</param>
    /// <param name="End">Whether what was done is to stay.</param>
    private sealed record Drag(Control Source, MouseButtons Button, Action<Point> Move, Action<bool> End, IDisposable? Gesture);

    /// <summary>ASSUMED: after such a rest the next turn of the wheel is another step of undo.</summary>
    private static readonly TimeSpan WheelRests = TimeSpan.FromSeconds(1);

    /// <summary>The next picture mostly comes at once. It does not while effects are converted, and then nobody shall wait longer for the saving.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    /// <summary>For <see cref="ModeInFile"/>.</summary>
    private const int NothingPressed = 2;

    private readonly PictureArea _picture;
    private readonly PlayerSession _session;
    private readonly Editor _editor;
    private readonly CommandTable _commands;
    private readonly Func<bool> _isShown;
    private readonly TimeProvider _clock;
    private readonly Action<string> _say;
    private Drag? _drag;

    /// <summary>What the wheel did last to the camera of the project.</summary>
    private (IDisposable Gesture, long At, int Amount, EditSession? Edit)? _wheel;
    private EditSession? _edited;
    private PictureLook? _look;
    private BoneMode _mode;
    private int _modeInFile;

    /// <summary>What was opened, until the user goes to カメラ編.</summary>
    private SavedView? _opened;

    /// <summary>Whether the camera was worked on when the project was looked at last.</summary>
    private bool _isCamera = true;
    private DragSpace _space = DragSpace.Local;
    private float _scale = 1;

    /// <summary>See <see cref="OnlyShow"/>.</summary>
    private PictureMarks? _only;

    /// <summary>What is under the mouse, or held by it.</summary>
    private (PicturePart Part, DragAxis? Icon, bool IsLabel) _hot;
    private RectangleF? _box;

    /// <param name="head">Its marks are for the mouse, too.</param>
    /// <param name="isShown">Whether the panels are there; without them the picture is only looked at.</param>
    /// <param name="say">Tells the user something without a window in his way.</param>
    public PictureEditing(PictureArea picture, HeadStrip head, PlayerSession session, Editor editor, CommandTable commands, Func<bool> isShown, TimeProvider clock, Action<string> say)
    {
        (_picture, _session, _editor, _commands, _isShown, _clock, _say) = (picture, session, editor, commands, isShown, clock, say);
        picture.Pressed += Press;
        picture.Moved += at => Move(picture, at);
        picture.LetGo += (button, _) =>
        {
            if (_drag?.Button == button)
            {
                End(picture);
            }
        };
        picture.Lost += () => End(picture);
        picture.WentAway += () => Point(default);
        picture.Turned += Zoom;
        foreach (var (mark, isLens) in new[] { (head.ZoomMark, true), (head.SlideMark, false) })
        {
            mark.Pressed += at => PressMark(mark, isLens, at);
            mark.Moved += at => Move(mark, at);
            mark.LetGo += () => End(mark);
            mark.Lost += () => End(mark);
        }

        // Something else is done in the middle of a drag: it comes after it.
        commands.Running += () => End(true);
        editor.Changed += ShowState;
        View.Changed += () =>
        {
            ShowState();
            Changed?.Invoke();
        };
        AttachCommands();
    }

    /// <summary>What the panels show of this is another now.</summary>
    public event Action? Changed;

    public EditingView View { get; } = new();

    public BoneMode Mode
    {
        get => _mode;
        private set
        {
            (_mode, _modeInFile) = (value, value switch { BoneMode.Turn => 3, BoneMode.Move => 4, BoneMode.None => NothingPressed, _ => 0 });
            _hot = default;
            ShowState();
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The third number of <see cref="PmmSettings.TimelineState"/>. Confirmed by testdata\trial_view, mouse_free and mouse_local: 0 選択, 2 nothing pressed, 3 回転, 4 移動; in camera mode
    /// all recordings have 2. That of a file is kept until something is chosen; that of BOX選択 is not known, so it is written as 選択.
    /// </summary>
    public int ModeInFile => _modeInFile;

    /// <summary>See <see cref="SavedView.Write"/>.</summary>
    /// <param name="waits">Whether the picture may be waited for that has the last edits, if there is something in it that has to be known.</param>
    public PmmCameraNow CameraToSave(PmmDocument document, bool waits) => SavedView.Write(document, View, () => _session.PoseOf(document, waits ? Patience : TimeSpan.Zero), _opened);

    /// <summary>Just as the project stands; null when no picture says so soon.</summary>
    public PoseState? PoseOf(PmmDocument document) => _session.PoseOf(document, Patience);

    private bool IsReady => _editor.CanEdit && _isShown() && _only is null && _session.Pose is not null;

    /// <summary>A project has come, with the mode and the view in which it was saved.</summary>
    public void Open(SavedView saved)
    {
        End(true);
        var mode = saved.Document.Settings.TimelineState is [_, _, var last, ..] ? last : NothingPressed;
        _isCamera = ModelOf(saved.Document) is null;
        View.State = (saved.Own, false, false);
        _opened = saved;
        Mode = _isCamera ? BoneMode.Select : mode switch { NothingPressed => BoneMode.None, 3 => BoneMode.Turn, 4 => BoneMode.Move, _ => BoneMode.Select };
        _modeInFile = mode;
    }

    public void Rescale(float scale)
    {
        _scale = scale;
        ShowState();
    }

    /// <summary>The picture is only looked at, from where it was seen before: the mouse does nothing to the project, and there are no marks but these.</summary>
    /// <param name="marks">Null when it is worked on again.</param>
    public void OnlyShow(PictureMarks? marks)
    {
        if (_only != marks)
        {
            End(true);
            (_only, _hot) = (marks, default);
            _session.HidesBodies = marks?.HasFlag(PictureMarks.Bodies) == false;
            ShowState();
        }
    }

    /// <summary>All goes back to where it was when the button was pressed.</summary>
    /// <returns>Whether there was something to give up.</returns>
    public bool GiveUp()
    {
        var isDragging = _drag is not null;
        End(false);
        return isDragging;
    }

    /// <summary>The project, the view or the mouse is another: so are the marks over the picture.</summary>
    public void ShowState()
    {
        if (_drag is not null && (_edited != _editor.Edit || !_editor.CanEdit))
        {
            // It is not the one that was taken hold of, or nobody may change it any more.
            Drop();
        }

        if (_wheel is { } wheel && wheel.Edit != _editor.Edit)
        {
            // Else a project that is closed would stay in memory.
            _wheel = null;
        }

        if (_editor.Edit is not { } edit || !_isShown())
        {
            (_look, _session.Look) = (null, null);
            if (_editor.Edit is null)
            {
                _opened = null;
                if (_mode != BoneMode.Select)
                {
                    // As at the start: that the last project had nothing pressed is of no use to the next one.
                    Mode = BoneMode.Select;
                }
            }

            return;
        }

        var model = ModelOf(edit.Document);
        if (_isCamera != model is null)
        {
            // MMD lets go of the buttons there, and comes back with 選択 pressed. It writes the view anew then, too.
            (_isCamera, _opened) = (model is null, null);
            if (model is null)
            {
                _modeInFile = NothingPressed;
            }
            else
            {
                Mode = BoneMode.Select;
                return;
            }
        }

        var look = _editor.IsOpening ? null : new PictureLook(model, _mode, _space, _scale, _hot.Part, _hot.Icon, _hot.IsLabel, _box) { Marks = _only ?? PictureMarks.All };
        var view = model is null ? null : View.Own;

        // While something is dragged the picture stands still, where Press has left it: who drags the bone in the middle would chase it.
        var lookAt = view is null || _drag is not null ? null : View.TargetIn(edit.Document, model);
        var isSame = look == _look && _session.Look is not null;
        _look = look;
        if (!isSame || _session.Look!.View != view || _session.Look.LookAt != lookAt)
        {
            _session.Look = new StandingLook(view, lookAt, isSame ? _session.Look!.Overlay : look is null ? null : pose => PictureOverlay.Make(pose, look));
        }
    }

    private static int? ModelOf(PmmDocument document) => PanelEditing.ModelOf(document);

    private static Vector2 At(Point point) => new(point.X + 0.5f, point.Y + 0.5f);

    private void AttachCommands()
    {
        Choose(Command.SelectBones, BoneMode.Select);
        Choose(Command.SelectBox, BoneMode.Box);
        Choose(Command.TurnBones, BoneMode.Turn);
        Choose(Command.MoveBones, BoneMode.Move);
        _commands.Attach(Command.LocalOrGlobal, () =>
        {
            _space = _space == DragSpace.Local ? DragSpace.Global : DragSpace.Local;
            ShowState();
        }, HasModel);
        See(Command.ViewFront, ViewSide.Front);
        See(Command.ViewBack, ViewSide.Back);
        See(Command.ViewTop, ViewSide.Top);
        See(Command.ViewBottom, ViewSide.Bottom);
        See(Command.ViewLeft, ViewSide.Left);
        See(Command.ViewRight, ViewSide.Right);
        _commands.Attach(Command.ViewCamera, () => View.Own = null, HasModel);
        Look(Command.LookAtModel, atModel: true);
        Look(Command.LookAtBone, atModel: false);

        bool HasModel() => IsReady && ModelOf(_editor.Edit!.Document) is not null;

        // Confirmed by the trial for 選択. ASSUMED: the others are let go of in the same way.
        void Choose(Command command, BoneMode mode) => _commands.Attach(command, () => Mode = _mode == mode ? BoneMode.None : mode, HasModel);

        void See(Command command, ViewSide side) => _commands.Attach(command, () =>
        {
            if (ModelOf(_editor.Edit!.Document) is null)
            {
                _editor.Do(Texts.ChoosingView, document => CameraDrags.Look(document, side));
            }
            else
            {
                View.Own = CameraDrags.From(View.At(_session.Pose!.Camera), side);
            }
        }, () => IsReady && !IsHeld());

        void Look(Command command, bool atModel) =>
            _commands.Attach(command, () => View.Look(atModel, !(atModel ? View.LooksAtModel : View.LooksAtBone), View.At(_session.Pose!.Camera)), () => HasModel() && !View.FollowsCamera);
    }

    /// <summary>The camera of the project is what is seen, and it is not the one that is edited now.</summary>
    private bool IsHeld() => View.FollowsCamera && ModelOf(_editor.Edit!.Document) is not null;

    private void Zoom(int amount)
    {
        if (_drag is not null || !IsReady)
        {
            return;
        }

        if (IsHeld())
        {
            _say(Texts.ViewIsHeld);
            return;
        }

        if (ModelOf(_editor.Edit!.Document) is not null)
        {
            View.Own = Zoomed(View.At(_session.Pose!.Camera));
            return;
        }

        // Nobody says when the wheel is let go, so what follows closely belongs together.
        var now = _clock.GetTimestamp();
        var gesture = _wheel is { } last && _clock.GetElapsedTime(last.At, now) <= WheelRests && _editor.Resume(last.Gesture) ? last.Gesture : null;
        if (gesture is not null)
        {
            amount += _wheel!.Value.Amount;
        }
        else if ((gesture = _editor.BeginGesture(Texts.MovingCamera)) is null)
        {
            return;
        }

        using (gesture)
        {
            _editor.Do(Texts.MovingCamera, document => CameraDrags.Change(document, Zoomed));
        }

        _wheel = (gesture, now, amount, _editor.Edit);

        CameraValues Zoomed(CameraValues view) => CameraDrags.Zoomed(view, (float)amount / SystemInformation.MouseWheelScrollDelta);
    }

    private void Press(MouseButtons button, Point at)
    {
        if (_drag is not null || !IsReady)
        {
            return;
        }

        if (button is MouseButtons.Right or MouseButtons.Middle)
        {
            PressForView(_picture, button, at, slides: button == MouseButtons.Middle, () => _picture.Held);
            return;
        }

        StopView();
        var document = _editor.Edit!.Document;
        if (button == MouseButtons.Left && ModelOf(document) is { } model)
        {
            PressOnModel(at, document, model, _session.Pose!);
        }
    }

    /// <summary>One of the marks above the picture. With Shift it is for the film behind the scene, with Ctrl for the still picture, as in MMD; ASSUMED: with both for the film. That is so until the button is let go, whatever becomes of the keys.</summary>
    private void PressMark(DragMark mark, bool isLens, Point at)
    {
        // Typed text is taken first, as when a button gets the focus.
        _picture.Focus();
        if (_drag is not null || !IsReady)
        {
            return;
        }

        if (mark.Held is (false, false))
        {
            // ASSUMED: as much as with the middle button in the picture, and the right one with Ctrl. How far MMD goes here was not recorded.
            PressForView(mark, MouseButtons.Left, at, slides: !isLens, () => (false, isLens));
        }
        else
        {
            HoldBackdrop(mark, isLens, at, isFilm: mark.Held.Shift);
        }
    }

    /// <summary>What is not there or not seen cannot be moved, and there is no step for that.</summary>
    private void HoldBackdrop(DragMark mark, bool isLens, Point from, bool isFilm)
    {
        var start = BackdropEdits.Of(_editor.Edit!.Document, isFilm);
        if (!start.IsShown || !float.IsFinite(start.Size) || _session.BackdropSizeOf(isFilm) is not { } size)
        {
            return;
        }

        StopView();
        var name = (isFilm, isLens) switch { (true, true) => Texts.ResizingFilm, (true, false) => Texts.MovingFilm, (false, true) => Texts.ResizingPicture, _ => Texts.MovingPicture };
        var drag = new BackdropDrag(start, isFilm, (size.Width, size.Height), (int)(_session.Pose!.Width / _scale));
        var last = default(Point);
        Begin(mark, MouseButtons.Left, name, at =>
        {
            // MMD's pixels are whole ones, too. What is between two of them comes with the next movement.
            var now = new Point((int)MathF.Floor((at.X - from.X) / _scale), (int)MathF.Floor((at.Y - from.Y) / _scale));
            if (now == last)
            {
                return;
            }

            if (isLens)
            {
                drag.Resize(now.Y - last.Y);
            }
            else
            {
                drag.Move(now.X - last.X, now.Y - last.Y);
            }

            last = now;
            _editor.Do(name, drag.Change);
        });
    }

    /// <summary>A view of its own stays as it is seen now, also when it looks at something that is about to move.</summary>
    private void StopView()
    {
        _editor.Settle();
        if (View.Own is not null)
        {
            View.Own = View.At(_session.Pose!.Camera);
        }
    }

    private void PressForView(Control source, MouseButtons button, Point at, bool slides, Func<(bool Shift, bool Ctrl)> held)
    {
        if (IsHeld())
        {
            _say(Texts.ViewIsHeld);
            return;
        }

        StopView();
        TurnView(source, button, at, slides, held, ModelOf(_editor.Edit!.Document) is null);
    }

    private void Move(Control source, Point at)
    {
        if (_drag is { } drag)
        {
            if (drag.Source != source)
            {
                return;
            }

            if (_editor.CanEdit)
            {
                drag.Move(at);
            }
            else
            {
                Drop();
            }
        }
        else if (source == _picture)
        {
            // On a mark it is no place in the picture.
            Point(IsReady && ModelOf(_editor.Edit!.Document) is { } model ? Find(At(at), _session.Pose!, model) : default);
        }
    }

    /// <summary>Something else is under the mouse, and shines.</summary>
    private void Point((PicturePart Part, DragAxis? Icon, bool IsLabel) hot)
    {
        if (_drag is null && _hot != hot)
        {
            _hot = hot;
            ShowState();
        }
    }

    private (PicturePart Part, DragAxis? Icon, bool IsLabel) Find(Vector2 at, PoseState pose, int model)
    {
        var size = new Size(pose.Width, pose.Height);
        if (PictureHandles.LabelOf(size, _scale).Contains(at.X, at.Y))
        {
            return (PicturePart.None, null, true);
        }

        var source = _editor.Edit!.Document.Models[model];
        if (PictureHandles.IconAt(at, size, _scale) is { } icon)
        {
            return (PicturePart.None, BoneDrags.Can(source, moves: icon <= DragAxis.MoveZ) ? icon : null, false);
        }

        var isPossible = _mode is BoneMode.Move or BoneMode.Turn && BoneDrags.Can(source, moves: _mode == BoneMode.Move);
        return (isPossible ? PictureHandles.Find(at, PictureOverlay.MiddleOf(pose, _editor.Edit!.Document, model, _mode), _mode, _scale) : PicturePart.None, null, false);
    }

    private void PressOnModel(Point from, PmmDocument document, int model, PoseState pose)
    {
        var at = At(from);
        _hot = Find(at, pose, model);
        if (_hot.IsLabel)
        {
            _commands.Run(Command.LocalOrGlobal);
        }
        else if (_hot.Icon is { } icon)
        {
            DragIcon(from, icon, BoneDrags.Take(document, pose, model, icon <= DragAxis.MoveZ));
        }
        else if (PictureHandles.IconAt(at, new Size(pose.Width, pose.Height), _scale) is not null)
        {
            // It is grey, and nothing behind it is meant.
        }
        else if (_hot.Part != PicturePart.None)
        {
            DragHandle(from, _hot.Part, BoneDrags.Take(document, pose, model, _mode == BoneMode.Move), pose, document, model);
        }
        else if (_mode == BoneMode.Box)
        {
            DragBox(from, model, _picture.Held.Shift);
        }
        else if (_mode != BoneMode.None && BonePicking.Find(pose, model, at, PictureHandles.Reach * _scale) is { } bone)
        {
            // ASSUMED: Shift adds a bone or takes it away again, as with the keys in the timeline.
            var isSelected = document.Models[model].Now.Bones[bone].IsSelected;
            _editor.Select(d => KeySelection.Bones(d, model, [bone], !_picture.Held.Shift ? SelectMode.Only : isSelected ? SelectMode.Remove : SelectMode.Add));
        }
    }

    private void DragIcon(Point from, DragAxis axis, BoneDrags? bones)
    {
        if (bones is not null)
        {
            Hold(axis <= DragAxis.MoveZ ? Texts.MovingBones : Texts.TurningBones, BoneHold.Icon(bones, axis, _space, At(from), _scale));
        }
    }

    private void DragHandle(Point from, PicturePart part, BoneDrags? bones, PoseState pose, PmmDocument document, int model)
    {
        if (bones is not null && PictureOverlay.MiddleOf(pose, document, model, _mode) is { } middle)
        {
            var shown = pose.Models.First(m => m.Index == model);
            var place = shown.Worlds[shown.Places[BoneDrags.Middle(document.Models[model], _mode == BoneMode.Move)!.Value]].Translation;
            Hold(_mode == BoneMode.Move ? Texts.MovingBones : Texts.TurningBones, BoneHold.Handle(bones, part, pose.Camera, place, pose.Height, middle, At(from), _scale));
        }
    }

    private void Hold(Wording name, BoneHold hold) => Begin(_picture, MouseButtons.Left, name, at => _editor.Do(name, hold.To(At(at), _picture.Held)));

    private void DragBox(Point from, int model, bool adds)
    {
        _drag = new Drag(_picture, MouseButtons.Left, at =>
        {
            _box = RectangleF.FromLTRB(Math.Min(from.X, at.X), Math.Min(from.Y, at.Y), Math.Max(from.X, at.X) + 1, Math.Max(from.Y, at.Y) + 1);
            ShowState();
        }, isKept =>
        {
            var box = _box;
            _box = null;
            if (isKept && box is { } area && _session.Pose is { } pose && BonePicking.Inside(pose, model, area) is { IsEmpty: false } bones)
            {
                _editor.Select(document => KeySelection.Bones(document, model, bones, adds ? SelectMode.Add : SelectMode.Only));
            }

            ShowState();
        }, null);
        _edited = _editor.Edit;
        ShowState();
    }

    /// <param name="slides">Else the view is turned, or with Ctrl comes nearer.</param>
    private void TurnView(Control source, MouseButtons button, Point from, bool slides, Func<(bool Shift, bool Ctrl)> held, bool isCamera)
    {
        var (kept, start) = (View.State, View.At(_session.Pose!.Camera));

        // Whole pixels, so that the same way back leaves nothing.
        var (slid, last, turn, far, slide) = (new MouseWay(At(from), _scale), from, Vector2.Zero, 0f, Vector2.Zero);
        Begin(source, button, isCamera ? Texts.MovingCamera : (Wording?)null, at =>
        {
            var (shift, ctrl) = held();
            var way = new Vector2(at.X - last.X, at.Y - last.Y);
            last = at;
            if (slides)
            {
                slide = slid.To(At(at), shift, ctrl);
            }
            else if (ctrl)
            {
                far += way.Y;
            }
            else
            {
                turn += way;
            }

            if (isCamera)
            {
                _editor.Do(Texts.MovingCamera, document => CameraDrags.Change(document, Changed));
            }
            else if (Changed(start) is var view && view == start)
            {
                View.State = kept;
            }
            else if (slides)
            {
                // Moved away from what it looked at.
                View.State = (view, false, false);
            }
            else
            {
                View.Own = view;
            }

            CameraValues Changed(CameraValues view) =>
                CameraDrags.Turned(CameraDrags.Turned(CameraDrags.Slid(view, slide.X, slide.Y, 1), turn.X / _scale, turn.Y / _scale, false), 0, far / _scale, true);
        }, isKept =>
        {
            if (!isKept && !isCamera)
            {
                View.State = kept;
            }
        });
    }

    /// <param name="name">Of the step; null for what is no edit.</param>
    private void Begin(Control source, MouseButtons button, Wording? name, Action<Point> move, Action<bool>? end = null)
    {
        var gesture = name is null ? null : _editor.BeginGesture(name);
        if (name is null || gesture is not null)
        {
            (_drag, _edited) = (new Drag(source, button, move, isKept =>
            {
                if (!isKept && name is not null)
                {
                    // Back to what it was at the beginning, and so no step at all.
                    _editor.Do(name, (PmmDocument document) => document);
                }

                end?.Invoke(isKept);
            }, gesture), _editor.Edit);
            ShowState();
        }
    }

    private void End(bool isKept)
    {
        if (_drag is { } drag)
        {
            // First this: what follows can come back here.
            _drag = null;
            drag.End(isKept);
            drag.Gesture?.Dispose();
            drag.Source.Capture = false;
            ShowState();
        }
    }

    /// <summary>The mouse was let go or taken away there.</summary>
    private void End(Control source)
    {
        if (_drag?.Source == source)
        {
            End(true);
        }
    }

    /// <summary>What was done until now stays, and nothing more is done to a project that is not there or plays.</summary>
    private void Drop()
    {
        var gesture = _drag?.Gesture;
        (_drag, _box) = (null, null);
        gesture?.Dispose();
    }
}
