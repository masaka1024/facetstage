using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>Where the user is when he presses a key.</summary>
internal enum ShortcutPlace
{
    Window,

    /// <summary>In a box for text or numbers, whose keys write and move the caret.</summary>
    TextBox,

    /// <summary>In a small window of its own.</summary>
    Dialog,

    /// <summary>In one that stays open beside the main one, see <see cref="BesideForm"/>.</summary>
    Beside,

    /// <summary>Only the picture is shown, so nothing may change that the user cannot see.</summary>
    FullPlayback,

    /// <summary>The picture has the whole screen: as <see cref="FullPlayback"/>, but Esc leads back from there.</summary>
    FullScreen,
}

/// <summary>
/// MMD's keys. The source is its manual (readme.txt) and the texts of its menus, except where it says otherwise. Two of them lie elsewhere on other keyboards than the Japanese one:
/// ろ beside the right shift key and む beside the Enter key.
/// </summary>
internal static class Shortcuts
{
    private const int ToKeyWithSide = 3, Extended = 0x100, FirstOfKeypad = 0x47;

    private static readonly Dictionary<Keys, Command> Usual = new()
    {
        [Keys.Enter] = Command.Register,
        [Keys.P] = Command.Play,

        // Of stage 2. MMD has no use for it.
        [Keys.Space] = Command.Play,
        [Keys.Control | Keys.Z] = Command.Undo,
        [Keys.Control | Keys.Y] = Command.Redo,
        [Keys.Control | Keys.C] = Command.Copy,
        [Keys.Control | Keys.V] = Command.Paste,
        [Keys.Delete] = Command.Delete,
        [Keys.A] = Command.SelectAllBones,
        [Keys.S] = Command.SelectUnregistered,
        [Keys.D] = Command.AddCentreBias,
        [Keys.F] = Command.PasteToFrame,
        [Keys.I] = Command.InsertFrame,
        [Keys.K] = Command.RemoveFrame,
        [Keys.U] = Command.InsertMorphFrame,
        [Keys.J] = Command.RemoveMorphFrame,
        [Keys.R] = Command.CorrectBoneKeys,
        [Keys.H] = Command.RegisterMorphs,
        [Keys.G] = Command.GoToKept,
        [Keys.L] = Command.LocalOrGlobal,
        [Keys.V] = Command.Translucent,
        [Keys.Shift | Keys.V] = Command.Transparent,
        [Keys.B] = Command.BlackBackground,
        [Keys.Tab] = Command.NextModel,
        [Keys.Shift | Keys.Tab] = Command.PreviousModel,
        [Keys.OemBackslash] = Command.NextModel,

        // Not in the manual: with Shift as Tab does it.
        [Keys.Shift | Keys.OemBackslash] = Command.PreviousModel,
        [Keys.OemCloseBrackets] = Command.AutomaticCurves,
        [Keys.Left] = Command.PreviousFrame,
        [Keys.Right] = Command.NextFrame,
        [Keys.Control | Keys.Left] = Command.KeyBefore,
        [Keys.Control | Keys.Right] = Command.NextKey,
        [Keys.Up] = Command.BoneAbove,
        [Keys.Down] = Command.BoneBelow,

        // The manual has only 1. The others are ASSUMED: they lie as in other programs for MMD, and could not be recorded.
        [Keys.NumPad0] = Command.ViewCamera,
        [Keys.NumPad1] = Command.ViewBottom,
        [Keys.NumPad2] = Command.ViewFront,
        [Keys.NumPad4] = Command.ViewLeft,
        [Keys.NumPad5] = Command.ViewTop,
        [Keys.NumPad6] = Command.ViewRight,
        [Keys.NumPad8] = Command.ViewBack,
    };

    /// <summary>They write nothing and mean nothing to a box.</summary>
    private static readonly Dictionary<Keys, Command> InBoxesToo = new()
    {
        [Keys.Control | Keys.S] = Command.Save,

        // Not MMD's, but every program has them.
        [Keys.Control | Keys.O] = Command.Open,
        [Keys.Control | Keys.N] = Command.New,
        [Keys.Alt | Keys.Enter] = Command.FullScreen,
        [Keys.Control | Keys.Shift | Keys.E] = Command.UseEffects,
    };

    /// <param name="key">With Shift, Ctrl and Alt.</param>
    public static Command? Find(Keys key, ShortcutPlace place) => place switch
    {
        ShortcutPlace.Window => Look(Usual, key) ?? Look(InBoxesToo, key),
        ShortcutPlace.TextBox => Look(InBoxesToo, key),
        ShortcutPlace.Beside => (Look(Usual, key) ?? Look(InBoxesToo, key)) is (Command.Undo or Command.Redo or Command.Save or Command.UseEffects) and var command ? command : null,
        ShortcutPlace.FullPlayback when key == Keys.Escape => Command.PlaybackOnly,
        ShortcutPlace.FullScreen when key == Keys.Escape => Command.FullScreen,
        ShortcutPlace.FullPlayback or ShortcutPlace.FullScreen => Look(Usual, key) is Command.Play ? Command.Play : Look(InBoxesToo, key) is { } command and not Command.UseEffects ? command : null,
        _ => null,
    };

    /// <summary>Whether it goes on while the key is held down. All others happen once; so the Enter key that has closed a small window registers nothing.</summary>
    public static bool Repeats(Command command) => command is Command.NextFrame or Command.PreviousFrame or Command.NextKey or Command.KeyBefore or Command.BoneAbove or Command.BoneBelow
        or Command.Undo or Command.Redo;

    /// <summary>The Japanese input takes every key while it is on, and Windows then only says where on the keyboard it lies. That decides, whatever would be written.</summary>
    /// <param name="key">As Windows says it, with Shift, Ctrl and Alt.</param>
    /// <param name="details">The second number of the message, which has the place.</param>
    public static Keys KeyOf(Keys key, nint details)
    {
        if ((key & Keys.KeyCode) != Keys.ProcessKey)
        {
            return key;
        }

        // Without the mark of the arrows between the letters and the keypad it is the keypad, whose keys Windows would call arrows here.
        var place = (int)(details >> 16) & 0x1FF;
        var found = place is >= FirstOfKeypad and <= 0x52 && Keypad[place - FirstOfKeypad] is var number and not Keys.None
            ? number
            : (Keys)MapVirtualKeyW((uint)((place & 0xFF) | ((place & Extended) == 0 ? 0 : 0xE000)), ToKeyWithSide);
        return found == Keys.None ? key : found | (key & Keys.Modifiers);
    }

    /// <summary>7, 8, 9, minus, 4, 5, 6, plus, 1, 2, 3, 0.</summary>
    private static readonly Keys[] Keypad =
    [
        Keys.NumPad7, Keys.NumPad8, Keys.NumPad9, Keys.None, Keys.NumPad4, Keys.NumPad5, Keys.NumPad6, Keys.None, Keys.NumPad1, Keys.NumPad2, Keys.NumPad3, Keys.NumPad0,
    ];

    private static Command? Look(Dictionary<Keys, Command> keys, Keys key) => keys.TryGetValue(key, out var command) ? command : null;

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint code, uint kind);
}
