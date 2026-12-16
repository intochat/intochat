using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

public enum PinVaultReceiverTransportKind
{
    UnixDomainSocket = 0,
    WindowsNamedPipe = 1,
}

public sealed record PinVaultReceiverEndpointSpec(
    PinVaultReceiverTransportKind Kind,
    string Address);

/// <summary>
/// Resolves the confined local-owner IPC endpoint for <c>intochat-pin-receiver</c>.
/// Never uses <c>Path.GetTempPath()</c> or world-writable <c>/tmp</c> (<c>DB0052</c>).
/// </summary>
public static class PinVaultReceiverEndpoint
{
    public const string SocketPathConfigKey = "IntoChatOS:Secrets:PinVault:ReceiverSocketPath";
    public const string SocketPathEnvironmentVariable = "INTOCHAT_PIN_RECEIVER_SOCKET";
    public const string PipeNameConfigKey = "IntoChatOS:Secrets:PinVault:ReceiverPipeName";

    public static PinVaultReceiverEndpointSpec Resolve(IConfiguration? configuration = null, SovereignHome? home = null)
    {
        var explicitPipe = configuration?[PipeNameConfigKey]?.Trim();
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(explicitPipe))
        {
            return new PinVaultReceiverEndpointSpec(PinVaultReceiverTransportKind.WindowsNamedPipe, explicitPipe);
        }

        var explicitSocket = configuration?[SocketPathConfigKey]?.Trim();
        if (string.IsNullOrWhiteSpace(explicitSocket))
        {
            explicitSocket = Environment.GetEnvironmentVariable(SocketPathEnvironmentVariable)?.Trim();
        }

        if (!string.IsNullOrWhiteSpace(explicitSocket))
        {
            return new PinVaultReceiverEndpointSpec(
                PinVaultReceiverTransportKind.UnixDomainSocket,
                Path.GetFullPath(explicitSocket));
        }

        if (OperatingSystem.IsWindows())
        {
            return new PinVaultReceiverEndpointSpec(
                PinVaultReceiverTransportKind.WindowsNamedPipe,
                DefaultWindowsPipeName(home));
        }

        return new PinVaultReceiverEndpointSpec(
            PinVaultReceiverTransportKind.UnixDomainSocket,
            ResolveUnixSocketPath(configuration, home));
    }

    private static string ResolveUnixSocketPath(IConfiguration? configuration, SovereignHome? home)
    {
        var xdgRuntime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR")?.Trim();
        if (!string.IsNullOrWhiteSpace(xdgRuntime) && Path.IsPathFullyQualified(xdgRuntime))
        {
            return Path.Combine(Path.GetFullPath(xdgRuntime), "intochat", "pin-receiver.sock");
        }

        var resolvedHome = home ?? (configuration is not null ? SovereignHome.Resolve(configuration) : null);
        if (resolvedHome is not null && !resolvedHome.IsInMemory && !string.IsNullOrWhiteSpace(resolvedHome.RootPath))
        {
            return Path.Combine(resolvedHome.RootPath, "run", "pin-receiver.sock");
        }

        if (Directory.Exists("/run/intochat"))
        {
            return "/run/intochat/pin-receiver.sock";
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "intochat", "run", "pin-receiver.sock");
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userProfile, ".local", "share", "intochat", "run", "pin-receiver.sock");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string DefaultWindowsPipeName(SovereignHome? home)
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        var scope = home is { IsInMemory: false, RootPath.Length: > 0 } ? home.RootPath : "default";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{sid}|{scope}")))[..16];
        return $"intochat-pin-receiver-{hash}";
    }
}
