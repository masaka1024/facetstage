using System.Text;
using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>
/// error.log: the details of errors that nobody expects, for whoever looks for their cause. It holds the time and what .NET says about the error, and stays on this PC. Nothing about
/// it can stop the program.
/// </summary>
/// <param name="pause">For tests: waits for so many milliseconds.</param>
internal sealed class ErrorLog(string file, Action<int>? pause = null)
{
    /// <summary>Bytes; a larger file is begun anew. One error alone never gets near it.</summary>
    private const int Largest = 1 << 20, LargestError = 100_000;

    /// <summary>Another window can be writing. The pause is in milliseconds.</summary>
    private const int Tries = 5, Pause = 50;

    /// <summary>The window and its drawing thread can write at the same time.</summary>
    private static readonly object Gate = new();

    private Exception? _last;

    public string File => file;

    /// <summary>An empty file that is there as long as the user does not know of the last error.</summary>
    private string Unsaid => file + ".unsaid";

    /// <summary>In the folder of the settings, so that tests, which have settings of their own, never write into that of the user.</summary>
    public static ErrorLog Beside(string settings) => new(Path.Combine(Path.GetDirectoryName(settings) ?? "", "error.log"));

    /// <summary>For an error that ends the program at once, so that only the next start can say it; nothing is done when the window has said it.</summary>
    public void WriteLast(Exception error)
    {
        if (error == _last)
        {
            return;
        }

        Write(error);
        try
        {
            System.IO.File.WriteAllText(Unsaid, "");
        }
        catch (Exception)
        {
        }
    }

    /// <returns>That the program was ended by an error the last time, for the user; null when it was not, or when that was said before.</returns>
    public Wording? TakeUnsaid()
    {
        try
        {
            if (!System.IO.File.Exists(Unsaid))
            {
                return null;
            }

            System.IO.File.Delete(Unsaid);
            var hasMore = System.IO.File.Exists(file);
            return Wording.Of(() => Texts.Joined(Texts.UnexpectedLastTime, hasMore ? Texts.MoreInLog(file) : ""));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <returns>Whether it is written down.</returns>
    public bool Write(Exception error)
    {
        // One that goes on its way after the window has said it is not written twice.
        if (error == _last)
        {
            return true;
        }

        try
        {
            var details = error.ToString();
            details = details.Length > LargestError ? details[..LargestError] + "…" : details;
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{details}{Environment.NewLine}{Environment.NewLine}";
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var info = new FileInfo(file);
                Try(() =>
                {
                    if (info.Exists && info.Length + Encoding.UTF8.GetByteCount(text) > Largest)
                    {
                        System.IO.File.WriteAllText(file, text);
                    }
                    else
                    {
                        System.IO.File.AppendAllText(file, text);
                    }
                });
            }

            _last = error;

            return true;
        }
        catch (Exception)
        {
            // Whatever it is: the first error is the one to be told.
            return false;
        }
    }

    private void Try(Action write)
    {
        for (var left = Tries - 1; ; left--)
        {
            try
            {
                write();
                return;
            }
            catch (IOException) when (left > 0)
            {
                (pause ?? Thread.Sleep)(Pause);
            }
        }
    }
}
