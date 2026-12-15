namespace IntoChat.OS.Host.Surface;

/// <summary>
/// Canonical sandbox assembly admission policy shared by the compiler boundary (<c>AppPackageCompiler</c> and
/// <c>AppLoadContext</c> in <c>IntoChat.OS.Sandbox</c>) and the Kernel-side PE re-verifier (<c>PeMetadataSafetyVerifier</c>
/// in the Workspace module). Only OS contract assemblies, UI primitives, DigitalBrain, and safe BCL assemblies are
/// admitted; module implementation DLLs and host/process/network assemblies are strictly forbidden.
/// </summary>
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
        "IntoChat.OS.Bootstrap",
        "IntoChat.OS.Boot.Contracts",
        "IntoChat.OS.Host",
        "IntoChat.OS.Modules.Identity",
        "IntoChat.OS.AppHost",
        "IntoChat.OS.Sandbox",
        "DigitalBrain.Runtime.Orleans",
        "DigitalBrain.Identity",
    ];

    private const string ModulePrefix = "IntoChat.OS.Modules.";
    private const string ComponentPrefix = "IntoChat.";
    private const string OsPrefix = "IntoChat.OS.";
    private const string ContractsSuffix = ".Contracts";

    public static bool IsAssemblyAllowed(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return false;
        }

        if (IsForbidden(assemblyName))
        {
            return false;
        }

        if (string.Equals(assemblyName, "IntoChat.OS", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.Contracts", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.UI", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.Modules.UI", StringComparison.OrdinalIgnoreCase)
            || IsModuleContracts(assemblyName)
            || string.Equals(assemblyName, "Microsoft.Extensions.Logging.Abstractions", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "netstandard", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "mscorlib", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "System.Private.CoreLib", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(assemblyName, "DigitalBrain", StringComparison.OrdinalIgnoreCase)
            || assemblyName.StartsWith("DigitalBrain.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(assemblyName, "System", StringComparison.OrdinalIgnoreCase)
            || assemblyName.StartsWith("System.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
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
