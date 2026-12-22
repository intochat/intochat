using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
internal sealed class WindowsAppContainerAclManager
{
    private readonly ConcurrentDictionary<string, byte> _aclCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger _logger;

    public WindowsAppContainerAclManager(ILogger? logger)
    {
        _logger = logger ?? NullLogger<WindowsAppContainerAclManager>.Instance;
    }

    internal int CachedGrantCount => _aclCache.Count;

    public void GrantProcessAccess(
        ConfinementSpec spec,
        string workDir,
        string tempDir,
        SecurityIdentifier securityId,
        List<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(securityId);
        ArgumentNullException.ThrowIfNull(grantedWorkDirs);

        GrantTrackedFolder(tempDir, securityId, grantedWorkDirs);
        if (!string.Equals(workDir, tempDir, StringComparison.OrdinalIgnoreCase))
        {
            GrantTrackedFolder(workDir, securityId, grantedWorkDirs);
        }

        GrantReadWriteFolders(spec.ReadWritePaths, workDir, tempDir, securityId, grantedWorkDirs);
        GrantReadOnlyFolders(spec, securityId);
    }

    internal void GrantDirectoryAccess(string folder, SecurityIdentifier sid, FileSystemRights rights, bool cacheable)
    {
        var key = $"{sid.Value}|{folder}|{(int)rights}";
        if (cacheable && _aclCache.ContainsKey(key))
        {
            return;
        }

        var dirInfo = new DirectoryInfo(folder);
        var security = dirInfo.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(
            sid,
            rights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        dirInfo.SetAccessControl(security);

        if (cacheable)
        {
            _aclCache.TryAdd(key, 1);
        }
    }

    public void RevokeGrantedAccess(IEnumerable<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs)
    {
        foreach (var (folder, sid) in grantedWorkDirs)
        {
            TryRevokeAccess(folder, sid);
        }
    }

    internal void TryRevokeAccess(string folder, SecurityIdentifier sid)
    {
        try
        {
            if (!System.IO.Directory.Exists(folder))
            {
                return;
            }

            var dirInfo = new DirectoryInfo(folder);
            var security = dirInfo.GetAccessControl();
            security.PurgeAccessRules(sid);
            dirInfo.SetAccessControl(security);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SystemException)
        {
            _logger.LogDebug(ex, "Could not revoke temporary AppContainer ACL on {Folder}.", folder);
        }
    }

    internal static bool IsStandardWindowsPackageReadableFolder(string path)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return (!string.IsNullOrEmpty(windows) && path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(programFiles) && path.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(programFilesX86) && path.StartsWith(programFilesX86, StringComparison.OrdinalIgnoreCase));
    }

    private void GrantTrackedFolder(
        string folder,
        SecurityIdentifier securityId,
        List<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs)
    {
        GrantDirectoryAccess(folder, securityId, FileSystemRights.Modify, cacheable: false);
        grantedWorkDirs.Add((folder, securityId));
    }

    private void GrantReadWriteFolders(
        IReadOnlyList<string> readWritePaths,
        string workDir,
        string tempDir,
        SecurityIdentifier securityId,
        List<(string Folder, SecurityIdentifier Sid)> grantedWorkDirs)
    {
        foreach (var rw in readWritePaths)
        {
            var fullRw = Path.GetFullPath(rw);
            if (System.IO.Directory.Exists(fullRw)
                && !string.Equals(fullRw, workDir, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fullRw, tempDir, StringComparison.OrdinalIgnoreCase))
            {
                GrantTrackedFolder(fullRw, securityId, grantedWorkDirs);
            }
        }
    }

    private void GrantReadOnlyFolders(ConfinementSpec spec, SecurityIdentifier securityId)
    {
        foreach (var ro in spec.ReadOnlyPaths)
        {
            var fullRo = Path.GetFullPath(ro);
            if (System.IO.Directory.Exists(fullRo))
            {
                GrantDirectoryAccess(fullRo, securityId, FileSystemRights.ReadAndExecute, cacheable: true);
            }
        }

        var exeDir = Path.GetDirectoryName(Path.GetFullPath(spec.ExecutablePath));
        if (!string.IsNullOrEmpty(exeDir) && System.IO.Directory.Exists(exeDir) && !IsStandardWindowsPackageReadableFolder(exeDir))
        {
            GrantDirectoryAccess(exeDir, securityId, FileSystemRights.ReadAndExecute, cacheable: true);
        }
    }
}
