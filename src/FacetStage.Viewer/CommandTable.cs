namespace FacetStage.Viewer;

/// <summary>What each <see cref="Command"/> does. Menus, buttons and keys all come here, so that they do the same and are grey at the same times.</summary>
internal sealed class CommandTable
{
    private readonly Dictionary<Command, (Action Run, Func<bool> IsPossible)> _attached = [];
    private readonly List<(Button Button, Command Command)> _buttons = [];

    /// <summary>Just before something is done, for what is half typed.</summary>
    public event Action? Running;

    /// <summary>Something on which it can depend whether a command is possible is another now, for whoever shows more than buttons.</summary>
    public event Action? Refreshed;

    /// <param name="isPossible">Whether it can be done now; null for always.</param>
    public void Attach(Command command, Action run, Func<bool>? isPossible = null) => _attached.Add(command, (run, isPossible ?? (static () => true)));

    /// <summary>False for what this program does not do; see <see cref="Texts.NotYet"/>.</summary>
    public bool IsAttached(Command command) => _attached.ContainsKey(command);

    public bool CanRun(Command command) => _attached.TryGetValue(command, out var attached) && attached.IsPossible();

    /// <summary>Does nothing when it is not possible now.</summary>
    public void Run(Command command)
    {
        if (CanRun(command))
        {
            Running?.Invoke();
            _attached[command].Run();
        }
    }

    /// <summary>From now on the button does it, and is grey when it is not possible.</summary>
    public void Bind(Button button, Command command)
    {
        button.Click += (_, _) => Run(command);
        _buttons.Add((button, command));
        button.Enabled = false;
    }

    /// <summary>The window of the button has gone.</summary>
    public void Unbind(Button button) => _buttons.RemoveAll(bound => bound.Button == button);

    /// <summary>After anything on which it can depend whether something is possible.</summary>
    public void Refresh()
    {
        foreach (var (button, command) in _buttons)
        {
            var can = CanRun(command);
            if (button.Enabled != can)
            {
                button.Enabled = can;
            }
        }

        Refreshed?.Invoke();
    }
}
