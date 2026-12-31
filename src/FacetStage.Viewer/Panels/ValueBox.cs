using System.Globalization;
using System.Text;

namespace FacetStage.Viewer;

/// <summary>
/// A box for one value of the project. What is typed counts with Enter or when the box is left; Esc brings the old one back. What is no number, or one that is not possible, changes nothing. While
/// nothing is typed it keeps the value to the last bit, whatever the digits show.
/// </summary>
internal sealed class ValueBox : TextBox
{
    private readonly int _digits;
    private readonly float _least, _most;
    private float? _value;
    private string _shown = "";

    /// <summary>As in <see cref="NumberBox"/>: the user came in with the message of Windows that is being handled; if that is a click, all is selected when the button is let go.</summary>
    private bool _isEntering, _selectsWhenLetGo;

    /// <summary>What is typed has counted once already.</summary>
    private bool _hasCounted;

    /// <param name="digits">Behind the point.</param>
    public ValueBox(Func<string> name, int digits, float least = -1e6f, float most = 1e6f)
    {
        (_digits, _least, _most) = (digits, least, most);
        (TextAlign, MaxLength, Enabled) = (HorizontalAlignment.Right, 20, false);
        this.SaysName(name);

        // Digits as they are, also while the user writes Japanese elsewhere.
        ImeMode = ImeMode.Disable;
    }

    /// <summary>The user wants another value.</summary>
    public event Action<float>? Entered;

    /// <summary>What was typed is not possible; the box shows the old value again. Gets the least and the most that is.</summary>
    public event Action<float, float>? Refused;

    public bool IsTyped => Text != _shown;

    /// <summary>For <see cref="Entered"/>: this is the end of a number of which the beginning has counted, so it takes the place of that one.</summary>
    public bool GoesOn { get; private set; }

    /// <param name="value">Null when there is nothing whose value it could be. What the user is typing stays.</param>
    public void Show(float? value)
    {
        var isTyped = IsTyped;
        _value = value;
        _shown = value is { } number ? TextOf(number, _digits) : "";
        if (!isTyped && Text != _shown)
        {
            Text = _shown;
            if (Focused)
            {
                SelectAll();
            }
        }
    }

    /// <summary>As the Enter key. The next digits take the place of the number.</summary>
    public void Confirm()
    {
        if (IsTyped)
        {
            var typed = Number;
            Text = _shown;
            if (typed is { } number)
            {
                GoesOn = _hasCounted;
                Take(number);
                GoesOn = false;
            }
            else
            {
                Refused?.Invoke(_least, _most);
            }
        }

        _hasCounted = false;
        SelectAll();
    }

    /// <summary>What is half typed counts already, but stays, so that the user can write on. What is no number yet is left alone.</summary>
    public void Count()
    {
        if (!IsTyped || Number is not { } number)
        {
            return;
        }

        var (typed, start, length) = (Text, SelectionStart, SelectionLength);
        Text = _shown;
        GoesOn = _hasCounted;
        _hasCounted |= Take(number);
        GoesOn = false;
        Text = typed;
        Select(start, length);
    }

    /// <summary>As a box shows it. Never "-0.000".</summary>
    /// <param name="digits">Behind the point.</param>
    public static string TextOf(float value, int digits)
    {
        var text = value.ToString($"F{digits}", CultureInfo.InvariantCulture);
        return text[0] == '-' && text.AsSpan(1).IndexOfAnyExcept('0', '.') < 0 ? text[1..] : text;
    }

    /// <summary>What is typed; null when it is none or not possible.</summary>
    private float? Number =>
        // A comma is not taken for a point: nobody could say whether it stands for thousands.
        float.TryParse(Text.Normalize(NormalizationForm.FormKC), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= _least && number <= _most ? number : null;

    /// <summary>What is half typed does not count.</summary>
    /// <returns>Whether there was something.</returns>
    public bool Drop()
    {
        if (!IsTyped)
        {
            return false;
        }

        Text = _shown;
        _hasCounted = false;
        SelectAll();
        return true;
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        SelectAll();
        if (IsHandleCreated)
        {
            _isEntering = true;
            BeginInvoke(() => _isEntering = false);
        }
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        _isEntering = _selectsWhenLetGo = false;
        Confirm();
        DeselectAll();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        (_selectsWhenLetGo, _isEntering) = (_isEntering, false);
    }

    /// <summary>The click that leads into the box sets the caret; then all is marked again, unless the user has marked something himself. A later one only sets it.</summary>
    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        if (_selectsWhenLetGo && SelectionLength == 0)
        {
            SelectAll();
        }

        _selectsWhenLetGo = false;
    }

    /// <returns>Whether it is another number than the one that is there.</returns>
    private bool Take(float number)
    {
        if (_value is null || number == float.Parse(_shown, CultureInfo.InvariantCulture))
        {
            return false;
        }

        Entered?.Invoke(number);
        return true;
    }
}
