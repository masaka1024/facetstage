using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FacetStage.Tests;

/// <summary>
/// Opens the window of a test again, without the focus, when somebody else has minimised it. Programs that control the desktop put away the windows of all others, and nothing is
/// drawn in a minimised one. What the test itself asks for stays. All is called by the thread of the window.
/// </summary>
internal sealed class StaysOpen
{
    private const int ShowWithoutActivating = 4, MinimiseWithoutActivating = 7;

    private readonly Form _form;
    private bool _isWanted;

    /// <param name="form">Before it is shown.</param>
    public StaysOpen(Form form)
    {
        _form = form;
        var output = TestContext.Current.TestOutputHelper;
        form.Resize += (_, _) =>
        {
            if (IsPutAway)
            {
                TimesPutAway++;

                // Windows is still in the middle of it.
                form.BeginInvoke(() =>
                {
                    if (IsPutAway)
                    {
                        // A fault of the program would look the same, and must not stay unseen.
                        output?.WriteLine($"{DateTime.Now:HH:mm:ss.fff}: the test did not minimise the window; opened again.");
                        ShowWindow(form.Handle, ShowWithoutActivating);
                    }
                });
            }
        };
    }

    /// <summary>
    /// Grows whenever somebody else minimises it. It may then have another size than before, which is no fault of the program: when it is minimised once more just while it opens, Windows
    /// gives the size of a minimised window to the open one, which makes it as small as it can be.
    /// </summary>
    public int TimesPutAway { get; private set; }

    /// <summary>Asks Windows: the form knows it a little later when another thread did it.</summary>
    private bool IsPutAway => !_isWanted && _form.IsHandleCreated && IsIconic(_form.Handle);

    /// <summary>
    /// Gives the window another size. When somebody else minimises it just then, that size is lost: it opens again with the one before, or as small as it can be. So this has to be asked
    /// for again until it is true.
    /// </summary>
    /// <param name="then">What is to be looked at with that size, before anybody else can do something to the window.</param>
    /// <returns>Whether it was open all the time.</returns>
    public bool TryResize(Action resize, Action? then = null)
    {
        if (!IsPutAway)
        {
            resize();
        }

        if (IsPutAway)
        {
            return false;
        }

        then?.Invoke();
        return true;
    }

    public void Minimize()
    {
        _isWanted = true;
        ShowWindow(_form.Handle, MinimiseWithoutActivating);
    }

    public void Restore()
    {
        _isWanted = false;
        ShowWindow(_form.Handle, ShowWithoutActivating);
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);
}
