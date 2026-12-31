namespace FacetStage.Viewer;

/// <summary>A box for the number of a frame.</summary>
internal sealed class NumberBox : NumericUpDown
{
    private readonly TextBox _edit;
    private bool _isShowing;

    /// <summary>The user came in with the message of Windows that is being handled; if that is a click, all is selected when the button is let go, as the click itself sets the caret.</summary>
    private bool _isEntering, _selectsWhenLetGo;

    public NumberBox()
    {
        _edit = Controls.OfType<TextBox>().Single();
        (Maximum, TextAlign) = (ProjectFile.LargestFrame, HorizontalAlignment.Right);

        // Digits as they are, also while the user writes Japanese elsewhere.
        ImeMode = ImeMode.Disable;
    }

    /// <summary>By the user: typed and confirmed, or by the arrows.</summary>
    public event Action<int>? Entered;

    /// <summary>Does nothing while the user is typing.</summary>
    public void Show(double frame)
    {
        // To read Value would confirm what is half typed.
        if (UserEdit)
        {
            return;
        }

        var value = Math.Clamp((decimal)Math.Floor(frame), Minimum, Maximum);
        if (value != Value)
        {
            // The film goes on while the user is about to type over the number.
            var isWhole = _edit.TextLength > 0 && _edit.SelectionLength == _edit.TextLength;
            _isShowing = true;
            Value = value;
            _isShowing = false;
            if (isWhole)
            {
                _edit.SelectAll();
            }
        }
    }

    /// <summary>As the Enter key. The box stays the active one, so the next digits take the place of the number.</summary>
    public void Confirm()
    {
        ValidateEditText();
        _edit.SelectAll();
    }

    /// <summary>Also by the wheel. The next digits take the place of the number, as after <see cref="Confirm"/>.</summary>
    public override void UpButton()
    {
        base.UpButton();
        _edit.SelectAll();
    }

    public override void DownButton()
    {
        base.DownButton();
        _edit.SelectAll();
    }

    /// <summary>What is half typed does not count.</summary>
    public void Drop()
    {
        if (UserEdit)
        {
            UserEdit = false;
            UpdateEditText();
        }
    }

    /// <summary>By a click, the tab key or an arrow: digits then take the place of the number.</summary>
    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        _edit.SelectAll();
        if (IsHandleCreated)
        {
            _isEntering = true;
            BeginInvoke(() => _isEntering = false);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _selectsWhenLetGo = _isEntering && _edit.Bounds.Contains(e.Location);
        _isEntering = false;
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);

        // What the user has marked himself stays.
        if (_selectsWhenLetGo && _edit.SelectionLength == 0)
        {
            _edit.SelectAll();
        }

        _selectsWhenLetGo = false;
    }

    /// <summary>The wheel over the digits comes here too.</summary>
    protected override void WndProc(ref Message m)
    {
        if (!WheelTurn.PassesBy(this, m))
        {
            base.WndProc(ref m);
        }
    }

    protected override void OnValueChanged(EventArgs e)
    {
        base.OnValueChanged(e);
        if (!_isShowing)
        {
            Entered?.Invoke((int)Value);
        }
    }
}
