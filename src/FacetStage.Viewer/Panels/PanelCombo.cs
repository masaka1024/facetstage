namespace FacetStage.Viewer;

/// <summary>A list from which the user chooses one, on MMD's panels.</summary>
internal sealed class PanelCombo : ComboBox
{
    private string[] _shown = [];

    /// <summary>What was to be shown while the list was open.</summary>
    private (string[] Names, int Chosen)? _waiting;

    public PanelCombo(Func<string> name)
    {
        (DropDownStyle, Enabled) = (ComboBoxStyle.DropDownList, false);
        this.SaysName(name);
    }

    /// <summary>By the user, not by <see cref="Show"/>. Gets the position.</summary>
    public event Action<int>? Chosen;

    /// <param name="names">In their order.</param>
    /// <param name="chosen">The position of one of them, or -1 for none.</param>
    public void Show(string[] names, int chosen)
    {
        // While it is open the user is about to choose.
        if (DroppedDown)
        {
            _waiting = (names, chosen);
            return;
        }

        if (!names.AsSpan().SequenceEqual(_shown))
        {
            BeginUpdate();
            Items.Clear();
            Items.AddRange(names);
            EndUpdate();
            _shown = names;
            Widen();
        }

        if (SelectedIndex != chosen)
        {
            SelectedIndex = chosen;
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Widen();
    }

    /// <summary>A long name can be read in the open list.</summary>
    private void Widen() => DropDownWidth = Math.Clamp(_shown.Select(name => TextRenderer.MeasureText(name, Font).Width).Append(0).Max() + SystemInformation.VerticalScrollBarWidth, Math.Max(Width, 1), Math.Max(Width, 600));

    protected override void WndProc(ref Message m)
    {
        if (!WheelTurn.PassesBy(this, m))
        {
            base.WndProc(ref m);
        }
    }

    protected override void OnDropDownClosed(EventArgs e)
    {
        base.OnDropDownClosed(e);
        if (_waiting is var (names, chosen))
        {
            _waiting = null;

            // Windows is not done with closing it yet.
            BeginInvoke(() => Show(names, chosen));
        }
    }

    protected override void OnSelectionChangeCommitted(EventArgs e)
    {
        base.OnSelectionChangeCommitted(e);
        if (SelectedIndex >= 0)
        {
            Chosen?.Invoke(SelectedIndex);
        }
    }
}
