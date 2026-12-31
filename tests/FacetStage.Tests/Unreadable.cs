using System.Security.AccessControl;
using System.Security.Principal;

namespace FacetStage.Tests;

/// <summary>A file that the user of this PC may not read, until this is disposed of.</summary>
internal sealed class Unreadable : IDisposable
{
    private static readonly FileSystemAccessRule Rule = new(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);

    private readonly FileInfo _file;

    public Unreadable(string file)
    {
        _file = new FileInfo(file);
        var access = _file.GetAccessControl();
        access.AddAccessRule(Rule);
        _file.SetAccessControl(access);
    }

    public void Dispose()
    {
        var access = _file.GetAccessControl();
        access.RemoveAccessRule(Rule);
        _file.SetAccessControl(access);
    }
}
