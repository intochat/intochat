using System.Collections.Frozen;
using System.Reflection;
using System.Runtime.Loader;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sandbox;

/// <summary>
/// Collectible <see cref="AssemblyLoadContext"/> for isolating untrusted <c>.pe</c> behavior scripts.
/// Strictly enforces the admitted assembly allowlist BEFORE delegating to <see cref="AssemblyLoadContext.Default"/>.
/// </summary>
public sealed class BehaviorAlc : AssemblyLoadContext
{
    private static readonly FrozenSet<string> AdmittedAssemblies = FrozenSet.ToFrozenSet(
    [
        "IntoChat",
        "IntoChat.Sdk.Orleans",
        "IntoChat.Sdk.Secrets",
        "IntoChat.Sdk.Connectors",
        "IntoChat.Sdk.Settings",
        "IntoChat.Sdk.Identity",
        "IntoChat.Sdk.Cloud",
        "IntoChat.Sdk.UI",
        "IntoChat.Sdk.AI",
        "IntoChat.Sdk.Storage",
        "IntoChat.Sdk.Data",
        "IntoChat.Sdk.Memory",
        "IntoChat.Sdk.Tools",
        "IntoChat.Sdk.Sandbox",
        "DigitalBrain",
        "Orleans.Core.Abstractions",
        "Microsoft.Extensions.Logging.Abstractions",
        "netstandard",
        "mscorlib",
        "System",
        "System.Private.CoreLib",
        "System.Runtime",
        "System.Collections",
        "System.Collections.Concurrent",
        "System.Collections.Immutable",
        "System.Linq",
        "System.Memory",
        "System.Text.Json",
        "System.Text.RegularExpressions",
        "System.Threading",
        "System.Threading.Tasks",
    ], StringComparer.OrdinalIgnoreCase);

    public BehaviorAlc(string name)
        : base(name, isCollectible: true)
    {
    }

    public static bool IsAssemblyAdmitted(string? simpleName)
    {
        if (string.IsNullOrWhiteSpace(simpleName)) { return false; }
        if (AdmittedAssemblies.Contains(simpleName)) { return true; }
        // Load runtime .dll assemblies ONLY (never ref/*.dll) verified via PeAssemblyVerifier.
        return PeAssemblyVerifier.IsTrustedAdmittedContractAssembly(simpleName, AppContext.BaseDirectory);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (!IsAssemblyAdmitted(name))
        {
            throw new FileLoadException($"Sandbox assembly allowlist denied loading '{name}'.");
        }

        // Admitted host/SDK/contract assemblies resolve from the default context so types unify with IBrain.
        var loaded = Default.Assemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
        if (loaded is not null)
        {
            EnsureNotRestricted(loaded);
            return loaded;
        }

        var path = Path.Combine(AppContext.BaseDirectory, $"{name}.dll");
        if (File.Exists(path))
        {
            var asm = Default.LoadFromAssemblyPath(path);
            EnsureNotRestricted(asm);
            return asm;
        }

        return null;
    }

    private static void EnsureNotRestricted(Assembly assembly)
    {
        if (assembly.IsDefined(typeof(IntoChatOSRestrictedContractAttribute), inherit: false))
        {
            throw new FileLoadException($"Sandbox denied restricted contract assembly '{assembly.GetName().Name}'.");
        }
    }
}
