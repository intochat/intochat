using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DigitalBrain.Runtime.Synapses;

namespace IntoChat.OS.Modules.Apps.Scripts;

/// <summary>Result of compiling a hosted C# script skill into an in-memory PE assembly.</summary>
internal sealed record CompiledHostedScript(
    bool Succeeded,
    byte[] AssemblyBytes,
    string[] Errors);

/// <summary>
/// Compiles C# script skills through <see cref="ScriptCompilation"/> and enforces static PE safety validation.
/// </summary>
internal sealed class HostedScriptCompiler
{
    private static readonly string[] BannedTypePrefixes =
    [
        "System.Diagnostics.Process",
        "System.Net.Sockets",
        "System.Runtime.Loader.",
        "System.Runtime.InteropServices.DllImportAttribute",
        "System.Runtime.InteropServices.LibraryImportAttribute",
    ];

    private const string GlobalUsingsSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Text;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using DigitalBrain;
        global using IntoChat.OS.Modules.Apps.Scripts;
        """;

    public CompiledHostedScript Compile(string scriptName, string scriptSource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);
        var compiled = ScriptCompilation.Compile(
            scriptName,
            scriptSource,
            GlobalUsingsSource,
            typeof(IScriptBrain).FullName!,
            IsAllowedCompilationReference);

        if (!compiled.Succeeded)
        {
            return new CompiledHostedScript(false, [], compiled.Errors);
        }

        using var peReader = new PEReader(ImmutableArray.Create(compiled.AssemblyBytes));
        var metadataReader = peReader.GetMetadataReader();
        var banned = ValidateBannedApis(metadataReader);
        if (banned.Count > 0)
        {
            return new CompiledHostedScript(false, [], [.. banned]);
        }

        return new CompiledHostedScript(true, compiled.AssemblyBytes, []);
    }

    private static bool IsAllowedCompilationReference(string assemblyName)
    {
        if (string.Equals(assemblyName, "IntoChat.OS.Modules.Identity", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.Kernel", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.Host", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.Sandbox", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(assemblyName, "IntoChat.OS", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.Contracts", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.OS.Cli", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "DigitalBrain", StringComparison.OrdinalIgnoreCase)
            || assemblyName.StartsWith("DigitalBrain.", StringComparison.OrdinalIgnoreCase)
            || (assemblyName.StartsWith("IntoChat.OS.Modules.", StringComparison.OrdinalIgnoreCase)
                && assemblyName.EndsWith(".Contracts", StringComparison.OrdinalIgnoreCase))
            || string.Equals(assemblyName, "IntoChat.OS.Modules.Infrastructure", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> ValidateBannedApis(MetadataReader reader)
    {
        var errors = new HashSet<string>(StringComparer.Ordinal);

        foreach (var methodHandle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(methodHandle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
            {
                errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in hosted scripts.");
            }
        }

        foreach (var typeHandle in reader.TypeReferences)
        {
            var fullName = FullTypeName(reader, reader.GetTypeReference(typeHandle));
            CheckBannedType(fullName, errors);
        }

        foreach (var memberHandle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(memberHandle);
            var fullType = ResolveTypeName(reader, member.Parent);
            if (string.IsNullOrWhiteSpace(fullType))
            {
                continue;
            }

            CheckBannedType(fullType, errors);

            var memberName = reader.GetString(member.Name);
            if (fullType == "System.Environment" && memberName is "Exit" or "FailFast")
            {
                errors.Add($"'System.Environment.{memberName}' is restricted in hosted scripts.");
            }
            else if (fullType == "System.Reflection.Assembly" && memberName.StartsWith("Load", StringComparison.Ordinal))
            {
                errors.Add($"'System.Reflection.Assembly.{memberName}' is restricted in hosted scripts.");
            }
        }

        return [.. errors];
    }

    private static void CheckBannedType(string fullTypeName, HashSet<string> errors)
    {
        if (BannedTypePrefixes.Any(prefix => fullTypeName.StartsWith(prefix, StringComparison.Ordinal)))
        {
            errors.Add($"'{fullTypeName}' is restricted in hosted scripts.");
        }
    }

    private static string ResolveTypeName(MetadataReader reader, EntityHandle handle)
        => handle.Kind switch
        {
            HandleKind.TypeReference => FullTypeName(reader, reader.GetTypeReference((TypeReferenceHandle)handle)),
            HandleKind.TypeDefinition => FullTypeName(reader, reader.GetTypeDefinition((TypeDefinitionHandle)handle)),
            _ => string.Empty,
        };

    private static string FullTypeName(MetadataReader reader, TypeReference typeRef)
    {
        var ns = reader.GetString(typeRef.Namespace);
        var name = reader.GetString(typeRef.Name);
        return string.IsNullOrWhiteSpace(ns) ? name : $"{ns}.{name}";
    }

    private static string FullTypeName(MetadataReader reader, TypeDefinition typeDef)
    {
        var ns = reader.GetString(typeDef.Namespace);
        var name = reader.GetString(typeDef.Name);
        return string.IsNullOrWhiteSpace(ns) ? name : $"{ns}.{name}";
    }
}
