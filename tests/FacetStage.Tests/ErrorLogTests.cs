using System.Text;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>error.log, always in a folder of the test. What the window says about it is also in <see cref="PlayerFormTests"/>.</summary>
public sealed class ErrorLogTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ErrorLog _log;

    public ErrorLogTests() => _log = ErrorLog.Beside(Path.Combine(_folder.Path, "新しい", "settings.json"));

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Errors_AreAdded_WithTime_Text_AndStack()
    {
        Assert.Equal(Path.Combine(_folder.Path, "新しい", "error.log"), _log.File);
        var before = DateTime.Now.AddSeconds(-1);
        Assert.True(_log.Write(Thrown("一つ目")));
        Assert.True(_log.Write(Thrown("二つ目")));
        var text = File.ReadAllText(_log.File);
        Assert.InRange(DateTime.ParseExact(text[..19], "yyyy-MM-dd HH:mm:ss", null), before, DateTime.Now);
        Assert.Contains("InvalidOperationException: 一つ目", text);
        Assert.Contains(nameof(Thrown), text);
        Assert.True(text.IndexOf("二つ目", StringComparison.Ordinal) > text.IndexOf("一つ目", StringComparison.Ordinal));
    }

    [Fact]
    public void AboveOneMegabyte_ItBeginsAnew()
    {
        Assert.True(_log.Write(Thrown("古い")));
        File.AppendAllText(_log.File, new string('x', (1 << 20) - 1000 - (int)new FileInfo(_log.File).Length));
        Assert.True(_log.Write(new InvalidOperationException("短い")));
        Assert.Contains("古い", File.ReadAllText(_log.File));
        Assert.True(_log.Write(new InvalidOperationException(new string('長', 400))));
        var text = File.ReadAllText(_log.File);
        Assert.DoesNotContain("古い", text);
        Assert.Contains("長長", text);

        // Not even one endless text makes it large.
        Assert.True(_log.Write(new InvalidOperationException(new string('長', 3 << 20))));
        Assert.InRange(new FileInfo(_log.File).Length, 1, 1 << 20);
    }

    /// <summary>The window then says nothing about a file, and the error itself is not hidden by another one.</summary>
    [Fact]
    public void FileThatCannotBeWritten_IsNoError()
    {
        var error = Thrown("x");
        Directory.CreateDirectory(_log.File);
        Assert.False(_log.Write(error));
        Assert.Equal("このプログラムの中で、思わぬ問題が起きました。", ErrorText.InWindow(error, _log));

        var readOnly = ErrorLog.Beside(Path.Combine(_folder.Path, "settings.json"));
        File.WriteAllText(readOnly.File, "");
        using (File.Open(readOnly.File, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(readOnly.Write(error));
        }

        Assert.False(ErrorLog.Beside(Path.Combine(_folder.Path, "a\0b", "settings.json")).Write(error));
        Assert.False(_log.Write(new Broken()));
    }

    /// <summary>Another window may be writing at that moment.</summary>
    [Fact]
    public void FileInUseForAMoment_IsWrittenAllTheSame()
    {
        Assert.True(_log.Write(Thrown("a")));
        using var held = File.Open(_log.File, FileMode.Open, FileAccess.Read, FileShare.None);
        var pauses = 0;
        var log = new ErrorLog(_log.File, _ =>
        {
            if (++pauses == 3)
            {
                held.Dispose();
            }
        });
        Assert.True(log.Write(Thrown("zweiter")));
        Assert.Equal(3, pauses);
        Assert.Contains("zweiter", File.ReadAllText(_log.File));
    }

    /// <summary>The window has said it already when the same error ends the program.</summary>
    [Fact]
    public void SameError_IsWrittenOnce_AndNotSaidAgain()
    {
        var error = Thrown("einmal");
        Assert.Contains(_log.File, ErrorText.InWindow(error, _log));
        Assert.Contains(_log.File, ErrorText.InWindow(error, _log));
        _log.WriteLast(error);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(_log.File), "einmal"));
        Assert.Null(_log.TakeUnsaid());
    }

    [Fact]
    public void ErrorThatEndedTheProgram_IsSaidOnce()
    {
        Assert.Null(_log.TakeUnsaid());
        _log.WriteLast(Thrown("x"));
        var next = new ErrorLog(_log.File);
        Assert.Equal($"前回は、思わぬ問題が起きて終了しました。詳しい内容は「{_log.File}」にあります。", next.TakeUnsaid()?.ToString());
        Assert.Null(next.TakeUnsaid());
        Assert.Equal(_log.File, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_log.File)!)));
    }

    /// <summary>What FacetStage.exe does without a window; in place of the box the test gets its text.</summary>
    [Fact]
    public void ErrorWithoutAWindow_IsSaidInABox()
    {
        var said = new List<string>();
        string[] args = ["--settings", Path.Combine(_folder.Path, "新しい", "settings.json")];
        Assert.Equal(1, WindowProgram.Run(args, said.Add, (_, _) => throw Thrown("Sequence contains no elements")));
        Assert.Equal($"このプログラムの中で、思わぬ問題が起きました。詳しい内容は「{_log.File}」にあります。{Environment.NewLine}FacetStageを終了します。", Assert.Single(said));
        Assert.Contains("Sequence contains no elements", File.ReadAllText(_log.File));

        said.Clear();
        Assert.Equal(1, WindowProgram.Run(args, said.Add, (_, _) => throw new FacetStage.Render.GpuException("DirectX 12で使えるグラフィックボードがありません。")));
        Assert.StartsWith("DirectX 12で使えるグラフィックボードがありません。", Assert.Single(said));

        // The window has said these.
        said.Clear();
        Assert.Equal(1, WindowProgram.Run(args, said.Add, (_, _) => Thrown("x")));
        Assert.Equal(0, WindowProgram.Run(args, said.Add, (_, _) => null));
        var notice = "";
        Assert.Equal(0, WindowProgram.Run(["a.txt"], said.Add, (_, text) =>
        {
            notice = text;
            return null;
        }));
        Assert.Equal("起動のときの指定が違います。PMMを指定してください: a.txt", notice);

        // The settings that were named count all the same, when they can be such.
        foreach (var (settings, expected) in new[] { (args[1], args[1]), ("a.txt", null) })
        {
            // Looked at outside: an error in there would be written into a log.
            PlayCommand.Options? got = null;
            Assert.Equal(0, WindowProgram.Run(["a.txt", args[0], settings], said.Add, (options, _) =>
            {
                got = options;
                return null;
            }));
            Assert.Equal(new PlayCommand.Options(null, null, expected), got);
        }

        Assert.Empty(said);
    }

    /// <summary>Only what the window cannot explain is written down.</summary>
    [Fact]
    public void Window_SaysWhereTheDetailsAre()
    {
        Assert.Equal("PMMを読めません。", ErrorText.InWindow(new FormatException("PMMを読めません。"), _log));
        Assert.Contains("メモリー", ErrorText.InWindow(new OutOfMemoryException(), _log));
        Assert.False(File.Exists(_log.File));
        Assert.Equal($"このプログラムの中で、思わぬ問題が起きました。詳しい内容は「{_log.File}」にあります。", ErrorText.InWindow(Thrown("Sequence contains no elements"), _log));
        Assert.Contains("Sequence contains no elements", File.ReadAllText(_log.File, Encoding.UTF8));
    }

    [Fact]
    public void UsualFile_IsBesideTheSettings() =>
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FacetStage", "error.log"), ErrorLog.Beside(PlayerSettings.UsualFile).File);

    private static Exception Thrown(string text)
    {
        try
        {
            throw new InvalidOperationException(text);
        }
        catch (InvalidOperationException error)
        {
            return error;
        }
    }

    private sealed class Broken : Exception
    {
        public override string ToString() => throw new InvalidOperationException("no text");
    }
}
