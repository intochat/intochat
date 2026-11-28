// os-only: Instance-scoped AppContainer/LPAC NTFS directory ACL grant cache and deterministic revocation.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Execution;

/// <summary>
/// Manages temporary read-write NTFS ACL grants and instance-cached read-execute grants for AppContainer / LPAC
/// child processes, revoking temporary grants deterministically after Job Object drain (Paper 19 invariant).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsAppContainerAclManager
{
    // Instance-scoped cache (never static, respecting StaticCacheFacts) to skip redundant ReadAndExecute grants.
    private readonly ConcurrentDictionary<string, byte> _aclCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger? _logger;

    public WindowsAppContainerAclManager(ILogger? logger)
    {
        _logger = logger;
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

        GrantDirectoryAccess(tempDir, securityId, FileSystemRights.Modify, cacheable: false);
        grantedWorkDirs.Add((tempDir, securityId));

        if (!string.Equals(workDir, tempDir, StringComparison.OrdinalIgnoreCase))
        {
            GrantDirectoryAccess(workDir, securityId, FileSystemRights.Modify, cacheable: false);
            grantedWorkDirs.Add((workDir, securityId));
        }

        foreach (var rw in spec.ReadWritePaths)
        {
            var fullRw = Path.GetFullPath(rw);
            if (Directory.Exists(fullRw)
                && !string.Equals(fullRw, workDir, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fullRw, tempDir, StringComparison.OrdinalIgnoreCase))
            {
                GrantDirectoryAccess(fullRw, securityId, FileSystemRights.Modify, cacheable: false);
                grantedWorkDirs.Add((fullRw, securityId));
            }
        }

        foreach (var ro in spec.ReadOnlyPaths)
        {
            var fullRo = Path.GetFullPath(ro);
            if (Directory.Exists(fullRo))
            {
                GrantDirectoryAccess(fullRo, securityId, FileSystemRights.ReadAndExecute, cacheable: true);
            }
        }

        var exeDir = Path.GetDirectoryName(Path.GetFullPath(spec.ExecutablePath));
        if (!string.IsNullOrEmpty(exeDir) && Directory.Exists(exeDir) && !IsStandardWindowsPackageReadableFolder(exeDir))
        {
            GrantDirectoryAccess(exeDir, securityId, FileSystemRights.ReadAndExecute, cacheable: true);
        }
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
            if (!Directory.Exists(folder))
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
            if (_logger is not null)
            {
                _logger.LogDebug(ex, "Could not revoke temporary AppContainer ACL on {Folder}.", folder);
            }
            else
            {
                Trace.TraceWarning("Could not revoke temporary AppContainer ACL on '{0}': {1}", folder, ex.Message);
            }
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
}
