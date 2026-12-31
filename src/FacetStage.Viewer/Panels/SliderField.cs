using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>One value of a panel with a name, a slider and a box: whatever the user takes, the other goes along.</summary>
internal sealed class SliderField
{
    private readonly float _least, _most;
    private readonly int _steps;

    /// <param name="mark">What stands before it.</param>
    /// <param name="name">For those who cannot see where it stands.</param>
    /// <param name="digits">Behind the point.</param>
    /// <param name="steps">Into how many the slider divides the way from the least to the most.</param>
    public SliderField(Func<string> mark, Func<string> name, int digits, float least, float most, int steps)
    {
        (_least, _most, _steps) = (least, most, steps);
        Mark = new Label { TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }.Says(label => label.Text = mark());
        Box = new ValueBox(name, digits, least, most);
        Slider = new FrameSlider { SmallChange = 1, LargeChange = Math.Max(steps / 10, 1), Enabled = false }.Says(slider => slider.AccessibleName = Texts.SliderOf(name()));
        Slider.Show(0, steps);
    }

    public Label Mark { get; }

    public ValueBox Box { get; }

    public FrameSlider Slider { get; }

    public IEnumerable<Control> Controls => [Mark, Slider, Box];

    /// <summary>From now on it changes the project: with the box by one step of undo, with the slider by one from taking hold of it to letting it go.</summary>
    /// <param name="name">Of the step.</param>
    /// <param name="shown">Shows what the project has: while the slider was held it stood where the mouse was, also after that was given up.</param>
    /// <param name="say">Tells the user something without a window in his way.</param>
    public void Bind(Editor editor, Pull pull, Wording name, Func<PmmDocument, float> get, Func<PmmDocument, float, PmmDocument> set, Action shown, Action<string> say)
    {
        Box.Entered += number => editor.Do(name, document => set(document, number));
        Box.Refused += (least, most) => say(Texts.WrongNumber(least, most));
        Slider.Grabbed += () => pull.Begin(name);

        // Back at the step where it stood it is the number that it was, and with that nothing was done.
        Slider.Moved += step => pull.Do(document => StepOf(get(document)) == step ? document : set(document, ValueOf(step)));
        Slider.LetGo += () =>
        {
            pull.End(true);
            shown();
        };
    }

    /// <param name="value">Null when there is none.</param>
    public void Show(float? value, bool canEdit)
    {
        Box.Show(value);
        Slider.Show(StepOf(value ?? _least), _steps);
        Box.Enabled = Slider.Enabled = canEdit && value is not null;
    }

    private int StepOf(float value) => (int)Math.Round((Math.Clamp(value, _least, _most) - (double)_least) / (_most - (double)_least) * _steps);

    private float ValueOf(int step) => (float)(_least + (step * (_most - (double)_least) / _steps));
}
