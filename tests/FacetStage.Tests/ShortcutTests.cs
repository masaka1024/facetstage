using System.Windows.Forms;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>Which key means what, and where. That the window does it stands in <see cref="MainFormTests"/>.</summary>
public sealed class ShortcutTests
{
    /// <summary>
    /// "M" stands in MMD's manual or in the text of a menu, "R" was seen in MMD, "P" is of the plan, "F" is our own. The keys of the numeric keypad are ASSUMED except 1, as nobody
    /// could record them.
    /// </summary>
    internal static readonly (Keys Key, Command Command, char Source)[] Expected =
    [
        (Keys.Enter, Command.Register, 'M'), (Keys.P, Command.Play, 'M'), (Keys.Space, Command.Play, 'F'),
        (Keys.Control | Keys.Z, Command.Undo, 'P'), (Keys.Control | Keys.Y, Command.Redo, 'P'), (Keys.Control | Keys.C, Command.Copy, 'P'), (Keys.Control | Keys.V, Command.Paste, 'P'),
        (Keys.Control | Keys.S, Command.Save, 'M'), (Keys.Control | Keys.O, Command.Open, 'F'), (Keys.Control | Keys.N, Command.New, 'F'), (Keys.Delete, Command.Delete, 'P'),
        (Keys.A, Command.SelectAllBones, 'M'), (Keys.S, Command.SelectUnregistered, 'M'), (Keys.D, Command.AddCentreBias, 'M'), (Keys.F, Command.PasteToFrame, 'M'),
        (Keys.I, Command.InsertFrame, 'M'), (Keys.K, Command.RemoveFrame, 'M'), (Keys.U, Command.InsertMorphFrame, 'M'), (Keys.J, Command.RemoveMorphFrame, 'M'),
        (Keys.R, Command.CorrectBoneKeys, 'M'), (Keys.H, Command.RegisterMorphs, 'M'), (Keys.G, Command.GoToKept, 'M'), (Keys.L, Command.LocalOrGlobal, 'M'),
        (Keys.V, Command.Translucent, 'M'), (Keys.Shift | Keys.V, Command.Transparent, 'M'), (Keys.B, Command.BlackBackground, 'M'),
        (Keys.Tab, Command.NextModel, 'M'), (Keys.Shift | Keys.Tab, Command.PreviousModel, 'M'), (Keys.OemBackslash, Command.NextModel, 'M'), (Keys.Shift | Keys.OemBackslash, Command.PreviousModel, 'F'), (Keys.OemCloseBrackets, Command.AutomaticCurves, 'M'),
        (Keys.Left, Command.PreviousFrame, 'M'), (Keys.Right, Command.NextFrame, 'M'), (Keys.Control | Keys.Left, Command.KeyBefore, 'M'), (Keys.Control | Keys.Right, Command.NextKey, 'M'),
        (Keys.Up, Command.BoneAbove, 'M'), (Keys.Down, Command.BoneBelow, 'M'), (Keys.Alt | Keys.Enter, Command.FullScreen, 'M'),
        (Keys.Control | Keys.Shift | Keys.E, Command.UseEffects, 'M'),
        (Keys.NumPad0, Command.ViewCamera, 'F'), (Keys.NumPad1, Command.ViewBottom, 'M'), (Keys.NumPad2, Command.ViewFront, 'F'), (Keys.NumPad4, Command.ViewLeft, 'F'),
        (Keys.NumPad5, Command.ViewTop, 'F'), (Keys.NumPad6, Command.ViewRight, 'F'), (Keys.NumPad8, Command.ViewBack, 'F'),
    ];

    [Fact]
    public void Shortcut_EachKey()
    {
        Assert.All(Expected, shortcut => Assert.Equal(shortcut.Command, Shortcuts.Find(shortcut.Key, ShortcutPlace.Window)));

        // And no other: the user would do something without knowing it.
        var known = Expected.Select(shortcut => shortcut.Key).ToHashSet();
        foreach (var modifiers in new[] { Keys.None, Keys.Shift, Keys.Control, Keys.Alt, Keys.Control | Keys.Shift, Keys.Control | Keys.Alt })
        {
            for (var key = Keys.Back; key <= Keys.OemClear; key++)
            {
                Assert.True(known.Contains(key | modifiers) || Shortcuts.Find(key | modifiers, ShortcutPlace.Window) is null, $"{key | modifiers}");
            }
        }
    }

    /// <summary>Whatever writes, moves the caret or works on the text belongs to the box, whose text undo and the clipboard mean then.</summary>
    [Fact]
    public void Typing_IsNoShortcut()
    {
        foreach (var (key, command, _) in Expected)
        {
            var isFree = command is Command.Save or Command.Open or Command.New or Command.FullScreen or Command.UseEffects;
            Assert.Equal(isFree ? command : null, Shortcuts.Find(key, ShortcutPlace.TextBox));
        }
    }

    /// <summary>In a small window no key does anything to the project behind it.</summary>
    [Fact]
    public void Dialog_HasNoShortcuts() => Assert.All(Expected, shortcut => Assert.Null(Shortcuts.Find(shortcut.Key, ShortcutPlace.Dialog)));

    /// <summary>Nothing of the project is seen, so nothing of it is changed. The manual: P plays there, and Enter only goes together with Alt.</summary>
    [Fact]
    public void FullPlayback_OnlyPlays()
    {
        Command[] usual = [Command.Play, Command.FullScreen, Command.Open, Command.New, Command.Save];
        Assert.All(Expected, shortcut => Assert.Equal(usual.Contains(shortcut.Command) ? shortcut.Command : null, Shortcuts.Find(shortcut.Key, ShortcutPlace.FullPlayback)));
        Assert.Equal(Command.PlaybackOnly, Shortcuts.Find(Keys.Escape, ShortcutPlace.FullPlayback));
    }

    /// <summary>With the Japanese input on Windows names no key, only its place. Places of the usual keyboard: Tab, S, Enter, the arrow to the right, 5 of the keypad.</summary>
    [Theory]
    [InlineData(0x0F, Keys.Tab)]
    [InlineData(0x1F, Keys.S)]
    [InlineData(0x1C, Keys.Enter)]
    [InlineData(0x14D, Keys.Right)]
    [InlineData(0x4C, Keys.NumPad5)]
    [InlineData(0x39, Keys.Space)]
    public void ImeOn_TheKeyIsFoundByItsPlace(int scan, Keys key)
    {
        Assert.Equal(key | Keys.Shift, Shortcuts.KeyOf(Keys.ProcessKey | Keys.Shift, scan << 16));
        Assert.Equal(Keys.A, Shortcuts.KeyOf(Keys.A, scan << 16));
    }

    /// <summary>Held down, only what goes on step by step comes again.</summary>
    [Fact]
    public void Held_OnlyStepsRepeat()
    {
        Command[] steps = [Command.NextFrame, Command.PreviousFrame, Command.NextKey, Command.KeyBefore, Command.BoneAbove, Command.BoneBelow, Command.Undo, Command.Redo];
        Assert.All(Enum.GetValues<Command>(), command => Assert.Equal(steps.Contains(command), Shortcuts.Repeats(command)));
    }
}
