using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>What the window has to say without stopping the user: one sentence in the notice, and the list of warnings.</summary>
/// <param name="isRead">Off when nobody reads it, as the window closes by itself.</param>
internal sealed class Messages(NoticeBar notice, PlayBar bar, TextBox list, MmdFinder finder, AutoSave? auto, ErrorLog log, bool isRead)
{
    private bool _hasLooked = !isRead;

    /// <summary>The window is gone, and nobody reads anything any more. Files can still be on their way then, and what comes of them would be written into controls that are gone, too.</summary>
    public bool AreOver { get; set; }

    /// <summary>That an error ended the program the last time; null when it did not, or the user has put it away.</summary>
    private Wording? _last;

    /// <summary>Of the drawing.</summary>
    private string[] _said = [];
    private Wording? _aboutCard, _aboutMmd, _aboutCopies;

    /// <summary>What could not be said yet, as the notice belonged to an opening.</summary>
    private string _owed = "";

    /// <summary>What the user waits for in the project that he has, and how he gives it up; null for nothing. And what the notice says beside that.</summary>
    private (Wording Text, Action GiveUp)? _wait;
    private string _beside = "";

    /// <summary>The notice belongs to an opening that the user can still give up, and nothing else may take its place.</summary>
    public bool IsWaiting => notice.IsWaiting && !HasOwnWait;

    /// <summary>What the notice says beside that an error ended the program the last time, and beside what the user waits for.</summary>
    public string Said => HasOwnWait ? _beside : _last is null ? notice.Message : Texts.Lines(notice.Message.Replace(_last, "", StringComparison.Ordinal).Split(Environment.NewLine));

    /// <summary>Whether the notice shows <see cref="_wait"/>: an opening can have taken it.</summary>
    private bool HasOwnWait => notice.Waiter == this;

    /// <summary>What the list says.</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>
    /// In place of what the notice says now. Also that an error ended the program the last time, which nobody could say then: that stays below whatever else there is to say until the user
    /// puts it away, as after a crash there is much to say at once.
    /// </summary>
    /// <param name="text">Empty for nothing.</param>
    public void Say(string text)
    {
        if (AreOver)
        {
            return;
        }

        if (!_hasLooked)
        {
            (_hasLooked, _last) = (true, log.TakeUnsaid());
            notice.PutAway += () => _last = null;
        }

        // What the notice says already can be said again, with that below it.
        var isIn = _last is not null && text.EndsWith(_last!, StringComparison.Ordinal);
        if (_wait is null)
        {
            notice.Tell(Wording.Same(Texts.Lines(text, isIn ? null : _last?.ToString())));
            return;
        }

        _beside = isIn ? Texts.Lines(text[..^_last!.ToString().Length].Split(Environment.NewLine)) : text;
        ShowWait();
    }

    /// <summary>
    /// What the user waits for in the project that he has. It stands below what the notice says, with the button that gives it up, and goes without taking that with it. An opening keeps the notice for
    /// itself.
    /// </summary>
    /// <param name="text">Also says which wait is over: of two the later one is shown.</param>
    public void WaitMeanwhile(Wording text, bool begins, Action giveUp)
    {
        if (begins)
        {
            _beside = _wait is not null ? _beside : IsWaiting ? "" : Said;
            _wait = (text, giveUp);
            if (!IsWaiting)
            {
                ShowWait();
            }
        }
        else if (_wait is var (waited, _) && waited.Equals(text))
        {
            var isShown = HasOwnWait;
            _wait = null;
            if (isShown)
            {
                Say(_beside);
            }
        }
    }

    private void ShowWait()
    {
        if (!AreOver)
        {
            notice.Wait(Wording.Same(Texts.Lines(_beside, _wait!.Value.Text, _last?.ToString())), _wait.Value.GiveUp, this);
        }
    }

    /// <summary>The same, but while the notice belongs to an opening that keeps it, with its button, and this comes after it.</summary>
    public void SayWhenFree(string text)
    {
        if (IsWaiting)
        {
            Owe(text);
        }
        else
        {
            Say(text);
        }
    }

