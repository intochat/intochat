using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Runtime.Synapses;
using IntoChat.OS.Host.Surface;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.OS.Modules.Apps;

internal static class AppPackageCompilerRefs
{
    public static void EnsureAdmittedContractAssembliesLoaded()
    {
        var probeDirs = CollectProbeDirectories();
        foreach (var dir in probeDirs)
        {
            PreloadFromDirectory(dir);
        }
    }

    public static string ComputeSha256(string csharpSource)
    {
        ArgumentNullException.ThrowIfNull(csharpSource);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(csharpSource)));
    }

    public static void ValidateEmittedPePInvoke(byte[] assemblyBytes, HashSet<string> errors)
    {
        using var pe = new PEReader([.. assemblyBytes]);
        var reader = pe.GetMetadataReader();
        foreach (var methodHandle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(methodHandle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
            {
                errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
            }
        }
    }

    public static string FormatDiagnostic(Diagnostic d)
    {
        if (!d.Location.IsInSource)
        {
            return $"{d.Id}: {d.GetMessage()}";
        }

        var span = d.Location.GetLineSpan();
        return $"{span.Path}({span.StartLinePosition.Line + 1}): {d.Id}: {d.GetMessage()}";
    }

    public static string SanitizeScriptFileName(string scriptId)
    {
        var chars = scriptId.Trim().Select(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray();
        return chars.Length == 0 ? "BehaviorScript" : new string(chars);
    }

    public static Type? ResolveLoadedType(string fullName)
    {
        var comma = fullName.IndexOf(',', StringComparison.Ordinal);
        var normalized = (comma >= 0 ? fullName[..comma] : fullName).Trim();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible)
            {
                continue;
            }

            if (assembly.GetType(normalized, throwOnError: false) is { } direct)
            {
                return direct;
            }
        }

        return null;
    }

    public static string SignalAliasOf(Type signal)
        => signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.Name;

    public static string FullTypeName(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named)
        {
            return type.ToDisplayString();
        }

        var def = named.OriginalDefinition;
        var name = def.Name;
        for (var outer = def.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            name = outer.Name + "." + name;
        }

        return def.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + name : name;
    }

    public static string ClrTypeName(INamedTypeSymbol type)
    {
        var def = type.OriginalDefinition;
        var name = def.Arity > 0 ? $"{def.Name}`{def.Arity}" : def.Name;
        for (var outer = def.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            var outerLeaf = outer.Arity > 0 ? $"{outer.Name}`{outer.Arity}" : outer.Name;
            name = outerLeaf + "+" + name;
        }

        return def.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + name : name;
    }

    private static HashSet<string> CollectProbeDirectories()
    {
        var probeDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory) && Directory.Exists(AppContext.BaseDirectory))
        {
            probeDirs.Add(AppContext.BaseDirectory);
        }

        if (Environment.GetEnvironmentVariable("SANDBOX_CONTRACTS_DIR") is { Length: > 0 } envContracts && Directory.Exists(envContracts))
        {
            probeDirs.Add(envContracts);
        }

        return probeDirs;
    }

    private static void PreloadFromDirectory(string dir)
    {
        foreach (var dll in Directory.EnumerateFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
        {
            var simpleName = Path.GetFileNameWithoutExtension(dll);
            if (!IsPreloadCandidate(simpleName) || IsLoadedInDefaultDomain(simpleName))
            {
                continue;
            }

            try
            {
                _ = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
            }
            catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or FileNotFoundException)
            {
                System.Diagnostics.Debug.WriteLine($"Skipped contract preload for '{dll}': {ex.Message}");
            }
        }
    }

    private static bool IsPreloadCandidate(string simpleName)
        => SandboxAdmittedReferences.IsAssemblyAllowed(simpleName)
            && (simpleName.StartsWith("IntoChat.", StringComparison.OrdinalIgnoreCase)
                || simpleName.StartsWith("DigitalBrain", StringComparison.OrdinalIgnoreCase));

    private static bool IsLoadedInDefaultDomain(string simpleName)
        => AppDomain.CurrentDomain.GetAssemblies().Any(a => !a.IsDynamic && string.Equals(a.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase));
}
