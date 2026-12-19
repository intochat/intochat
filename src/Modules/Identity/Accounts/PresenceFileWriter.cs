using System.Security.AccessControl;
using System.Security.Principal;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal static class PresenceFileWriter
{
    internal static byte[] WriteOrLoadOwnerOnly(string filePath, byte[] generated)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("Presence file path must specify a parent directory.");
        }

        EnsureOwnerOnlyDirectory(directory);
        var tempPath = Path.Combine(directory, $".presence.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            WriteRestrictiveTempFile(tempPath, generated);
            try { File.Move(tempPath, filePath, overwrite: false); return generated; }
            catch (IOException) when (File.Exists(filePath))
            {
                var existing = File.ReadAllBytes(filePath);
                return existing.Length > 0 ? existing : generated;
            }
        }
        finally { if (File.Exists(tempPath)) { File.Delete(tempPath); } }
    }

    private static void WriteRestrictiveTempFile(string tempPath, byte[] generated)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(tempPath, generated);
            ApplyOwnerOnlyFileAcl(tempPath);
            return;
        }

        using var stream = new FileStream(tempPath, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        });
        stream.Write(generated);
        stream.Flush(flushToDisk: true);
    }

    private static void EnsureOwnerOnlyDirectory(string directoryPath)
    {
        System.IO.Directory.CreateDirectory(directoryPath);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(directoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return;
        }

        var currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is null) { return; }
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            currentUser, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(directoryPath).SetAccessControl(security);
    }

    private static void ApplyOwnerOnlyFileAcl(string filePath)
    {
        if (!OperatingSystem.IsWindows()) { return; }
        var currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is null) { return; }
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(currentUser, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(filePath).SetAccessControl(security);
    }
}
