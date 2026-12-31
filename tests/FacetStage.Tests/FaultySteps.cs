using System.Security.Cryptography;
using FacetStage.Edit;

namespace FacetStage.Tests;

/// <summary>The program or the PC stops here. No code that tidies up knows it.</summary>
internal sealed class StoppedException : Exception;

/// <summary>A disk on which one step goes wrong. Everything else really happens.</summary>
internal sealed class FaultySteps : FileSteps
{
    /// <summary>What was asked for, such as "replace"; the second half of a replacement is "replaced".</summary>
    public List<string> Done { get; } = [];

    /// <summary>Gets the number of the step and its name, just before it. What it throws is what the step throws.</summary>
    public Action<int, string>? Before { get; set; }

    /// <summary>So many bytes in all fit on the disk.</summary>
    public long Room { get; set; } = long.MaxValue;

    /// <summary>Whether the last step failed because it was told to.</summary>
    private bool _isTold;

    /// <summary>This byte of each new file is another than was asked for.</summary>
    public int? Damaged { get; set; }

    /// <summary>From the step with this number on nothing happens any more.</summary>
    public static FaultySteps StopAt(int step) => new() { Before = (number, _) => { if (number >= step) { throw new StoppedException(); } } };

    /// <summary>Each step with this name fails.</summary>
    public static FaultySteps FailAt(string step, Exception error) => new() { Before = (_, name) => { if (name == step) { throw error; } } };

    /// <summary>What .NET throws for a number of Windows.</summary>
    public static IOException Error(int code) => new("In English.", unchecked((int)0x80070000) | code);

    public override FileStream Create(string path)
    {
        Step("create");
        return new Output(this, path);
    }

    public override Stream Open(string path)
    {
        Step("open");
        return base.Open(path);
    }

    public override void Move(string from, string to, bool overwrite)
    {
        Step("move");
        base.Move(from, to, overwrite);
    }

    /// <summary>Windows can stop between its two renamings; the file to be replaced has the name of the backup then.</summary>
    public override void Replace(string from, string to, string backup)
    {
        Step("replace");
        if (Before is null)
        {
            base.Replace(from, to, backup);
            return;
        }

        // The same as in Windows, which has no test for itself.
        File.Delete(backup);
        Step("replace: older backup deleted");
        File.Move(to, backup);
        Step("replaced");
        File.Move(from, to);
    }

    public override void Delete(string path)
    {
        Step("delete");
        base.Delete(path);
    }

    public override void Settle(string path)
    {
        Step("settle");
        base.Settle(path);
    }

    /// <summary>What is only played needs no time to pass. But a virus scanner of this PC can be real, and holds the file.</summary>
    public override void Pause()
    {
        if (!_isTold)
        {
            base.Pause();
        }
    }

    private void Step(string name)
    {
        Done.Add(name);
        _isTold = true;
        Before?.Invoke(Done.Count, name);
        _isTold = false;
    }

    private sealed class Output(FaultySteps disk, string path) : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
    {
        // A class derived from FileStream gets here from the other way of writing too.
        public override void Write(byte[] buffer, int offset, int count)
        {
            disk.Step("write");
            var bytes = buffer.AsSpan(offset, count).ToArray();
            if (disk.Damaged is { } at && at < bytes.Length)
            {
                bytes[at] ^= 1;
            }

            var fitting = (int)Math.Min(bytes.Length, disk.Room);
            base.Write(bytes, 0, fitting);
            disk.Room -= fitting;
            if (fitting < bytes.Length)
            {
                throw Error(112);
            }
        }

        public override void Flush(bool flushToDisk)
        {
            if (flushToDisk)
            {
                disk.Step("flush");
            }

            base.Flush(flushToDisk);
        }
    }
}

/// <summary>What stands in a folder, to see that nothing has changed.</summary>
internal static class FolderState
{
    public static string[] Of(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => $"{Path.GetRelativePath(folder, f)} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}")];

    public static string[] Names(string folder) => [.. Directory.EnumerateFileSystemEntries(folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
}
