using System.Collections.Immutable;
using System.Globalization;
using FacetStage.Edit;
using FacetStage.Film;

namespace FacetStage.Viewer;

/// <summary>AVI出力設定, also for the other kinds: how a film is to be written. It only gathers that, see <see cref="Exporting"/>. It can only be closed with a film that is possible, or without any.</summary>
internal sealed class ExportForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Around = 16, Gap = 8, BoxWidth = 78, Wide = 460, TipWide = 900;

    private static readonly NumberField RateField = new("", FilmPlan.UsualPerSecond, 1, FilmPlan.MostPerSecond, IsWhole: true), FrameField = new("", 0, 0, ProjectFile.LargestFrame, IsWhole: true);

    private readonly ExportQuestion _question;

    /// <summary>The settings of each codec, also of those that are not chosen now.</summary>
    private readonly Dictionary<uint, ImmutableArray<byte>> _states = [];
    private readonly Dictionary<uint, bool> _hasSettings = [];

    /// <summary>What is wrong with the codec that is chosen, or with an MP4, for this size and rate.</summary>
    private string? _codecProblem;

    /// <summary>The rate for which that is known.</summary>
    private int _triedRate;

    /// <summary>For which the controls are placed; 0 before the first time.</summary>
    private int _dpi;

    private readonly Label _placeName = Named(Texts.ExportPlace), _sizeName = Named(Texts.ExportSize), _rateName = Named(Texts.ExportRate), _framesName = Named(Texts.ExportFrames), _to = Named(Texts.UpTo),
        _kindName = Named(Texts.ExportKindName);
    private readonly Label _place = new() { UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _size = new() { UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _facts = new() { UseMnemonic = false };
    private readonly Label _notice = new() { UseMnemonic = false };
    private readonly Label _problem = new() { UseMnemonic = false };
    private readonly ToolTip _tips = new() { AutoPopDelay = 30_000 };
    private readonly Button _accept = new() { Text = Texts.StartExport, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    public ExportForm(ExportQuestion question)
    {
        _question = question;
        (Text, _notice.Text, _size.Text) = (Texts.ExportTitle, question.Notice, Texts.ExportSizeOf(question.Plan.Width, question.Plan.Height));
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        (AcceptButton, CancelButton) = (_accept, _cancel);
        (Rate, First, Last) = (Box(question.Plan.PerSecond, Texts.ExportRate), Box(question.Plan.First, Texts.ExportFirst), Box(question.Plan.Last, Texts.ExportLast));
        Kinds.Items.AddRange([.. question.Kinds]);
        (Kinds.SelectedIndex, Sound.Enabled, Sound.Checked) = (question.Kind, question.HasSound, question.Plan.HasSound);
        _states[question.Codec] = question.State;

        // In the order of the Tab key.
        Controls.AddRange([_placeName, _place, _sizeName, _size, _rateName, Rate, _framesName, First, _to, Last, _kindName, Kinds, Configure, Sound, _facts, _notice, _problem, _accept, _cancel]);
        Rate.TextChanged += (_, _) =>
        {
            if (Number(Rate, RateField) is { } rate && rate != _triedRate)
            {
                TryCodec();
            }
        };
        foreach (var box in new[] { Rate, First, Last })
        {
            box.TextChanged += (_, _) => Check();
            box.Enter += (_, _) => box.SelectAll();
        }

        Kinds.SelectedIndexChanged += (_, _) => TakeKind();
        Sound.CheckedChanged += (_, _) => Check();
        Configure.Click += (_, _) => AskCodec();
        TakeKind();
        Rescale(DeviceDpi);

        static TextBox Box(int number, string name) => new()
        {
            Text = number.ToString(CultureInfo.InvariantCulture), AccessibleName = name, TextAlign = HorizontalAlignment.Right, MaxLength = 20, ImeMode = ImeMode.Disable,
        };
    }

    /// <summary>What the user has chosen, when it is possible.</summary>
    public ExportAnswer Answer => new(Kind.Format, Codec, Plan ?? _question.Plan, Kind.Quality);

    internal TextBox Rate { get; }

    internal TextBox First { get; }

    internal TextBox Last { get; }

    internal ComboBox Kinds { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = Texts.ExportKindName };

    internal Button Configure { get; } = new() { Text = Texts.CodecSettings, FlatStyle = FlatStyle.System };

    internal CheckBox Sound { get; } = new() { Text = Texts.WithSound, UseMnemonic = false };

    internal bool CanAccept => _accept.Enabled;

    internal string Problem => _problem.Text;

    internal string Notice => _notice.Text;

    /// <summary>How many pictures there will be, and how large the file.</summary>
    internal string Facts => _facts.Text;

    /// <summary>Where the film goes.</summary>
    internal string Place { get; private set; } = "";

    /// <summary>As much of it as has room, and below the mouse all of it.</summary>
    internal string PlaceShown => _place.Text;

    internal string PlaceTip => _tips.GetToolTip(_place) ?? "";

    private ExportKind Kind => (ExportKind)Kinds.SelectedItem!;

    private CodecChoice? Codec => Kind.Format == ExportFormat.Codec ? new CodecChoice(Kind.Handler, _states.GetValueOrDefault(Kind.Handler, [])) : null;

    /// <summary>Null when the numbers are none.</summary>
    private FilmPlan? Plan => Number(First, FrameField) is { } first && Number(Last, FrameField) is { } last && Number(Rate, RateField) is { } rate
        ? _question.Plan with { First = first, Last = last, PerSecond = rate, HasSound = Sound.Enabled && Sound.Checked, HasAlpha = Kind.Format is ExportFormat.Uncompressed or ExportFormat.Pictures } : null;

    /// <summary>Opens the window of the codec itself. When the user changes his mind there, all is as before.</summary>
    internal void AskCodec()
    {
        if (Codec is not { } codec)
        {
            return;
        }

        try
        {
            if (_question.Codecs.Configure(codec, Handle) is { } changed)
            {
                _states[codec.Handler] = changed.State;
                TryCodec();
            }
        }
        catch (CodecException error)
        {
            _codecProblem = Speech.Details(error.Message);
        }

        Check();
    }

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        _dpi = dpi;
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, box, line, width) = (Scaled(Around), Scaled(Gap), Scaled(BoxWidth), WindowFonts.LineOf(Font), Scaled(Wide));
        var name = new[] { _placeName, _sizeName, _rateName, _framesName, _kindName }.Max(label => WidthOf(label.Text)) + gap;
        var (left, height, y) = (around + name, Rate.PreferredHeight, around);

        Row(_placeName, _place, width - name);
        ShowPlace();
        Row(_sizeName, _size, width - name);
        Row(_rateName, Rate, box);
        _to.Bounds = new Rectangle(left + box + (gap / 2), y, WidthOf(_to.Text) + (gap / 2), height);
        Last.Bounds = new Rectangle(_to.Right + (gap / 2), y, box, height);
        Row(_framesName, First, box);
        var settings = WidthOf(Configure.Text) + Scaled(30);
        Configure.Bounds = new Rectangle(around + width - settings, y - 1, settings, Kinds.PreferredHeight + 2);
        Row(_kindName, Kinds, width - name - settings - gap, Kinds.PreferredHeight);
        Sound.Bounds = new Rectangle(left, y, WidthOf(Sound.Text) + Scaled(30), line + (gap / 2));
        y = Sound.Bottom + gap;
        _facts.Bounds = new Rectangle(around, y, width, (line * 2) + gap);
        y = _facts.Bottom;
        _notice.Bounds = new Rectangle(around, y, width, _notice.Text.Length == 0 ? 0 : HeightOf(_notice, width) + gap);

        // Codecs have the longest sentences, and can have long names.
        _problem.Bounds = new Rectangle(around, _notice.Bottom, width, Math.Max(line * 3, HeightOf(_problem, width)) + gap);
        var button = DialogButtons.SizeOf(Font, scale, _accept, _cancel);
        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, _problem.Bottom), button);
        _accept.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(width + (2 * around), _cancel.Bottom + around);

        void Row(Label label, Control control, int wide, int? high = null)
        {
            label.Bounds = new Rectangle(around, y, name, high ?? height);
            control.Bounds = new Rectangle(left, y, wide, high ?? height);
            y = control.Bottom + gap;
        }

        int Scaled(int length) => (int)Math.Round(length * scale);

        int WidthOf(string text) => TextRenderer.MeasureText(text, Font).Width;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }

    private static int HeightOf(Label label, int width) => Math.Max(label.GetPreferredSize(new Size(width, 0)).Height, TextRenderer.MeasureText(label.Text, label.Font, new Size(width, 0), TextFormatFlags.WordBreak).Height);

    private static Label Named(string text) => new() { Text = text, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };

    private static int? Number(TextBox box, NumberField field) => (int?)NumbersForm.NumberOf(box.Text, field);

    private void TakeKind()
    {
        TryCodec();
        Configure.Enabled = Codec is { } codec && (_hasSettings.TryGetValue(codec.Handler, out var has) ? has : _hasSettings[codec.Handler] = _question.Codecs.HasSettings(codec));
        Sound.Enabled = _question.HasSound && Kind.Format != ExportFormat.Pictures;
        Text = Kind.Format switch { ExportFormat.Pictures => Texts.PicturesTitle, ExportFormat.Mp4 => Texts.Mp4Title, _ => Texts.ExportTitle };
        Place = ExportQuestion.PlaceOf(_question.File, Kind.Format);
        if (_dpi > 0)
        {
            ShowPlace();
        }

        Check();
    }

    private void ShowPlace()
    {
        (_place.Text, _place.AccessibleName) = (PathText.Short(Place, HasRoom), Place);

        // Windows cuts a line off that is wider than the screen.
        _tips.SetToolTip(_place, PathText.InLines(Place, text => TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPrefix).Width <= TipWide * _dpi / 96));

        // Only the label itself knows for sure when it would begin a second line, which nobody would see.
        bool HasRoom(string text)
        {
            _place.Text = text;
            return _place.GetPreferredSize(Size.Empty).Width <= _place.Width;
        }
    }

    /// <summary>Only when something has changed that it can depend on, as it takes a while.</summary>
    private void TryCodec()
    {
        _triedRate = Number(Rate, RateField) ?? FilmPlan.UsualPerSecond;
        var (width, height) = (_question.Plan.Width, _question.Plan.Height);
        var isMp4 = Kind.Format == ExportFormat.Mp4;
        var problem = isMp4 ? _question.Codecs.Mp4ProblemOf(width, height, _triedRate, Kind.Quality) : Codec is { } codec ? _question.Codecs.ProblemOf(codec, width, height, _triedRate) : null;
        _codecProblem = problem is null ? null : isMp4 && (width | height) % 2 != 0 ? Texts.OddSize(problem, width, height) : Speech.Details(problem);
    }

    /// <summary>Of the file; null when nobody knows.</summary>
    private long? SizeOf(FilmPlan plan) => Kind.Format switch
    {
        ExportFormat.Uncompressed => _question.SizeOf(plan),
        ExportFormat.Mp4 => Mp4Film.SizeOf(plan.Width, plan.Height, plan.PerSecond, plan.Count, Kind.Quality, plan.HasSound),
        _ => null,
    };

    private void Check()
    {
        var plan = Plan;
        _problem.Text = Wrong(Rate, RateField) ?? Wrong(First, FrameField) ?? Wrong(Last, FrameField) ?? plan?.Problem ?? _codecProblem ?? "";
        _facts.Text = plan is not { Problem: null } ? ""
            : Texts.ExportFacts(plan.Count, plan.Count / (double)plan.PerSecond, SizeOf(plan), Kind switch { { Format: not ExportFormat.Mp4 } => "", { Quality: Mp4Quality.Best } => Texts.SizeDependsOnPictures, _ => Texts.SizeDependsOnMotion }, plan.HasAlpha);
        _accept.Enabled = _problem.Text.Length == 0;
        if (_dpi > 0 && HeightOf(_problem, _problem.Width) > _problem.Height)
        {
            Rescale(_dpi);
        }

        static string? Wrong(TextBox box, NumberField field) => Number(box, field) is null ? Texts.WrongField(box.AccessibleName!, field.Least, field.Most, field.IsWhole) : null;
    }
}
