using System.Buffers.Text;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Support;

/// <summary>
/// Isolated temporary IntoChat OS home directory with owner-only key custody and cleanup.
/// Never touches the user's profile home directory.
/// </summary>
public sealed class TestHome : IDisposable
{
    public string Path { get; }

    public string RunDirectory => System.IO.Path.Combine(Path, "run");

    public string PresenceFilePath => System.IO.Path.Combine(RunDirectory, "presence");

    public string SecretsDirectory => System.IO.Path.Combine(Path, "secrets");

    public string MasterKeyPath => System.IO.Path.Combine(SecretsDirectory, "master.key");

    public string KernelConfigFilePath => System.IO.Path.Combine(RunDirectory, "kernel.config.json");

    public string StateDirectory => System.IO.Path.Combine(Path, "state");

    public TestHome(string prefix = "intochat-os-test-")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    // The kernel's own key file (MachineKeyFile), so a test home opens exactly as a launcher-made home does.
    public string LoadOrCreateSealedMasterKey()
        => MachineKeyFile.LoadOrMint(MasterKeyPath, StateDirectory, MachineKeyProtectors.ForCurrentPlatform(), () =>
        {
            Directory.CreateDirectory(SecretsDirectory);
            RestrictDirectoryToCurrentUser(SecretsDirectory);
        });

    public string ReadSealedMasterKey()
        => MachineKeyFile.Read(MasterKeyPath, MachineKeyProtectors.ForCurrentPlatform())
            ?? throw new FileNotFoundException($"Expected sealed master key at '{MasterKeyPath}'.", MasterKeyPath);

    // The solution file that marks the repository root.
    public const string SolutionFile = "Intochat.OS.slnx";

    // The Flutter package: the repository's ui/ folder, which belongs to no solution project.
    public static string UiRoot => System.IO.Path.Combine(RepoRoot(), "ui");

    public static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, SolutionFile)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root containing " + SolutionFile + " was not found.");
    }

    public static async Task<string> ReadPresenceTokenAsync(string presenceFilePath, CancellationToken ct, TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presenceFilePath);
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(30);
        var deadline = DateTimeOffset.UtcNow.Add(effectiveTimeout);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(presenceFilePath))
            {
                var bytes = await File.ReadAllBytesAsync(presenceFilePath, ct).ConfigureAwait(false);
                if (bytes.Length >= PresenceProof.SecretByteCount)
                {
                    var isPrintableAscii = bytes.All(static b => b is (byte)'\r' or (byte)'\n' or (byte)'\t' || b is >= 0x21 and <= 0x7E);
                    return isPrintableAscii
                        ? Encoding.UTF8.GetString(bytes).Trim()
                        : Base64Url.EncodeToString(bytes);
                }
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException($"Kernel did not mint presence proof at '{presenceFilePath}' within {effectiveTimeout.TotalSeconds:0}s.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), ct).ConfigureAwait(false);
        }
    }

    public static void RestrictDirectoryToCurrentUser(string directoryPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            var ownerSid = identity.User;
            if (ownerSid is null)
            {
                return;
            }

            var directoryInfo = new DirectoryInfo(directoryPath);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(
                ownerSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            directoryInfo.SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(directoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public static void RestrictFileToCurrentUser(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            var ownerSid = identity.User;
            if (ownerSid is null)
            {
                return;
            }

            var fileInfo = new FileInfo(filePath);
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(
                ownerSid,
                FileSystemRights.FullControl,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow));
            fileInfo.SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    public void Dispose()
    {
        DeleteDirectoryIfPresent(Path);
    }

    public static void DeleteDirectoryIfPresent(string path)
        => DigitalBrain.Testing.TempDirectory.DeleteIfPresent(path);
}
