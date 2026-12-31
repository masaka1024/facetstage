namespace FacetStage.Edit;

/// <summary>All that saving does to the disk, one by one, so that a test can let each of them fail.</summary>
internal class FileSteps
{
    public virtual FileStream Create(string path) => new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

    public virtual Stream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

    /// <summary>In one step, also over another file.</summary>
    public virtual void Move(string from, string to, bool overwrite) => File.Move(from, to, overwrite);

    /// <summary>Two steps of Windows: the file goes to the backup, and the other one to its place, which takes over its permissions. An older backup is deleted before.</summary>
    public virtual void Replace(string from, string to, string backup) => File.Replace(from, to, backup, ignoreMetadataErrors: true);

    public virtual void Delete(string path) => File.Delete(path);

    /// <summary>Until the new names are on the disk too.</summary>
    public virtual void Settle(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        file.Flush(flushToDisk: true);
    }

    /// <summary>Virus scanners and the like let go of a file soon.</summary>
    public virtual void Pause() => Thread.Sleep(100);
}
