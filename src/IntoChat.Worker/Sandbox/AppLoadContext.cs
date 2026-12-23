using System.Reflection;
using System.Runtime.Loader;

namespace IntoChat.Sandbox;

internal sealed class AppLoadContext(string name, string? contractsDirectory = null) : AssemblyLoadContext(name, isCollectible: true)
{
    private const string ModulePrefix = "IntoChat.Modules.";
    private const string ComponentPrefix = "IntoChat.";
    private const string ContractsSuffix = ".Contracts";

    private static readonly string[] ForbiddenPrefixes =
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
        "DigitalBrain.Identity",
    ];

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
            && (string.Equals(assemblyName, "IntoChat.Contracts", StringComparison.OrdinalIgnoreCase)
                || IsModuleContracts(assemblyName)
                || PeAssemblyVerifier.IsAssemblyAllowed(assemblyName));

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);
        if (!IsAssemblyAllowed(assemblyName.Name))
        {
            throw new FileLoadException($"Assembly '{assemblyName.Name}' is not permitted in the app sandbox.");
        }

        if (FindAlreadyLoaded(assemblyName.Name) is { } existing)
        {
            return existing;
        }

        return LoadFromDefaultOrProbe(assemblyName);
    }

    private Assembly? FindAlreadyLoaded(string? name)
    {
        foreach (var loaded in Default.Assemblies)
        {
            if (string.Equals(loaded.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return loaded;
            }
        }

        return null;
    }

    private Assembly? LoadFromDefaultOrProbe(AssemblyName assemblyName)
    {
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

    private static bool IsForbidden(string assemblyName)
    {
        foreach (var forbidden in ForbiddenPrefixes)
        {
            if (string.Equals(assemblyName, forbidden, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (assemblyName.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(forbidden, "IntoChat.Modules.Identity", StringComparison.OrdinalIgnoreCase) || !IsModuleContracts(assemblyName)))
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
