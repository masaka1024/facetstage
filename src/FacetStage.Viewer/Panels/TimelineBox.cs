namespace FacetStage.Viewer;

/// <summary>The timeline with its scroll bars and the buttons below it, as they stand in MMD.</summary>
internal sealed class TimelineBox : Panel
{
    /// <summary>So many rows stay in a very low window; the column around it scrolls instead.</summary>
    private const int LeastRows = 5;

    private readonly VScrollBar _rows = new VScrollBar { TabStop = false }.Says(bar => bar.AccessibleName = Texts.RowScrollName);
    private float _scale = 1;
    private bool _isShowing;

    public TimelineBox(CommandTable commands)
    {
        // Its parts are not all there yet.
        SuspendLayout();
        BackColor = SystemColors.Control;
        this.SaysName(() => Texts.TimelineName);
        Buttons = new TimelineButtons(commands);
        Controls.AddRange([View, _rows, Buttons]);
        ResumeLayout(performLayout: false);

        View.Scrolled += ShowScroll;
        _rows.ValueChanged += (_, _) => Scroll(() => View.FirstRow = _rows.Value);
        Buttons.Frames.ValueChanged += (_, _) => Scroll(() => View.FirstFrame = Buttons.Frames.Value);

        void Scroll(Action change)
        {
            if (!_isShowing)
            {
                change();
            }
        }
    }

    public TimelineView View { get; } = new();

    public TimelineButtons Buttons { get; }

    /// <summary>Below this nobody could work with it.</summary>
    public int LeastHeight => Buttons.Tall + View.Places.HeaderHeight + (LeastRows * View.Places.RowHeight);

    public void Rescale(float scale)
    {
        _scale = scale;
        View.Rescale(scale);
        Buttons.Rescale(scale);
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var bar = SystemInformation.GetVerticalScrollBarWidthForDpi((int)(96 * _scale));
        var (width, height) = (ClientSize.Width, Math.Max(ClientSize.Height - Buttons.Tall, 0));
        View.Bounds = new Rectangle(0, 0, Math.Max(width - bar, 0), height);
        _rows.Bounds = new Rectangle(View.Right, 0, bar, height);
        Buttons.Bounds = new Rectangle(0, height, width, Buttons.Tall);
        ShowScroll();
    }

    private void ShowScroll()
    {
        _isShowing = true;
        Set(_rows, View.FirstRow, View.LastFirstRow, View.Places.Rows);
        Set(Buttons.Frames, View.FirstFrame, View.LastFirstFrame, View.Places.Frames);
        _isShowing = false;

        void Set(ScrollBar bar, int first, int last, int page)
        {
            // The last value that the user can reach is this maximum less the page.
            bar.Enabled = View.Document is not null && last > 0;
            bar.Maximum = Math.Max(last + page - 1, first);
            bar.LargeChange = Math.Max(page, 1);
            bar.Value = first;
        }
    }
}
