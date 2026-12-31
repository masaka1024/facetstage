namespace FacetStage.Viewer;

/// <summary>Does something at once and then once a second, on another thread than that which draws, as asking Windows can take milliseconds.</summary>
internal sealed class EachSecond(Action action) : IDisposable
{
    private readonly System.Threading.Timer _timer = new(_ => action(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));

    /// <summary>Also waits for the one that is running: what it uses may be gone right after.</summary>
    public void Dispose()
    {
        using var isDone = new ManualResetEvent(false);
        if (_timer.Dispose(isDone))
        {
            isDone.WaitOne();
        }
    }
}
