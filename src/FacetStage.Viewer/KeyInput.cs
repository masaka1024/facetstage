namespace FacetStage.Viewer;

/// <summary>Gives the keys of the main window, and of those that the picture can be in, to the <see cref="Commands"/>, except those that the control with the focus needs itself.</summary>
/// <param name="windows">All of these windows. What is half typed can be in each.</param>
/// <param name="picture">Has the focus when nothing else is meant by the keys.</param>
/// <param name="giveBack">Gives the keys to the project again.</param>
/// <param name="isPlaybackOnly">Whether nothing but the picture and the controls below it is shown.</param>
/// <param name="isFull">Whether this window is the one that fills the screen.</param>
internal sealed class KeyInput(
    MainForm form, Func<IEnumerable<Form>> windows, CommandTable commands, Control picture, Button play, Questions questions, Action giveBack, Func<bool> isPlaybackOnly, Func<Form, bool> isFull)
{
    private const int WasDown = 1 << 30;

    /// <summary>The innermost control with the focus; a <see cref="NumberBox"/> as a whole.</summary>
    public static Control? FocusedIn(Form form)
    {
        var control = form.ActiveControl;
        while (control is ContainerControl { ActiveControl: { } inner } and not NumberBox)
        {
            control = inner;
        }

        return control;
    }

    /// <summary>What is half typed counts, also without the Enter key.</summary>
    public void ConfirmTyped()
    {
        foreach (var window in windows())
        {
            Confirm(FocusedIn(window));
        }
    }

    /// <inheritdoc cref="ConfirmTyped"/>
    /// <param name="box">Where it stands; anything else has nothing typed.</param>
    public static void Confirm(Control? box)
    {
        if (box is NumberBox number)
        {
            number.Confirm();
        }
        else if (box is ValueBox { IsTyped: true } value)
        {
            value.Confirm();
        }
    }

    /// <summary>For the automatic copy, which comes while the user writes: what stands in the box counts already, and he can write on.</summary>
    public void CountTyped()
    {
        foreach (var window in windows())
        {
            (FocusedIn(window) as ValueBox)?.Count();
        }
    }

    /// <param name="from">The window that got it.</param>
    /// <returns>Whether nobody else shall get the key.</returns>
    public bool Take(Form from, in Message message, Keys keyData)
    {
        if (from == form && form.Menu.IsActive)
        {
            // Its letters, arrows and Enter choose in the menus.
            return false;
        }

        var key = Shortcuts.KeyOf(keyData, message.LParam);
        var focused = FocusedIn(from);
        if (focused is NumberBox box && key == Keys.Enter)
        {
            box.Confirm();
            return true;
        }

        if (focused is ValueBox value)
        {
            switch (key)
            {
                case Keys.Escape:
                    return value.Drop();
                case Keys.Enter:
                    // The next key means the project again: a second Enter registers what was typed. After a wrong number too.
                    value.Confirm();
                    giveBack();
                    return true;
                case Keys.Tab or (Keys.Tab | Keys.Shift):
                    value.Confirm();
                    return GoOn(from, value, key == Keys.Tab ? 1 : -1);
            }
        }

        if (key == Keys.F6 && !isFull(from))
        {
            // With the Tab key the models are chosen, so another one has to lead to the controls, and back.
            if (focused is null || focused == picture)
            {
                from.SelectNextControl(from == form ? form.Bar : picture, forward: true, tabStopOnly: true, nested: true, wrap: true);
            }
            else
            {
                giveBack();
            }

            return true;
        }

        if (IsOfControl(focused, key) || Find(from, focused, key) is not { } command)
        {
            return false;
        }

        // A key that means something is never given on, also when it cannot be done now: then it does nothing, and Windows makes no sound.
        if (((long)message.LParam & WasDown) == 0 || Shortcuts.Repeats(command))
        {
            commands.Run(command);
        }

        return true;
    }

    /// <summary>To the next number of the same panel, or the one before. Behind the last one the Tab key leads on as everywhere in Windows.</summary>
    /// <returns>Whether there is one.</returns>
    private static bool GoOn(Form window, ValueBox from, int by)
    {
        ValueBox[] boxes = [.. from.Parent!.Controls.OfType<ValueBox>().Where(box => box.CanSelect || box == from).OrderBy(box => box.TabIndex)];
        if (boxes.ElementAtOrDefault(Array.IndexOf(boxes, from) + by) is not { } next)
        {
            return false;
        }

        window.ActiveControl = next;
        return true;
    }

    private Command? Find(Form from, Control? focused, Keys key)
    {
        if (isFull(from))
        {
            return questions.AreOpen ? null : Shortcuts.Find(key, ShortcutPlace.FullScreen);
        }

        var isBox = focused is NumberBox or TextBoxBase or ListControl or UpDownBase;

        // Boxes have no use for these two: they take digits only, or nothing at all.
        if (!questions.AreOpen && key is Keys.P or Keys.Space && focused is NumberBox or TextBoxBase { ReadOnly: true })
        {
            return Command.Play;
        }

        // With nothing typed there is nothing in the box to take back: what was confirmed just now is meant.
        if (!questions.AreOpen && focused is ValueBox { IsTyped: false } && key is (Keys.Control | Keys.Z) or (Keys.Control | Keys.Y))
        {
            return Shortcuts.Find(key, ShortcutPlace.Window);
        }

        return Shortcuts.Find(key, questions.AreOpen ? ShortcutPlace.Dialog : isBox ? ShortcutPlace.TextBox : isPlaybackOnly() ? ShortcutPlace.FullPlayback : ShortcutPlace.Window);
    }

    /// <summary>
    /// A button or mark is pressed with the space key, and a button with Enter; the one that plays does that with both. A slider goes with the arrows alone; with Ctrl
    /// they mean the keys of the project. From everything but the picture the Tab key leads to the next control, as everywhere in Windows.
    /// </summary>
    private bool IsOfControl(Control? focused, Keys key)
    {
        if (focused is null || focused == picture)
        {
            return false;
        }

        return key switch
        {
            Keys.Tab or (Keys.Tab | Keys.Shift) => true,
            Keys.Space => focused is ButtonBase && focused != play,
            Keys.Enter => focused is Button,
            Keys.Left or Keys.Right or Keys.Up or Keys.Down => focused is FrameSlider or TrackBar or RadioButton,
            _ => false,
        };
    }
}
