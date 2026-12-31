using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// 重力設定. MMD has 登録 and 閉じる in its small window (light_shadow_gravity). Here 登録 takes the numbers and sets the key, all in one step, and closes it. ASSUMED: that the numbers are no use
/// without a key; MMD may take them as soon as they are typed.
/// </summary>
internal sealed class GravityEditing
{
    /// <summary>ASSUMED: no recording says how far MMD goes. What a project has beyond that stays possible.</summary>
    private const int MostStrength = 100, MostNoise = 100;

    private static readonly TrackRef Row = new(TrackKind.Gravity, 0, 0);

    public GravityEditing(CommandTable commands, Editor editor, NumberAsking asking, Func<RegisterOptions> options) =>
        commands.Attach(Command.GravitySettings, () =>
        {
            var before = editor.Edit!.Document.GravityNow;
            var question = QuestionFor(before);
            if (asking.Ask(question) is not { Numbers: [_, var noise, _, _, _] numbers, Marks: [var usesNoise] })
            {
                return;
            }

            var now = new PmmGravityNow(Number(0, before.Strength), (int)noise, new Vector3(Number(2, before.Direction.X), Number(3, before.Direction.Y), Number(4, before.Direction.Z)), usesNoise);
            editor.Do(Texts.Registering(Texts.GravityRow),
                document => KeyEdits.Register(SceneEdits.SetGravity(document, now), [Row], document.Settings.CurrentFrame, options()));

            // What was not typed over stays to the last bit.
            float Number(int place, float old) => numbers[place] == question.Rows.SelectMany(row => row.Fields).ElementAt(place).Start ? old : (float)numbers[place];
        }, () => editor.CanEdit);

    private static NumbersQuestion QuestionFor(PmmGravityNow now) => new(Texts.GravityTitle,
        [
            new(Texts.GravityStrength, Field("", now.Strength, 0, MostStrength)), new(Texts.GravityNoise, Field("", now.Noise, 0, MostNoise) with { IsWhole = true }),
            new(Texts.GravityDirection, Field(Texts.Axes[0], now.Direction.X, -1, 1), Field(Texts.Axes[1], now.Direction.Y, -1, 1), Field(Texts.Axes[2], now.Direction.Z, -1, 1)),
        ], Texts.AddsNoise) { AreOn = [now.UsesNoise], NeedsMark = false, Accept = Texts.RegisterButton };

    private static NumberField Field(string mark, float value, decimal least, decimal most)
    {
        var start = (decimal)Math.Clamp(value, -1e6f, 1e6f);
        return new NumberField(mark, start, Math.Min(least, start), Math.Max(most, start));
    }
}
