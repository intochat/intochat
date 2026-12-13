using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>Where local state lives: the <see cref="RuntimeOptions.HomeKey"/> value, or <c>~/&lt;DefaultHomeDirectoryName&gt;</c> when unset (P2-D-13).</summary>
public sealed record StateHome
{
    /// <summary>The default folder name under the user folder of <see cref="RuntimeOptions.Default"/>.</summary>
    public const string DefaultDirectoryName = ".digitalbrain";

    /// <summary>Special token indicating volatile RAM-only persistence with zero physical disk writes.</summary>
    public const string AmnesicToken = ":amnesic:";

    /// <summary>Special token indicating in-memory persistence with zero physical disk writes.</summary>
    public const string MemoryToken = ":memory:";

    private StateHome(string path, bool isInMemory = false)
    {
        Path = path;
        IsInMemory = isInMemory;
    }

    /// <summary>The Home folder (or empty string when <see cref="IsInMemory"/> is true).</summary>
    public string Path { get; }

    /// <summary>True when configured with <c>:amnesic:</c> or <c>:memory:</c> so zero directories or files are created on disk.</summary>
    public bool IsInMemory { get; }

    /// <summary><c>&lt;Home&gt;/state</c> (empty when <see cref="IsInMemory"/> is true).</summary>
    public string State => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "state");

    /// <summary><c>&lt;Home&gt;/secrets</c>, owner-only (empty when <see cref="IsInMemory"/> is true).</summary>
    public string Secrets => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "secrets");

    /// <summary><c>&lt;Home&gt;/apps</c> (empty when <see cref="IsInMemory"/> is true).</summary>
    public string Apps => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "apps");

    /// <summary><c>&lt;Home&gt;/logs</c> (empty when <see cref="IsInMemory"/> is true).</summary>
    public string Logs => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "logs");

    /// <summary><c>&lt;Home&gt;/settings.json</c> (empty when <see cref="IsInMemory"/> is true).</summary>
    public string SettingsFile => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "settings.json");

    /// <summary>True when <paramref name="configured"/> denotes volatile RAM-only state (<c>:amnesic:</c> or <c>:memory:</c>).</summary>
    public static bool IsVolatileToken(string? configured)
        => string.Equals(configured?.Trim(), AmnesicToken, StringComparison.OrdinalIgnoreCase)
            || string.Equals(configured?.Trim(), MemoryToken, StringComparison.OrdinalIgnoreCase);

    /// <summary>Resolves Home; a leading <c>~</c> expands to the user folder, and <c>:amnesic:</c> / <c>:memory:</c> resolve to an in-memory instance.</summary>
    /// <param name="configuration">The configuration holding the home key.</param>
    /// <param name="options">Names the home key and the default folder; null means <see cref="RuntimeOptions.Default"/>.</param>
    /// <exception cref="InvalidOperationException">The value is relative or names an existing file. Names the key only.</exception>
    public static StateHome Resolve(IConfiguration? configuration, RuntimeOptions? options = null)
    {
        options ??= RuntimeOptions.Default;
        var configured = configuration?[options.HomeKey];
        if (string.IsNullOrWhiteSpace(configured)) { return Default(options); }
        configured = configured.Trim();
        if (IsVolatileToken(configured))
        {
            return new StateHome(string.Empty, isInMemory: true);
        }
        if (configured == "~" || configured.StartsWith("~/", StringComparison.Ordinal) || configured.StartsWith("~\\", StringComparison.Ordinal))
        {
            configured = System.IO.Path.Combine(UserFolder(), configured.Length > 2 ? configured[2..] : string.Empty);
        }
        if (!System.IO.Path.IsPathFullyQualified(configured))
        {
            throw new InvalidOperationException($"{options.HomeKey} must be an absolute path.");
        }
        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(configured));
        if (File.Exists(full))
        {
            throw new InvalidOperationException($"{options.HomeKey} names a file; it must be a folder.");
        }
        return new StateHome(full);
    }

    /// <summary><c>~/.digitalbrain</c>, the default of <see cref="RuntimeOptions.Default"/>.</summary>
    public static StateHome Default() => Default(RuntimeOptions.Default);

    /// <summary>The user folder plus <see cref="RuntimeOptions.DefaultHomeDirectoryName"/>.</summary>
    public static StateHome Default(RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(System.IO.Path.Combine(UserFolder(), options.DefaultHomeDirectoryName));
    }

    /// <summary>Creates state, secrets, apps and logs unless <see cref="IsInMemory"/> is true; secrets is readable only by the current user.</summary>
    public StateHome EnsureCreated()
    {
        if (IsInMemory)
        {
            return this;
        }
        Directory.CreateDirectory(State);
        Directory.CreateDirectory(Apps);
        Directory.CreateDirectory(Logs);
        if (OperatingSystem.IsWindows())
        {
            var info = Directory.CreateDirectory(Secrets);
            try
            {
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                info.SetAccessControl(security);
            }
            catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or UnauthorizedAccessException)
            {
                // Removable exFAT / FAT32 filesystems do not support NTFS discretionary ACLs; custody seals secrets cryptographically at rest.
            }
        }
        else
        {
            const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(Secrets, owner);
            File.SetUnixFileMode(Secrets, owner);
        }
        return this;
    }

    private static string UserFolder() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