    /// <summary>What still has to be said, unless the notice belongs to an opening. When there is nothing, the notice stays as it is.</summary>
    public void SayOwed()
    {
        if (!IsWaiting && TakeOwed() is { Length: > 0 } text)
        {
            Say(text);
        }
    }

    /// <summary>For whoever has the next word.</summary>
    public void Owe(string text) => _owed = Texts.Lines([.. _owed.Split(Environment.NewLine).Concat(text.Split(Environment.NewLine)).Distinct()]);

    /// <summary>What still has to be said, once.</summary>
    public string TakeOwed()
    {
        (var owed, _owed) = (_owed, "");
        return owed;
    }

    /// <summary>What is so for a while only: it stands below what the notice says already, and goes without taking that with it.</summary>
    public void SayMeanwhile(Wording text, bool begins)
    {
        TakeBack(text);
        if (begins && !IsWaiting)
        {
            Say(Texts.Lines([.. Said.Split(Environment.NewLine), text]));
        }
    }

    /// <summary>This is not so any more. Whatever else the notice says stays.</summary>
    public void TakeBack(Wording text)
    {
        var said = HasOwnWait ? _beside : notice.Message;
        if (!IsWaiting && said.Contains(text, StringComparison.Ordinal))
        {
            Say(Texts.Lines(said.Replace(text, "", StringComparison.Ordinal).Split(Environment.NewLine)));
        }
    }

    /// <summary>What is wrong with the graphics card in use. It is said with the next word of the notice, and stands in the list as long as it is so.</summary>
    /// <param name="problem">Null when nothing is.</param>
    public void KnowsCard(Wording? problem)
    {
        if (_aboutCard is { } old)
        {
            // Not so any more.
            _owed = Texts.Lines(_owed.Replace(old, "", StringComparison.Ordinal).Split(Environment.NewLine));
        }

        _aboutCard = problem;
        Owe(problem?.ToString() ?? "");
        ShowWarnings();
    }

    /// <summary>Without its MMD files of a project may be missing.</summary>
    public void KnowsMmd(bool isKnown)
    {
        _aboutMmd = isKnown ? null : Texts.WithoutMmd;
        ShowWarnings();
    }

    public void Warn(string[] warnings)
    {
        _said = warnings;
        ShowWarnings();
    }

    public void SayWhenCopiesFail()
    {
        var problem = auto?.Problem;
        if (Equals(problem, _aboutCopies))
        {
            return;
        }

        _aboutCopies = problem;
        ShowWarnings();
        if (problem is not null && !IsWaiting)
        {
            Say(problem);
        }
    }

    /// <summary>
    /// The language is another now. What is so for a while turns into it, as it has to be found again when it is over; what has happened stays as it was said, for whoever is just reading it.
    /// </summary>
    /// <param name="before">In which it was said.</param>
    public void SayAgain(Language before)
    {
        if (AreOver)
        {
            return;
        }

        var lasting = new[] { _last, _aboutCard, _aboutCopies, Texts.ModelsAreHidden, Texts.LinesAreWide, Texts.ReadingBeforeModels, Texts.WritingPicture }.OfType<Wording>().ToArray();
        (_owed, _beside) = (Turned(_owed), Turned(_beside));
        if (HasOwnWait)
        {
            ShowWait();
        }
        else if (IsWaiting)
        {
            notice.SayAgain();
        }
        else
        {
            notice.Tell(Wording.Same(Turned(notice.Message)));
        }

        ShowWarnings();

        string Turned(string text) => lasting.Aggregate(text, (said, each) => said.Replace(each.In(before), each, StringComparison.Ordinal));
    }

    public void ShowWarnings()
    {
        if (AreOver)
        {
            return;
        }

        Warnings = [.. new[] { _aboutCard, _aboutMmd, finder.Problem, _aboutCopies }.OfType<Wording>().Select(problem => problem.ToString()), .. _said];
        list.Text = Texts.ListOf(Warnings);
        bar.ShowWarnings(Warnings.Count);
    }
}
