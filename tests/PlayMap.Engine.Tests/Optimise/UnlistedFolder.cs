using System.Security.AccessControl;
using System.Security.Principal;
using PlayMap.Engine.Tests.Host;

namespace PlayMap.Engine.Tests.Optimise;

/// <summary>A folder that is there and that nobody may list, until this is disposed: a share whose rights have gone.</summary>
internal sealed class UnlistedFolder : IDisposable
{
    private readonly DirectoryInfo _folder;

    public UnlistedFolder(string folder)
    {
        _folder = new DirectoryInfo(folder);
        Change(listed: false);
    }

    public void Dispose() => Change(listed: true);

    private void Change(bool listed)
    {
        if (!OperatingSystem.IsWindows())
        {
            _folder.UnixFileMode = listed ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.None;
            return;
        }
        var rights = _folder.GetAccessControl();
        var refused = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.ListDirectory, AccessControlType.Deny);
        if (listed)
            rights.RemoveAccessRule(refused);
        else
            rights.AddAccessRule(refused);
        _folder.SetAccessControl(rights);
    }
}

/// <summary>A test that needs a folder nobody may list: root may list every folder there is, so on Linux it runs as anybody else.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class UnlistedFolderFactAttribute : FactAttribute
{
    public UnlistedFolderFactAttribute()
    {
        Skip = new FfmpegFactAttribute().Skip;
        if (Skip is null && ListsWhatItMayNot())
            Skip = "this process lists every folder (root): the CI job runs it as another user, setpriv --bounding-set=-dac_override,-dac_read_search does here";
    }

    private static bool ListsWhatItMayNot()
    {
        var folder = Directory.CreateTempSubdirectory("playmap-unlisted-");
        try
        {
            using var unlisted = new UnlistedFolder(folder.FullName);
            folder.GetFiles();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            folder.Delete();
        }
    }
}
