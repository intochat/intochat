using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Runtime.Orleans;

public sealed record StateHome
{
    public const string DefaultDirectoryName = ".digitalbrain";
    public const string AmnesicToken = ":amnesic:";
    public const string MemoryToken = ":memory:";

    private StateHome(string path, bool isInMemory = false)
    {
        Path = path;
        IsInMemory = isInMemory;
    }

    public string Path { get; }
    public bool IsInMemory { get; }
    public string State => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "state");
    public string Secrets => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "secrets");
    public string Apps => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "apps");
    public string Logs => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "logs");
    public string SettingsFile => IsInMemory ? string.Empty : System.IO.Path.Combine(Path, "settings.json");

    public static bool IsVolatileToken(string? configured)
        => string.Equals(configured?.Trim(), AmnesicToken, StringComparison.OrdinalIgnoreCase)
            || string.Equals(configured?.Trim(), MemoryToken, StringComparison.OrdinalIgnoreCase);

    public static StateHome Resolve(IConfiguration? configuration, RuntimeOptions? options = null)
    {
        options ??= RuntimeOptions.Default;
        var configured = configuration?[options.HomeKey];
        if (string.IsNullOrWhiteSpace(configured)) { return Default(options); }
        configured = configured.Trim();
        if (IsVolatileToken(configured)) { return new StateHome(string.Empty, isInMemory: true); }
        if (configured == "~" || configured.StartsWith("~/", StringComparison.Ordinal) || configured.StartsWith("~\\", StringComparison.Ordinal))
        {
            configured = System.IO.Path.Combine(UserFolder(), configured.Length > 2 ? configured[2..] : string.Empty);
        }
        if (!System.IO.Path.IsPathFullyQualified(configured))
        {
            throw new InvalidOperationException($"{options.HomeKey} must be an absolute path.");
        }
        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(configured));
        if (File.Exists(full)) { throw new InvalidOperationException($"{options.HomeKey} names a file; it must be a folder."); }
        return new StateHome(full);
    }

    public static StateHome Default() => Default(RuntimeOptions.Default);

    public static StateHome Default(RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(System.IO.Path.Combine(UserFolder(), options.DefaultHomeDirectoryName));
    }

    public StateHome EnsureCreated()
    {
        if (IsInMemory) { return this; }
        _ = Directory.CreateDirectory(State);
        _ = Directory.CreateDirectory(Apps);
        _ = Directory.CreateDirectory(Logs);
        EnsureSecretsDirectory();
        return this;
    }

    private void EnsureSecretsDirectory()
    {
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            _ = Directory.CreateDirectory(Secrets, owner);
            File.SetUnixFileMode(Secrets, owner);
            return;
        }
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
            _ = ex;
        }
    }

    private static string UserFolder() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
