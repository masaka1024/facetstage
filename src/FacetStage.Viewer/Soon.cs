namespace FacetStage.Viewer;

/// <summary>Does something on the thread of a window, whatever thread wants it. Nobody waits for it, and what is wanted several times until then is done once.</summary>
/// <param name="window">When it has gone nothing is done any more.</param>
internal sealed class Soon(Control window, Action action)
{
    private int _isAsked;

    public void Ask()
    {
        if (Interlocked.Exchange(ref _isAsked, 1) != 0)
        {
            return;
        }

        try
        {
            window.BeginInvoke(() =>
            {
                Volatile.Write(ref _isAsked, 0);
                if (!window.IsDisposed)
                {
                    action();
                }
            });
        }
        catch (InvalidOperationException)
        {
            // The window is just gone.
        }
    }
}
