using System.ComponentModel;

namespace FacetStage.Viewer;

/// <summary>
/// A window that stays open beside the main one, which goes on working. Of the keys of the main window these work here too: Ctrl+Z, Ctrl+Y, Ctrl+S and Ctrl+Shift+E. All others would do something in
/// the other window that nobody expects here. Esc closes it.
/// </summary>
internal abstract class BesideForm : Form
{
    private readonly CommandTable _commands;
    private readonly Questions _questions;
    private readonly bool _takesFocus;

    /// <summary>Of a screen without scaling.</summary>
    private Size _wanted;

    /// <summary>Windows Forms wants the places of everything while the window is still being made.</summary>
    private bool _hasFont;

    /// <param name="questions">As long as one is open its keys change nothing.</param>
    /// <param name="size">Of what is within it, on a screen without scaling.</param>
    /// <param name="takesFocus">Off for tests, which must not disturb whoever sits at the PC.</param>
    protected BesideForm(CommandTable commands, Questions questions, Size size, bool takesFocus)
    {
        (_commands, _questions, _wanted, _takesFocus) = (commands, questions, size, takesFocus);
        AutoScaleMode = AutoScaleMode.None;
        (MinimizeBox, ShowInTaskbar, ShowIcon, KeyPreview, StartPosition, ImeMode) = (false, false, false, true, FormStartPosition.Manual, ImeMode.Disable);
    }

    protected override bool ShowWithoutActivation => !_takesFocus;

    /// <summary>1 for a screen without scaling.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    protected float Factor { get; private set; } = 1;

    /// <summary>What is within it now, on a screen without scaling: for the next time.</summary>
    public Size Unscaled => WindowState == FormWindowState.Normal ? new((int)Math.Round(ClientSize.Width / Factor), (int)Math.Round(ClientSize.Height / Factor)) : _wanted;

    /// <summary>The smallest that all has room in, on a screen without scaling.</summary>
    protected abstract Size Smallest { get; }

    /// <summary>In the middle of the main window, but nowhere where the screen ends. When that window is on no screen, this one is on none either.</summary>
    public void ShowBeside(Form main)
    {
        Rescale(main.DeviceDpi);
        ClientSize = new Size(Scaled(_wanted.Width), Scaled(_wanted.Height));
        var place = new Rectangle(main.Left + ((main.Width - Width) / 2), main.Top + ((main.Height - Height) / 2), Width, Height);
        if (Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(main.Bounds)))
        {
            var room = Screen.FromControl(main).WorkingArea;
            place.Size = new Size(Math.Min(place.Width, room.Width), Math.Min(place.Height, room.Height));
            place.Location = new Point(Math.Clamp(place.Left, room.Left, room.Right - place.Width), Math.Clamp(place.Top, room.Top, room.Bottom - place.Height));
        }

        Bounds = place;
        Show(main);
    }

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        Factor = dpi / 96f;
        Font = WindowFonts.For(Factor);
        if (WindowState != FormWindowState.Minimized)
        {
            MinimumSize = SizeFromClientSize(new Size(Scaled(Smallest.Width), Scaled(Smallest.Height)));
        }

        OnRescaled();
        _hasFont = true;
        PerformLayout();
    }

    protected int Scaled(int length) => (int)Math.Round(length * Factor);

    /// <summary>Puts everything where it belongs.</summary>
    protected abstract void Arrange();

    protected sealed override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_hasFont)
        {
            Arrange();
        }
    }

    /// <summary>There is another font, and another <see cref="Factor"/>.</summary>
    protected virtual void OnRescaled()
    {
    }

    /// <summary>A key that this window has for itself.</summary>
    /// <returns>Whether nobody else shall get it.</returns>
    protected virtual bool Take(Keys key) => false;

    /// <summary>The user does something with the project here.</summary>
    protected virtual void OnUse()
    {
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        const int wasDown = 1 << 30;
        if (MainMenuStrip is { } menu && (menu.ContainsFocus || menu.Items.OfType<ToolStripMenuItem>().Any(item => item.DropDown.Visible)))
        {
            return base.ProcessCmdKey(ref msg, keyData);
        }

        var key = Shortcuts.KeyOf(keyData, msg.LParam);
        if (key == Keys.Escape)
        {
            Close();
            return true;
        }

        if (Take(key))
        {
            return true;
        }

        if (Shortcuts.Find(key, ShortcutPlace.Beside) is not { } command)
        {
            return base.ProcessCmdKey(ref msg, keyData);
        }

        if (!_questions.AreOpen && (((long)msg.LParam & wasDown) == 0 || Shortcuts.Repeats(command)))
        {
            OnUse();
            _commands.Run(command);
        }

        return true;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }
}
