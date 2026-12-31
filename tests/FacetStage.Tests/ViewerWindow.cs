using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using Image = FacetStage.Formats.Image;

namespace FacetStage.Tests;

/// <summary>
/// The window of "show" on a thread of its own, as a program would have it. It never takes the focus, and nothing but messages
/// to its own handles is sent. While it is open the drawing thread is the one that may use the GPU.
/// </summary>
internal sealed class ViewerWindow : IDisposable
{
    /// <summary>Generous: the first picture of a scene may have to compile shaders.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private readonly Thread _thread;
    private readonly TaskCompletionSource<ViewerForm> _shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Image> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private (int Skip, TaskCompletionSource<Image> Result)? _wanted;
    private Exception? _error;
    private StaysOpen? _staysOpen;
    private ViewerForm? _form;

    /// <param name="clock">Null for the real time.</param>
    public ViewerWindow(Gpu gpu, FrameState scene, Func<float>? clock = null, FrameMeasure? measure = null)
    {
        _thread = new Thread(() =>
        {
            try
            {
                // An error in a handler comes out of Run, and does not open a window of .NET on the screen.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                using var form = new ViewerForm(gpu, scene, "場面", window => new ViewerSession(gpu, scene, window) { Clock = clock, Measure = measure, Showing = Look }, takesFocus: false);
                _staysOpen = new StaysOpen(form);
                form.Shown += (_, _) => _shown.TrySetResult(form);
                Application.Run(form);
            }
            catch (Exception error)
            {
                _error = error;
                _shown.TrySetException(error);
            }
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _form = Wait(_shown.Task);

        void Look(GpuTexture next)
        {
            if (!_first.Task.IsCompleted)
            {
                _first.SetResult(_form!.Session.Gpu.ReadImage(next));
            }

            lock (_first)
            {
                if (_wanted is var (skip, result))
                {
                    _wanted = skip > 0 ? (skip - 1, result) : null;
                    if (skip == 0)
                    {
                        result.SetResult(_form!.Session.Gpu.ReadImage(next));
                    }
                }
            }
        }
    }

    public ViewerSession Session => _form!.Session;

    /// <summary>What the window showed first.</summary>
    public Image First => Wait(_first.Task);

    /// <summary>A picture for which everything counts that was done before this call.</summary>
    public Image Next()
    {
        var result = new TaskCompletionSource<Image>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_first)
        {
            // The one that is being drawn may still be from before.
            _wanted = (1, result);
        }

        return Wait(result.Task);
    }

    public void Do(Action<ViewerForm> action) => _form!.Invoke(() => action(_form));

    public T Get<T>(Func<ViewerForm, T> value) => _form!.Invoke(() => value(_form));

    /// <summary>The size of the picture, not of the window.</summary>
    public void Resize(int width, int height) => WaitUntil(form => _staysOpen!.TryResize(
        () => form.ClientSize += new System.Drawing.Size(width, height) - form.Picture.ClientSize,
        () => Assert.Equal((width, height), (form.Picture.ClientSize.Width, form.Picture.ClientSize.Height))));

    /// <summary>Only this keeps it minimised; see <see cref="StaysOpen"/>.</summary>
    public void Minimize() => Do(_ => _staysOpen!.Minimize());

    public void Restore() => Do(_ => _staysOpen!.Restore());

    /// <summary>Whether a window of its thread has the focus, which must never be.</summary>
    public bool HasFocus => Get(_ => GetFocus() != 0 || GetActiveWindow() != 0);

    /// <summary>All at once, so that the real mouse cannot get in between.</summary>
    /// <param name="messages">WM_..., wParam, and x and y for lParam.</param>
    public void SendToPicture(params (int Message, int W, int X, int Y)[] messages) => Do(form =>
    {
        foreach (var (message, w, x, y) in messages)
        {
            SendMessage(form.Picture.Handle, message, w, (y << 16) | (x & 0xFFFF));
        }
    });

    public void WaitUntil(Func<ViewerForm, bool> condition)
    {
        if (!SpinWait.SpinUntil(() => Get(condition), Patience))
        {
            var state = Get(form => $"WindowState {form.WindowState}, IsResting {form.Session.IsResting}");
            Assert.Fail($"What the test waits for did not happen. {state}, {WindowReport.Pictures(() => Session.Shown)}. {WindowReport.Of(Environment.ProcessId)}");
        }
    }

    /// <summary>Waits for a window that closes by itself.</summary>
    /// <param name="patience">Null for a generous time.</param>
    public void WaitForEnd(TimeSpan? patience = null)
    {
        Assert.True(_thread.Join(patience ?? Patience), $"The window did not close. {WindowReport.Of(Environment.ProcessId)}");
        if (Interlocked.Exchange(ref _error, null) is { } error)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }

    public void Close()
    {
        Exception? thrown = null;
        try
        {
            Do(form =>
            {
                try
                {
                    form.Close();
                }
                catch (Exception error)
                {
                    thrown = error;
                }
            });
        }
        catch (InvalidOperationException)
        {
            // Closed already.
        }
        catch (Exception) when (_thread.Join(Patience) && _error is not null)
        {
            // An error has ended the window meanwhile; it is thrown below.
        }

        // It may still be open.
        if (thrown is not null)
        {
            ExceptionDispatchInfo.Throw(thrown);
        }

        WaitForEnd();
    }

    public void Dispose()
    {
        if (_thread.IsAlive)
        {
            Close();
        }
        else
        {
            WaitForEnd();
        }
    }

    private static T Wait<T>(Task<T> task)
    {
        try
        {
            return task.WaitAsync(Patience, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        }
        catch (TimeoutException error)
        {
            throw new TimeoutException($"No picture came. {WindowReport.Of(Environment.ProcessId)}", error);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetFocus();

    [DllImport("user32.dll")]
    private static extern nint GetActiveWindow();

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint w, nint l);
}
