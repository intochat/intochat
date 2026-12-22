using System.Collections.Frozen;

namespace IntoChat.Host.Surface;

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
        "IntoChat.Kernel",
        "IntoChat.Runtime",
        "IntoChat.Worker",
        "IntoChat.Aspire",
        "IntoChat.Custody",
        "IntoChat.Persistence",
        "IntoChat.Provisioning",
        "IntoChat.BrainHost",
        "IntoChat.Boot.Contracts",
        "IntoChat.Host",
        "IntoChat.Core",
        "IntoChat.Modules.Identity",
        "IntoChat.AppHost",
        "IntoChat.Sandbox",
        "DigitalBrain.Runtime.Orleans",
        "IntoChat.Identity",
    ];

    private static readonly FrozenSet<string> ExactAllowed = FrozenSet.ToFrozenSet(
    [
        "IntoChat",
        "IntoChat.Contracts",
        "IntoChat.UI",
        "IntoChat.Modules.UI",
        "Microsoft.Extensions.Logging.Abstractions",
        "netstandard",
        "mscorlib",
        "System.Private.CoreLib",
        "DigitalBrain",
        "System",
    ], StringComparer.OrdinalIgnoreCase);

    private const string ModulePrefix = "IntoChat.Modules.";
    private const string ComponentPrefix = "IntoChat.";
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

        if (assemblyName.StartsWith(ComponentPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var component = assemblyName.AsSpan(ComponentPrefix.Length, Math.Max(0, assemblyName.Length - ComponentPrefix.Length - ContractsSuffix.Length));
            return component.Length > 0 && !component.Contains('.');
        }

        return false;
    }
}
