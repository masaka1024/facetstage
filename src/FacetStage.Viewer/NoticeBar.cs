using System.Windows.Forms.Automation;
using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>A line above the controls that is only there when it has something to say: what is being opened, or what went wrong. The picture goes on beside it.</summary>
internal sealed class NoticeBar : Panel
{
    private const TextFormatFlags AsShown = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
    private const int Around = 8, ProgressWidth = 90, MostLines = 5;

    private readonly ProgressBar _progress = new ProgressBar { Style = ProgressBarStyle.Marquee }.Says(bar => bar.AccessibleName = Texts.Preparing);

    /// <summary>A text box, as it also breaks long paths, and its text can be copied.</summary>
    private readonly TextBox _text =
        new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, TabStop = false }.Says(text => text.AccessibleName = Texts.NoticeName);
    private readonly Button _button = new() { FlatStyle = FlatStyle.System };
    private static readonly Wording Nothing = Wording.Same("");
    private float _scale = 1;

    /// <summary>What the button does while it waits, once; null when there is nothing or it was done.</summary>
    private Action? _giveUp;
    private Wording _said = Nothing;

    public NoticeBar()
    {
        (BackColor, ForeColor) = (_text.BackColor, _text.ForeColor) = (SystemColors.Info, SystemColors.InfoText);
        Visible = false;
        _button.Click += (_, _) =>
        {
            if (IsWaiting)
            {
                GiveUp();
            }
            else
            {
                Clear();
            }
        };
        Controls.AddRange([_progress, _text, _button]);
    }

    /// <summary>The user has read it and wants it away.</summary>
    public event Action? PutAway;

    /// <summary>It came, went or has another text, so that it can need another height.</summary>
    public event Action? Changed;

    public bool IsWaiting { get; private set; }

    /// <summary>Who waits, as given to <see cref="Wait"/>; null when nobody does.</summary>
    public object? Waiter { get; private set; }

    /// <summary>Empty when there is none. In the language in which it was said, until <see cref="SayAgain"/>.</summary>
    public string Message { get; private set; } = "";

    internal Button Button => _button;

    /// <param name="giveUp">When the user does not want to wait any longer. Whoever waits then says what came of it.</param>
    public void Wait(Wording text, Action? giveUp = null, object? waiter = null) => Set(text, true, giveUp, waiter);

    public void Tell(Wording text) => Set(text, false);

    /// <summary>In the language of now, as far as whoever said it knew it in both.</summary>
    public void SayAgain() => Set(_said, IsWaiting, _giveUp, Waiter);

    /// <summary>As the button does while it waits. It can take a moment until that is over; so it says what it does.</summary>
    public void GiveUp()
    {
        if (_giveUp is { } giveUp)
        {
            Set(Wording.Of(() => Texts.GivingUp), true, null, Waiter);
            giveUp();
        }
    }

    /// <summary>For good, as with its button. When only the text is over there is <see cref="Tell"/>.</summary>
    public void Clear()
    {
        PutAway?.Invoke();
        Set(Nothing, false);
    }

    public void Rescale(float scale)
    {
        _scale = scale;
        PerformLayout();
    }

    /// <summary>The height that it needs in a window of this width.</summary>
    public int HeightFor(int width) => Math.Max(TextHeight(width), ButtonSize.Height) + (2 * Scaled(Around));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var (around, button) = (Scaled(Around), ButtonSize);
        _button.Bounds = new Rectangle(ClientSize.Width - around - button.Width, around, button.Width, button.Height);
        _progress.Bounds = new Rectangle(around, around + (button.Height / 4), Scaled(ProgressWidth), button.Height / 2);

        // A single line stands in the middle of the button.
        var height = TextHeight(ClientSize.Width);
        _text.Bounds = new Rectangle(TextLeft, around + Math.Max((button.Height - height) / 2, 0), TextWidth(ClientSize.Width), height);
        _text.ScrollBars = height < WholeTextHeight(ClientSize.Width) ? ScrollBars.Vertical : ScrollBars.None;
    }

    private Size ButtonSize => TextRenderer.MeasureText(Texts.GiveUpButton, Font) + new Size(Scaled(28), Scaled(12));

    private int TextLeft => Scaled(Around) + (IsWaiting ? Scaled(ProgressWidth) + Scaled(Around) : 0);

    private int Scaled(int length) => (int)Math.Round(length * _scale);

    private int TextWidth(int width) => Math.Max(width - TextLeft - ButtonSize.Width - (2 * Scaled(Around)), 1);

    private int WholeTextHeight(int width) => TextRenderer.MeasureText(Message, Font, new Size(TextWidth(width), int.MaxValue), AsShown).Height;

    private int TextHeight(int width) => Math.Min(WholeTextHeight(width), MostLines * WindowFonts.LineOf(Font)) + Scaled(2);

    private void Set(Wording said, bool isWaiting, Action? giveUp = null, object? waiter = null)
    {
        string text = said;
        (_said, Message, IsWaiting, _giveUp, Waiter) = (said, text, isWaiting, giveUp, waiter);
        _text.Text = text;
        _progress.Visible = isWaiting;
        _button.Text = isWaiting ? Texts.GiveUpButton : Texts.CloseButton;

        // Before it is seen: a scroll bar makes the text box anew, which it does not survive while Windows is just making it.
        PerformLayout();
        Visible = text.Length > 0;
        PerformLayout();
        Changed?.Invoke();
        if (text.Length > 0 && IsHandleCreated)
        {
            // Read aloud by programs for people who do not see it.
            AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text);
        }
    }
}
