using System.Globalization;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// ボーン・カメラ数値入力 and ボーン・カメラ角度0化 of the menu 編集: for the bone that the panel shows, however many are selected, or in camera mode for the camera. No key is set. Confirmed by the recordings
/// enter_values, enter_values_camera, zero_angles and zero_angles_camera. In camera mode MMD cannot undo it, which is not copied; and what was changed of the light and of the self shadow without a
/// key stays.
/// </summary>
internal sealed class NumberEditing
{
    /// <summary>As many digits behind the point as MMD shows.</summary>
    private const int Digits = 3;

    private readonly Editor _editor;
    private readonly NumberAsking _asking;
    private readonly TypedAngles _angles;

    /// <summary>Its commands hold it.</summary>
    /// <param name="angles">Those that the boxes show; what is typed here gets there, too.</param>
    public NumberEditing(CommandTable commands, Editor editor, NumberAsking asking, TypedAngles angles)
    {
        (_editor, _asking, _angles) = (editor, asking, angles);
        commands.Attach(Command.EnterValues, () =>
        {
            if (Shown is { } bone)
            {
                EnterBone(bone.Model, bone.Item);
            }
            else
            {
                EnterCamera();
            }
        }, () => PanelEditing.IsForCamera(editor) || CanDo(moves: false) || CanDo(moves: true));
        commands.Attach(Command.ZeroAngles, () =>
        {
            if (Shown is { } bone)
            {
                editor.Do(Texts.ZeroingAngles, document => PoseEdits.SetBone(document, bone.Model, bone.Item, document.Models[bone.Model].Now.Bones[bone.Item].Move, Quaternion.Identity));
            }
            else
            {
                editor.Do(Texts.ZeroingAngles, document => SceneEdits.ChangeCamera(document, now => now with { Angle = Vector3.Zero }));
            }
        }, () => PanelEditing.IsForCamera(editor) || CanDo(moves: false));
    }

    private PmmDocument Document => _editor.Edit!.Document;

    /// <summary>The one that the panel shows; null when none is selected, and in camera mode.</summary>
    private (int Model, int Item)? Shown => PanelEditing.ModelOf(Document) is { } model && KeySelection.ShownBone(Document.Models[model]) is { } bone ? (model, bone) : null;

    /// <summary>Whether the bone that is shown can be moved, or turned. As with the boxes below the picture nobody knows without the file of the model.</summary>
    private bool CanDo(bool moves) => _editor.CanEdit && Shown is var (model, bone) && BoneDrags.Can(Document.Models[model], bone, moves);

    /// <summary>ASSUMED: what the bone cannot do is not asked for. MMD was recorded with センター, which can do both.</summary>
    private void EnterBone(int model, int bone)
    {
        var (source, now) = (Document.Models[model], Document.Models[model].Now.Bones[bone]);
        var (moves, turns, angles) = (BoneDrags.Can(source, bone, moves: true), BoneDrags.Can(source, bone, moves: false), _angles.Of(now.Turn));
        if (Ask(Texts.BoneNumbersTitle, [.. moves ? Rows(Texts.PlaceOf, now.Move) : [], .. turns ? Rows(Texts.AngleOf, angles) : []]) is not { } typed)
        {
            return;
        }

        var move = moves ? Typed(typed, 0, now.Move) : now.Move;
        var wanted = turns ? Typed(typed, moves ? 3 : 0, angles) : angles;

        // To go to the angles and back changes the last bits.
        var turn = wanted == angles ? now.Turn : _angles.Take(wanted, BoneDrags.OnlyAxis(source, bone));
        _editor.Do(Texts.EnteringNumbers, document => PoseEdits.SetBone(document, model, bone, move, turn));
    }

    /// <summary>
    /// Angle X counts the other way round than in the file, and the distance grows. ASSUMED: while the camera follows a bone there is no distance to be typed, as that is Z of the place beside
    /// the bone then; MMD was not recorded so.
    /// </summary>
    private void EnterCamera()
    {
        var now = Document.CameraNow;
        var (angles, distance) = (new Vector3(0 - now.Angle.X, now.Angle.Y, now.Angle.Z) / SceneEdits.Degree, 0 - now.Eye.Z);
        if (Ask(Texts.CameraNumbersTitle, [.. Rows(Texts.PlaceOf, now.Position), .. Rows(Texts.AngleOf, angles), .. now.Follow.IsBone ? [] : new[] { Row(Texts.Distance, distance) }]) is not { } typed)
        {
            return;
        }

        _editor.Do(Texts.EnteringNumbers, document => SceneEdits.ChangeCamera(document, camera => camera with
        {
            Position = Typed(typed, 0, now.Position),
            Angle = new Vector3(typed[3] is { } x ? (0 - x) * SceneEdits.Degree : now.Angle.X, typed[4] * SceneEdits.Degree ?? now.Angle.Y, typed[5] * SceneEdits.Degree ?? now.Angle.Z),
            Eye = now.Follow.IsBone || typed[6] is not { } far ? now.Eye : now.Eye with { Z = 0 - far },
        }));
    }

    /// <returns>For each row what was typed, null where the number is the one that was there; null altogether when the user has changed his mind.</returns>
    private float?[]? Ask(string title, NumberRow[] rows) =>
        _asking.Ask(new(title, rows)) is { Numbers: var numbers } ? [.. numbers.Zip(rows, (number, row) => number == row.Fields[0].Start ? (float?)null : (float)number)] : null;

    /// <summary>What was not typed over stays to the last bit.</summary>
    private static Vector3 Typed(float?[] typed, int first, Vector3 old) => new(typed[first] ?? old.X, typed[first + 1] ?? old.Y, typed[first + 2] ?? old.Z);

    private static NumberRow[] Rows(Func<string, string> name, Vector3 numbers) => [.. Texts.Axes.Select((axis, i) => Row(name(axis), numbers[i]))];

    private static NumberRow Row(string name, float number)
    {
        // As the boxes write it, to the last digit; the zeros behind the point stay. A decimal that is made of the number itself has seven digits alone.
        var start = decimal.Parse(ValueBox.TextOf(Math.Clamp(number, -1e6f, 1e6f), Digits), CultureInfo.InvariantCulture);
        return new NumberRow(name, new NumberField("", start));
    }
}
