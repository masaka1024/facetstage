namespace FacetStage.Viewer;

/// <summary>モデル情報: what the author of a model says about it, before it comes into the project. That can be a condition for using it, so it is shown each time, as in MMD.</summary>
internal sealed class CommentForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Wide = 480, High = 300, Around = 16, Gap = 8;

    private readonly Label _name;
    private readonly TextBox _comment;
    private readonly Button _accept = new() { Text = Texts.OkButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    public CommentForm(string name, string comment)
    {
        Text = Texts.ModelInformation;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        (AcceptButton, CancelButton) = (_accept, _cancel);
        _name = new Label { Text = name, UseMnemonic = false, AutoEllipsis = true };

        // Model files have all kinds of line ends.
        _comment = new TextBox { Text = comment.ReplaceLineEndings(), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, AccessibleName = Texts.ModelComment };
        Controls.AddRange([_accept, _cancel, _name, _comment]);
        Rescale(DeviceDpi);
    }

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, width, line) = (Scaled(Around), Scaled(Gap), Scaled(Wide), WindowFonts.LineOf(Font));
        _name.Bounds = new Rectangle(around, around, width, line + (gap / 2));
        _comment.Bounds = new Rectangle(around, _name.Bottom + gap, width, Scaled(High));
        var button = DialogButtons.SizeOf(Font, scale, _accept, _cancel);
        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, _comment.Bottom + (2 * gap)), button);
        _accept.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(width + (2 * around), _cancel.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }
}

internal static class DialogButtons
{
    /// <summary>One size for all, so that each text has room.</summary>
    public static Size SizeOf(Font font, float scale, params Button[] buttons) =>
        new(buttons.Max(button => TextRenderer.MeasureText(button.Text, font).Width) + (int)Math.Round(40 * scale), WindowFonts.LineOf(font) + (int)Math.Round(12 * scale));
}
