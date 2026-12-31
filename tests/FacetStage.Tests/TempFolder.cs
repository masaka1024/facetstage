using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FacetStage.Tests;

/// <summary>
/// A folder of a test, with the number of this program in its name. When the program is stopped in the middle, nothing more is done in it, so the folder stays; the next program with
/// tests sees by the number that it is nobody's, and deletes it.
/// </summary>
internal sealed partial class TempFolder : IDisposable
{
    static TempFolder() => ClearAfterOthers(System.IO.Path.GetTempPath());

    /// <param name="kind">Only for whoever looks at the folders.</param>
    public TempFolder(string kind = "読込") => Path = Directory.CreateTempSubdirectory($"facetstage-{kind}-{Environment.ProcessId}-").FullName;

    public string Path { get; }

    /// <summary>One for all tests of this program, until it ends.</summary>
    public static string UntilTheEnd(string kind)
    {
        var folder = new TempFolder(kind);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => folder.Dispose();
        return folder.Path;
    }

    /// <summary>Deletes the folders of programs that are gone. Those without a number are left alone.</summary>
    /// <param name="where">Where the folders are.</param>
    internal static void ClearAfterOthers(string where)
    {
        foreach (var folder in Directory.GetDirectories(where, "facetstage-*"))
        {
            if (OfAProgram().Match(System.IO.Path.GetFileName(folder)) is { Success: true } match && int.TryParse(match.Groups[1].ValueSpan, out var program) && !IsThere(program))
            {
                try
                {
                    Delete(folder);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // In use, or another program with tests is deleting it. The next one will see.
                }
            }
        }
    }

    /// <summary>With the files that a test has made read-only, which Windows does not delete.</summary>
    private static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // Not behind links: what is there belongs to somebody else.
            var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.GetFiles(folder, "*", all))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Another program can have got the number since; then the folder waits for a later time.</summary>
    private static bool IsThere(int program)
    {
        try
        {
            using var process = Process.GetProcessById(program);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Only names that <see cref="Directory.CreateTempSubdirectory"/> makes, so that a folder which somebody has made stays whatever it is called.</summary>
    [GeneratedRegex(@"^facetstage-[^-]+-([0-9]+)-[a-z0-5]{8}\.[a-z0-5]{3}\z")]
    private static partial Regex OfAProgram();

    public string Write(string name, byte[] bytes)
    {
        var path = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        // Windows can hold the files of a program for a moment longer than the program lasts.
        for (var i = 0; ; i++)
        {
            try
            {
                Delete(Path);
                return;
            }
            catch (Exception error) when (i < 20 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}
