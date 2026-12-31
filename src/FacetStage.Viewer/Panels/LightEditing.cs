using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the panel for the light does.</summary>
internal sealed class LightEditing
{
    /// <summary>Recorded (light_shadow_gravity): 101 is written as 101 / 256.</summary>
    private const float Shades = 256;

    private static readonly TrackRef Row = new(TrackKind.Light, 0, 0);

    private readonly LightPanel _panel;
    private readonly Editor _editor;
    private readonly Pull _pull;
    private EditSession? _shown;

    /// <param name="say">Tells the user something without a window in his way.</param>
    public LightEditing(LightPanel panel, CommandTable commands, Editor editor, Func<RegisterOptions> options, Action<string> say)
    {
        (_panel, _editor, _pull) = (panel, editor, new Pull(editor));
        for (var i = 0; i < 3; i++)
        {
            var axis = i;
            Bind(panel.Color[i], now => now.Color[axis] * Shades, (now, shade) => now with { Color = With(now.Color, axis, MathF.Round(shade) / Shades) });
            Bind(panel.Direction[i], now => now.Direction[axis], (now, number) => now with { Direction = With(now.Direction, axis, number) });
        }

        commands.Attach(Command.ResetLight, () => editor.Do(Texts.ResettingLight, SceneEdits.ResetLight), () => PanelEditing.IsForCamera(editor));
        commands.Attach(Command.RegisterLight, () => editor.Do(Texts.Registering(Texts.LightRow),
            document => KeyEdits.Register(document, [Row], document.Settings.CurrentFrame, options())), () => PanelEditing.IsForCamera(editor));

        void Bind(SliderField field, Func<PmmLightNow, float> get, Func<PmmLightNow, float, PmmLightNow> set) => field.Bind(editor, _pull, Texts.ChangingLight,
            document => get(document.LightNow), (document, number) => SceneEdits.SetLight(document, set(document.LightNow, number)), () => Show(editor.Edit?.Document, editor.CanEdit), say);

        static Vector3 With(Vector3 numbers, int axis, float number)
        {
            numbers[axis] = number;
            return numbers;
        }
    }

    public void Show(PmmDocument? document, bool canEdit)
    {
        var isOther = _shown != _editor.Edit;
        _shown = _editor.Edit;
        for (var i = 0; i < 3; i++)
        {
            Fill(_panel.Color[i], document?.LightNow.Color[i] * Shades);
            Fill(_panel.Direction[i], document?.LightNow.Direction[i]);
        }

        void Fill(SliderField field, float? value)
        {
            if (isOther)
            {
                // What is half typed was meant for another project.
                field.Box.Drop();
            }

            field.Show(value, canEdit);
        }
    }

    public bool End(bool isKept) => _pull.End(isKept);
}
