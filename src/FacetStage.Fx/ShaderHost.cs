using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using FacetStage.FxHost;

namespace FacetStage.Fx;

/// <summary>One running FacetStage.FxHost.exe. For one thread at a time. After a failure it can only be disposed.</summary>
internal sealed class ShaderHost : IDisposable
{
    private const int Running = 0;
    private const int Finished = 1;
    private const int Late = 2;
    private const int Canceled = 3;

    /// <summary>How long a host that has closed its output may take to end.</summary>
    private static readonly TimeSpan TimeToEnd = TimeSpan.FromSeconds(5);

    private readonly ShaderHostLimits _limits;
    private readonly JobObject _job;
    private readonly Process _process;

    /// <summary>Of the current request; each has its own, because the timer of the one before may still be about to act.</summary>
    private StrongBox<int> _state = new(Finished);

    /// <param name="file">Full path of the program.</param>
    /// <exception cref="ShaderHostException">It cannot be started.</exception>
    public ShaderHost(string file, ShaderHostLimits limits)
    {
        _limits = limits;
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Environment.SystemDirectory,
        };

        // Without .NET or one of its files the host must end, not show a window and wait.
        start.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
        _process = new Process { StartInfo = start };
        JobObject? job = null;
        try
        {
            _job = job = new JobObject(limits.Memory);
            _process.Start();

            // Until here it only waits for input, whose end would also end it.
            _job.Add(_process);
        }
        catch (Exception error) when (error is Win32Exception or IOException)
        {
            // If it runs already, the end of its input ends it.
            job?.Dispose();
            _process.Dispose();

            // The message of .NET is in English and long; that of Windows is what the user needs.
            var reason = error is Win32Exception windows ? new Win32Exception(windows.NativeErrorCode).Message : error.Message;
            throw new ShaderHostException($"シェーダーの変換プログラム「{file}」を起動できません（{reason}）", isLasting: false, error);
        }

        // .NET writes about a crash there. Nobody needs it, but a full pipe would stop the host.
        _process.ErrorDataReceived += (_, _) => { };
        _process.BeginErrorReadLine();
    }

    public int ProcessId => _process.Id;

    public bool HasEnded => _process.HasExited;

    /// <summary>Sends a request and waits for its result.</summary>
    /// <param name="open">Gets the name of an include and returns the text of the file, or null.</param>
    /// <param name="close">The include opened last has been read.</param>
    /// <exception cref="ShaderHostException">The host crashed, reached a limit, or gave no proper answer.</exception>
    /// <exception cref="OperationCanceledException"/>
    public CompilerOutput Run(MessageKind kind, Action<BinaryWriter> request, Func<string, byte[]?> open, Action close, CancellationToken cancel)
    {
        var state = _state = new StrongBox<int>(Running);

        // The end of the host also ends every read and write here.
        using var timer = new Timer(_ => End(Late), null, _limits.Time, Timeout.InfiniteTimeSpan);
        using var registration = cancel.Register(() => End(Canceled));
        Send(kind, request);
        while (true)
        {
            switch (Receive())
            {
                case (MessageKind.Open, string name):
                    var text = open(name);
                    Send(text is null ? MessageKind.IncludeMissing : MessageKind.IncludeText, writer => HostProtocol.WriteBytes(writer, text ?? []));
                    break;
                case (MessageKind.Close, _):
                    close();
                    break;
                case (MessageKind.Done, CompilerOutput output):
                    if (Interlocked.CompareExchange(ref state.Value, Finished, Running) != Running)
                    {
                        throw Failed(null);
                    }

                    return output.Result == CompilerOutput.OutOfMemory ? throw new ShaderHostException(TooMuchMemory, isLasting: true) : output;
            }
        }

        void End(int reason)
        {
            if (Interlocked.CompareExchange(ref state.Value, reason, Running) == Running)
            {
                _job.Kill();
            }
        }
    }

    public void Dispose()
    {
        // Ends the process.
        _job.Dispose();
        try
        {
            _process.StandardInput.BaseStream.Dispose();
        }
        catch (IOException)
        {
            // Of a request that could not be sent whole, the rest is tried once more.
        }

        _process.StandardOutput.BaseStream.Dispose();
        _process.Dispose();
    }

    private string TooMuchMemory => $"変換に使うメモリーが上限（{_limits.Memory / (1 << 20)}MB）に達したため中止しました";

    private void Send(MessageKind kind, Action<BinaryWriter> contents)
    {
        try
        {
            HostProtocol.Write(_process.StandardInput.BaseStream, kind, contents);
        }
        catch (IOException error)
        {
            throw Failed(error);
        }
    }

    private (MessageKind Kind, object? Contents) Receive()
    {
        try
        {
            return HostProtocol.Read(_process.StandardOutput.BaseStream) switch
            {
                (MessageKind.Open, var contents) => (MessageKind.Open, contents.ReadString()),
                (MessageKind.Close, _) => (MessageKind.Close, null),
                (MessageKind.Done, var contents) => (MessageKind.Done, HostProtocol.ReadOutput(contents)),
                null => throw new EndOfStreamException(),
                _ => throw new InvalidDataException(),
            };
        }
        catch (Exception error) when (error is IOException or InvalidDataException or FormatException)
        {
            throw Failed(error);
        }
    }

    /// <summary>Finds out what happened and ends the host.</summary>
    private Exception Failed(Exception? error)
    {
        var state = Interlocked.CompareExchange(ref _state.Value, Finished, Running);
        var hasEnded = state == Running && error is IOException && _process.WaitForExit(TimeToEnd);
        _job.Kill();
        if (state == Canceled)
        {
            return new OperationCanceledException();
        }

        if (state == Late)
        {
            return new ShaderHostException($"変換が{_limits.Time.TotalSeconds:0.#}秒以内に終わらないため中止しました", isLasting: true, error);
        }

        // A compiler that gets no more memory mostly crashes.
        if (_job.PeakMemory > _limits.Memory / 10 * 9)
        {
            return new ShaderHostException(TooMuchMemory, isLasting: true, error);
        }

        return hasEnded
            ? new ShaderHostException($"Microsoftの変換部品が異常終了しました（コード 0x{_process.ExitCode:X8}）", IsCrash(_process.ExitCode), error)
            : new ShaderHostException("シェーダーの変換プログラムから正しい返事がありません", isLasting: false, error);
    }

    /// <summary>A crash leaves the code of an exception, whose two highest bits are set. Whoever ends a process from outside mostly gives it 1 or -1.</summary>
    private static bool IsCrash(int code) => (code & 0xC0000000) == 0xC0000000 && code != -1;
}
