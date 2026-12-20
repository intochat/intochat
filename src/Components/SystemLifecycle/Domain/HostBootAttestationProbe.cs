using System.Reflection;
using IntoChat.OS.Contracts.Platform;
using IntoChat.OS.Host.Boot;

namespace IntoChat.SystemLifecycle.Domain;

public sealed record HostBootPosture(
    string CurrentVersion,
    SovereignBootMode BootMode,
    OsSlot ActiveSlot,
    string ActiveDmVerityRootHash,
    bool SecureBootActive,
    bool Tpm2Sealed);

public static class HostBootAttestationProbe
{
    public static HostBootPosture ProbeCurrentHost()
    {
        var version = ResolveAssemblySemVer();
        var cmdline = OperatingSystem.IsLinux() && File.Exists("/proc/cmdline")
            ? File.ReadAllText("/proc/cmdline")
            : string.Empty;

        var mode = ParseBootModeFromCmdline(cmdline);
        var slot = ParseSlotFromCmdline(cmdline);
        var verityHash = ParseVerityRootFromCmdline(cmdline);
        var secureBoot = ProbeEfiSecureBootState();
        var tpm2Sealed = OperatingSystem.IsLinux() && File.Exists("/dev/tpmrm0") && !string.IsNullOrEmpty(verityHash);

        return new HostBootPosture(
            version,
            mode,
            slot,
            verityHash,
            secureBoot,
            tpm2Sealed);
    }

    public static SovereignBootMode ParseBootModeFromCmdline(string cmdline)
    {
        if (string.IsNullOrWhiteSpace(cmdline))
        {
            return SovereignBootMode.DesktopHost;
        }

        foreach (var token in cmdline.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("intochat.mode=", StringComparison.OrdinalIgnoreCase)
                && SovereignBootModes.TryParse(token.AsSpan("intochat.mode=".Length), out var parsed))
            {
                return parsed;
            }
        }

        return SovereignBootMode.DesktopHost;
    }

    public static OsSlot ParseSlotFromCmdline(string cmdline)
    {
        if (string.IsNullOrWhiteSpace(cmdline))
        {
            return OsSlot.SlotA;
        }

        foreach (var token in cmdline.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("intochat.slot=", StringComparison.OrdinalIgnoreCase))
            {
                var raw = token["intochat.slot=".Length..];
                return raw.Equals("b", StringComparison.OrdinalIgnoreCase) ? OsSlot.SlotB : OsSlot.SlotA;
            }
        }

        return OsSlot.SlotA;
    }

    public static string ParseVerityRootFromCmdline(string cmdline)
    {
        if (string.IsNullOrWhiteSpace(cmdline))
        {
            return string.Empty;
        }

        foreach (var token in cmdline.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var prefix in new[] { "intochat.verity_roothash=", "roothash=" })
            {
                if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var candidate = token[prefix.Length..];
                    if (Sha256Digest.IsValidHex64(candidate))
                    {
                        return candidate.ToLowerInvariant();
                    }
                }
            }
        }

        return string.Empty;
    }

    private static string ResolveAssemblySemVer()
    {
        var info = typeof(HostBootAttestationProbe).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var clean = info.Split('+')[0].Trim();
            if (clean.Length > 0 && clean != "1.0.0")
            {
                return clean;
            }
        }

        return "1.0.0";
    }

    private static bool ProbeEfiSecureBootState()
    {
        const string efivars = "/sys/firmware/efi/efivars";
        if (!OperatingSystem.IsLinux() || !Directory.Exists(efivars))
        {
            return false;
        }

        var match = Directory.EnumerateFiles(efivars, "SecureBoot-*").FirstOrDefault();
        if (match is null)
        {
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(match);
            return bytes.Length >= 5 && bytes[4] == 1;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
