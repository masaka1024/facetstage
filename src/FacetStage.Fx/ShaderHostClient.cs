using FacetStage.FxHost;

namespace FacetStage.Fx;

/// <summary>A shader could not be compiled for a reason outside its text. The message is a sentence for the user without its full stop.</summary>
/// <param name="isLasting">Whether the same shader would fail again: the compiler crashed or reached a limit. Otherwise the fault is not the shader's.</param>
internal sealed class ShaderHostException(string message, bool isLasting, Exception? inner = null) : Exception(message, inner)
{
    public bool IsLasting { get; } = isLasting;
}

/// <param name="Time">For one request.</param>
/// <param name="Memory">Bytes, for one host.</param>
/// <param name="Hosts">How many may run at the same time.</param>
internal sealed record ShaderHostLimits(TimeSpan Time, long Memory, int Hosts)
{
    /// <summary>Half the processors, so that the PC stays usable, but no more than 8, because each host may use 2 GB.</summary>
    public static ShaderHostLimits Default { get; } = new(TimeSpan.FromSeconds(60), 2L << 30, Math.Clamp(Environment.ProcessorCount / 2, 2, 8));
}

/// <summary>
/// Runs Microsoft's shader compilers in programs of their own (FacetStage.FxHost.exe), so that this program survives when
/// they crash, never end or use up all memory. A host is started when it is first needed and then used again; after a
/// failure the next request gets a new one. Safe for several threads.
/// </summary>
/// <param name="file">Full path of the host.</param>
internal sealed class ShaderHostClient(string file, ShaderHostLimits limits) : IDisposable
{
    private readonly SemaphoreSlim _places = new(limits.Hosts);
    private readonly Stack<ShaderHost> _idle = new();
    private bool _isDisposed;
    private int _failures;

    /// <summary>The host beside this program.</summary>
    public static string DefaultFile { get; } = Path.Combine(AppContext.BaseDirectory, "FacetStage.FxHost.exe");

    /// <summary>Lasts as long as the program; its hosts end with it.</summary>
    public static ShaderHostClient Default { get; } = new(DefaultFile, ShaderHostLimits.Default);

    /// <param name="cancel">Gives up, also while waiting for a host or in the middle of the work.</param>
    /// <exception cref="ShaderHostException">The compiler crashed or reached a limit, or the host does not work.</exception>
    /// <exception cref="OperationCanceledException"/>
    public CompilerOutput Compile(CompileRequest request, CancellationToken cancel = default) =>
        Run(MessageKind.Compile, writer => HostProtocol.Write(writer, request), _ => null, () => { }, cancel);

    /// <summary>Expands includes and macros.</summary>
    /// <param name="open">Gets the name of an include and returns the text of the file, or null.</param>
    /// <param name="close">The include opened last has been read.</param>
    /// <param name="cancel">Gives up, also while waiting for a host or in the middle of the work.</param>
    /// <exception cref="ShaderHostException">The compiler crashed or reached a limit, or the host does not work.</exception>
    /// <exception cref="OperationCanceledException"/>
    public CompilerOutput Preprocess(PreprocessRequest request, Func<string, byte[]?> open, Action close, CancellationToken cancel = default) =>
        Run(MessageKind.Preprocess, writer => HostProtocol.Write(writer, request), open, close, cancel);

    /// <summary>The processes that wait for work.</summary>
    internal int[] IdleProcesses
    {
        get
        {
            lock (_idle)
            {
                return [.. _idle.Select(host => host.ProcessId)];
            }
        }
    }

    /// <summary>How many requests have failed because of the host, a crash or a limit; not those given up.</summary>
    internal int Failures => _failures;

    /// <summary>Ends all hosts; one that is at work, when it is done.</summary>
    public void Dispose()
    {
        lock (_idle)
        {
            _isDisposed = true;
            while (_idle.TryPop(out var host))
            {
                host.Dispose();
            }
        }
    }

    private CompilerOutput Run(MessageKind kind, Action<BinaryWriter> request, Func<string, byte[]?> open, Action close, CancellationToken cancel)
    {
        _places.Wait(cancel);
        ShaderHost? host = null;
        try
        {
            host = Take();
            var output = host.Run(kind, request, open, close, cancel);
            Return(host);
            host = null;
            return output;
        }
        catch (ShaderHostException)
        {
            Interlocked.Increment(ref _failures);
            throw;
        }
        finally
        {
            // Whatever went wrong, a host in the middle of a request is of no more use.
            host?.Dispose();
            _places.Release();
        }
    }

    private ShaderHost Take()
    {
        lock (_idle)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            while (_idle.TryPop(out var host))
            {
                if (!host.HasEnded)
                {
                    return host;
                }

                host.Dispose();
            }
        }

        return new ShaderHost(file, limits);
    }

    private void Return(ShaderHost host)
    {
        lock (_idle)
        {
            if (!_isDisposed)
            {
                _idle.Push(host);
                return;
            }
        }

        host.Dispose();
    }
}
