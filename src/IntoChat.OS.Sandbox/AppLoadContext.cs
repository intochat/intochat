using System.Reflection;
using System.Runtime.Loader;

namespace IntoChat.OS.Sandbox;

/// <summary>Collectible assembly load context that isolates sandboxed user apps and runtime synapses from host assemblies.</summary>
internal sealed class AppLoadContext(string name, string? contractsDirectory = null) : AssemblyLoadContext(name, isCollectible: true)
{
    // Checked before the module contracts allowance below, so the identity module's contracts are refused too. The OS host
    // layer (IntoChat.OS.Host) is ASP.NET and Orleans host code. Every IntoChat.OS name here must be a real project;
    // SandboxGuardFacts fails when one goes stale.
    private static readonly string[] ForbiddenPrefixes =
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

    // A module or component reaches sandboxed code through its Contracts assembly only. Its implementation carries process,
    // file, network and Orleans code, and the kernel's bin folder (the contracts directory) holds every one.
    private const string ModulePrefix = "IntoChat.OS.Modules.";
    private const string ComponentPrefix = "IntoChat.";
    private const string OsPrefix = "IntoChat.OS.";
    private const string ContractsSuffix = ".Contracts";

    private static string? _registeredContractsDirectory;
    private static int _resolverAttached;

    internal static void ConfigureContractsDirectory(string? contractsDirectory)
    {
        if (string.IsNullOrWhiteSpace(contractsDirectory))
        {
            return;
        }

        Volatile.Write(ref _registeredContractsDirectory, contractsDirectory);
        if (Interlocked.CompareExchange(ref _resolverAttached, 1, 0) == 0)
        {
            Default.Resolving += ResolveFromContractsDirectory;
        }
    }

    internal static bool IsAssemblyAllowed(string? assemblyName)
        => !string.IsNullOrWhiteSpace(assemblyName)
            && !IsForbidden(assemblyName)
            && (IsModuleContracts(assemblyName) || IntoChat.OS.Host.Surface.SandboxAdmittedReferences.IsAssemblyAllowed(assemblyName));

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);

        if (!IsAssemblyAllowed(assemblyName.Name))
        {
            throw new FileLoadException($"Assembly '{assemblyName.Name}' is not permitted in the app sandbox.");
        }

        foreach (var loaded in Default.Assemblies)
        {
            if (string.Equals(loaded.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
            {
                return loaded;
            }
        }

        try
        {
            return Default.LoadFromAssemblyName(assemblyName);
        }
        catch (FileNotFoundException)
        {
            if (TryProbePath(contractsDirectory ?? Volatile.Read(ref _registeredContractsDirectory), assemblyName.Name) is { } fromContracts)
            {
                return Default.LoadFromAssemblyPath(fromContracts);
            }

            if (TryProbePath(AppContext.BaseDirectory, assemblyName.Name) is { } fromBase)
            {
                return Default.LoadFromAssemblyPath(fromBase);
            }

            throw;
        }
    }

    // IntoChat.OS.Modules.<Module>.Contracts or IntoChat.<Component>.Contracts, with one module/component name between the prefix and the suffix.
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

    private static bool IsForbidden(string assemblyName)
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

    private static Assembly? ResolveFromContractsDirectory(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName.Name) || IsForbidden(assemblyName.Name))
        {
            return null;
        }

        var candidate = TryProbePath(Volatile.Read(ref _registeredContractsDirectory), assemblyName.Name);
        return candidate is null ? null : context.LoadFromAssemblyPath(candidate);
    }

    private static string? TryProbePath(string? directory, string? simpleName)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(simpleName))
        {
            return null;
        }

        var candidate = Path.Combine(directory, simpleName + ".dll");
        return File.Exists(candidate) ? candidate : null;
    }
}
