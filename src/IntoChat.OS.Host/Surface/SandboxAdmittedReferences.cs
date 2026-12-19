using System.Collections.Frozen;

namespace IntoChat.OS.Host.Surface;

public static class SandboxAdmittedReferences
{
    public static readonly string[] ForbiddenPrefixes =
    [
        "System.Diagnostics.Process",
        "System.Net.Http",
        "System.Net.Sockets",
        "System.Net.WebSockets",
        "Microsoft.AspNetCore",
        "Microsoft.CodeAnalysis",
        "Microsoft.Build",
        "IntoChat.OS.Kernel",
        "IntoChat.OS.Boot.Contracts",
        "IntoChat.OS.Host",
        "IntoChat.OS.Core",
        "IntoChat.OS.Modules.Identity",
        "IntoChat.OS.AppHost",
        "IntoChat.OS.Sandbox",
        "DigitalBrain.Runtime.Orleans",
        "DigitalBrain.Identity",
    ];

    private static readonly FrozenSet<string> ExactAllowed = FrozenSet.ToFrozenSet(
    [
        "IntoChat.OS",
        "IntoChat.OS.Contracts",
        "IntoChat.OS.UI",
        "IntoChat.OS.Modules.UI",
        "Microsoft.Extensions.Logging.Abstractions",
        "netstandard",
        "mscorlib",
        "System.Private.CoreLib",
        "DigitalBrain",
        "System",
    ], StringComparer.OrdinalIgnoreCase);

    private const string ModulePrefix = "IntoChat.OS.Modules.";
    private const string ComponentPrefix = "IntoChat.";
    private const string OsPrefix = "IntoChat.OS.";
    private const string ContractsSuffix = ".Contracts";

    public static bool IsAssemblyAllowed(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName) || IsForbidden(assemblyName))
        {
            return false;
        }

        return ExactAllowed.Contains(assemblyName)
            || IsModuleContracts(assemblyName)
            || assemblyName.StartsWith("DigitalBrain.", StringComparison.OrdinalIgnoreCase)
            || assemblyName.StartsWith("System.", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsForbidden(string assemblyName)
    {
        foreach (var forbidden in ForbiddenPrefixes)
        {
            if (string.Equals(assemblyName, forbidden, StringComparison.OrdinalIgnoreCase)
                || assemblyName.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsModuleContracts(string assemblyName)
    {
        if (!assemblyName.EndsWith(ContractsSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (assemblyName.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var module = assemblyName.AsSpan(ModulePrefix.Length, Math.Max(0, assemblyName.Length - ModulePrefix.Length - ContractsSuffix.Length));
            return module.Length > 0 && !module.Contains('.');
        }

        if (assemblyName.StartsWith(ComponentPrefix, StringComparison.OrdinalIgnoreCase)
            && !assemblyName.StartsWith(OsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var component = assemblyName.AsSpan(ComponentPrefix.Length, Math.Max(0, assemblyName.Length - ComponentPrefix.Length - ContractsSuffix.Length));
            return component.Length > 0 && !component.Contains('.');
        }

        return false;
    }
}
