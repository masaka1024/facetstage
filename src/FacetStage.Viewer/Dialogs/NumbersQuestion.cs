namespace FacetStage.Viewer;

/// <summary>One number that the user can type.</summary>
/// <param name="Mark">What stands before the box: what is done with the number. Empty for nothing.</param>
/// <param name="Start">What stands in it at first, with as many digits.</param>
/// <param name="IsWhole">Nothing behind the point.</param>
internal sealed record NumberField(string Mark, decimal Start, decimal Least = -1_000_000, decimal Most = 1_000_000, bool IsWhole = false)
{
    /// <summary>The box is empty at first, and the user has to say the number.</summary>
    public bool IsBlank { get; init; }
}

internal sealed record NumberRow(string Name, params NumberField[] Fields);

/// <summary>A list of which one entry counts.</summary>
internal sealed record ChoiceField(string Name, string[] Items);

/// <summary>What one of MMD's small windows with numbers asks. The rows and the names are those of MMD.</summary>
/// <param name="Marks">Switches below the numbers.</param>
internal sealed record NumbersQuestion(string Title, NumberRow[] Rows, params string[] Marks)
{
    /// <summary>For each mark whether it is on at first; null for all.</summary>
    public bool[]? AreOn { get; init; }

    /// <summary>Whether at least one mark has to be on, as they say what is meant at all.</summary>
    public bool NeedsMark { get; init; } = true;

    /// <summary>One of several things, below the numbers if there are any; null for none. The first is what it begins with.</summary>
    public ChoiceField? Choice { get; init; }

    /// <summary>What the user should know about it; empty for nothing.</summary>
    public string Note { get; init; } = "";

    /// <summary>On the button that takes the numbers.</summary>
    public string Accept { get; init; } = Texts.AcceptButton;
}

/// <param name="Numbers">Row by row, as they were typed: a float would be another number.</param>
internal sealed record NumbersAnswer(decimal[] Numbers, bool[] Marks)
{
    /// <summary>Position in <see cref="ChoiceField.Items"/>.</summary>
    public int Choice { get; init; }
}
