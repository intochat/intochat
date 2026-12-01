using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using DigitalBrain.Invocation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DigitalBrain.Runtime.Synapses;

/// <summary>Result of compiling a hosted C# script into an in-memory PE assembly.</summary>
public sealed record ScriptCompilationResult(
    bool Succeeded,
    byte[] AssemblyBytes,
    string[] Errors);

/// <summary>
/// Compiles hosted C# scripts (top-level statements or explicit <c>RunAsync</c> entry classes) into
/// in-memory PE assemblies using Roslyn within the framework's runtime-compilation boundary.
/// </summary>
public static class ScriptCompilation
{
    private const int MaxAssemblyBytes = 2 * 1024 * 1024;

#if !INTOCHAT_OS_AOT
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);
#endif

    public static ScriptCompilationResult Compile(
        string scriptName,
        string scriptSource,
        string globalUsingsSource,
        string entryBrainInterfaceFullName,
        Func<string, bool>? isAllowedReference = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);
        if (string.IsNullOrWhiteSpace(scriptSource))
        {
            return new ScriptCompilationResult(false, [], ["Script source cannot be empty."]);
        }

#if INTOCHAT_OS_AOT
        _ = globalUsingsSource;
        _ = entryBrainInterfaceFullName;
        _ = isAllowedReference;
        return new ScriptCompilationResult(
            false,
            [],
            ["Runtime C# script compilation is not supported in Native AOT mode."]);
#else
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return new ScriptCompilationResult(
                false,
                [],
                ["Runtime C# script compilation is not supported when dynamic code is disabled."]);
        }

        var prepared = PrepareSource(scriptSource, entryBrainInterfaceFullName);
        var assemblyName = $"hosted.script.{SanitizeAssemblySegment(scriptName)}.{Guid.NewGuid():N}";
        var syntaxTrees = new[]
        {
            CSharpSyntaxTree.ParseText(globalUsingsSource, ParseOptions, "ScriptGlobalUsings.g.cs", Encoding.UTF8),
            CSharpSyntaxTree.ParseText(prepared, ParseOptions, $"{scriptName}.cs", Encoding.UTF8),
        };

        var compilation = CSharpCompilation.Create(
            assemblyName,
            syntaxTrees,
            BuildReferences(isAllowedReference),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                deterministic: true,
                allowUnsafe: false));

        using var peStream = new MemoryStream();
        var emit = compilation.Emit(peStream);
        var errorDiagnostics = emit.Diagnostics
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d =>
            {
                var lineSpan = d.Location.GetLineSpan();
                var line = lineSpan.StartLinePosition.Line + 1;
                return $"{d.Id} (line {line}): {d.GetMessage(CultureInfo.InvariantCulture)}";
            })
            .ToArray();

        if (!emit.Success || errorDiagnostics.Length > 0)
        {
            return new ScriptCompilationResult(
                false,
                [],
                errorDiagnostics.Length > 0 ? errorDiagnostics : ["Script compilation failed."]);
        }

        if (peStream.Length > MaxAssemblyBytes)
        {
            return new ScriptCompilationResult(
                false,
                [],
                [$"Compiled script assembly is {peStream.Length} bytes, exceeding the {MaxAssemblyBytes}-byte limit."]);
        }

        return new ScriptCompilationResult(true, peStream.ToArray(), []);
#endif
    }

#if !INTOCHAT_OS_AOT
    private static string PrepareSource(string rawSource, string entryBrainInterfaceFullName)
    {
        var lines = rawSource.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var stripped = new StringBuilder(rawSource.Length);
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("#:project", StringComparison.Ordinal)
                || trimmed.StartsWith("#:property", StringComparison.Ordinal)
                || trimmed.StartsWith("#:package", StringComparison.Ordinal)
                || trimmed.StartsWith("#:sdk", StringComparison.Ordinal))
            {
                continue;
            }

            stripped.AppendLine(line);
        }

        var cleaned = stripped.ToString();
        var parsed = CSharpSyntaxTree.ParseText(cleaned, ParseOptions);
        var root = parsed.GetCompilationUnitRoot();

        var hasTopLevelStatements = root.Members.OfType<GlobalStatementSyntax>().Any();
        if (!hasTopLevelStatements)
        {
            return cleaned;
        }

        var usings = new StringBuilder();
        foreach (var usingDirective in root.Usings)
        {
            usings.AppendLine(usingDirective.ToFullString().Trim());
        }

        var bodyStatements = new StringBuilder();
        var typeDeclarations = new StringBuilder();
        foreach (var member in root.Members)
        {
            if (member is GlobalStatementSyntax globalStatement)
            {
                bodyStatements.AppendLine(globalStatement.Statement.ToFullString());
            }
            else
            {
                typeDeclarations.AppendLine(member.ToFullString());
            }
        }

        return $$"""
            {{usings}}

            public static class __HostedScriptEntry
            {
                public static async System.Threading.Tasks.Task RunAsync(
                    {{entryBrainInterfaceFullName}} brain,
                    System.Threading.CancellationToken ct)
                {
            {{bodyStatements}}
                }
            }

            {{typeDeclarations}}
            """;
    }

    private static ImmutableArray<MetadataReference> BuildReferences(Func<string, bool>? isAllowedReference)
    {
        var references = new List<MetadataReference>(ReferenceSet.FromDefaultContext().References);
        var seenLocations = new HashSet<string>(
            references.OfType<PortableExecutableReference>()
                .Select(static r => r.FilePath)
                .Where(static p => !string.IsNullOrWhiteSpace(p))!,
            StringComparer.OrdinalIgnoreCase);

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || string.IsNullOrWhiteSpace(assembly.Location))
            {
                continue;
            }

            var name = assembly.GetName().Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var allowed = isAllowedReference is not null
                ? isAllowedReference(name)
                : string.Equals(name, "DigitalBrain", StringComparison.OrdinalIgnoreCase)
                  || name.StartsWith("DigitalBrain.", StringComparison.OrdinalIgnoreCase);
            if (!allowed)
            {
                continue;
            }

            if (seenLocations.Add(assembly.Location) && File.Exists(assembly.Location))
            {
                references.Add(MetadataReference.CreateFromFile(assembly.Location));
            }
        }

        return [.. references];
    }

    private static string SanitizeAssemblySegment(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        }

        return sb.Length > 0 ? sb.ToString() : "script";
    }
#endif
}

/// <summary>
/// Collectible load-context handle for a hosted C# script assembly. Enforces assembly allow-listing
/// and clean unloading without exposing <see cref="AssemblyLoadContext"/> outside <c>DigitalBrain.Simulation</c>.
/// </summary>
public sealed class CollectibleScriptAssembly : IDisposable
{
    private readonly ScriptLoadContext _context;
    private int _unloaded;

    private CollectibleScriptAssembly(ScriptLoadContext context, Assembly assembly)
    {
        _context = context;
        Assembly = assembly;
    }

    public Assembly Assembly { get; }

    public static CollectibleScriptAssembly Load(string name, byte[] assemblyBytes, IReadOnlyList<string>? forbiddenPrefixes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(assemblyBytes);

        var context = new ScriptLoadContext(name, forbiddenPrefixes ?? DefaultForbiddenPrefixes);
        try
        {
            using var stream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = context.LoadFromStream(stream);
            return new CollectibleScriptAssembly(context, assembly);
        }
        catch
        {
            RuntimeProtocol.Forget(context);
            context.Unload();
            throw;
        }
    }

    public void Unload()
    {
        if (Interlocked.Exchange(ref _unloaded, 1) == 0)
        {
            RuntimeProtocol.Forget(_context);
            _context.Unload();
        }
    }

    public void Dispose() => Unload();

    private static readonly string[] DefaultForbiddenPrefixes =
    [
        "System.Diagnostics.Process",
        "System.Net.Sockets",
        "Microsoft.AspNetCore",
        "DigitalBrain.Runtime.Orleans",
        "DigitalBrain.Identity",
    ];

    private sealed class ScriptLoadContext(string name, IReadOnlyList<string> forbiddenPrefixes) : AssemblyLoadContext(name, isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            ArgumentNullException.ThrowIfNull(assemblyName);
            if (!IsAllowed(assemblyName.Name))
            {
                throw new FileLoadException($"Assembly '{assemblyName.Name}' is not permitted in the hosted script sandbox.");
            }

            foreach (var loaded in Default.Assemblies)
            {
                if (string.Equals(loaded.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return loaded;
                }
            }

            return Default.LoadFromAssemblyName(assemblyName);
        }

        private bool IsAllowed(string? assemblyName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName))
            {
                return false;
            }

            foreach (var forbidden in forbiddenPrefixes)
            {
                if (string.Equals(assemblyName, forbidden, StringComparison.OrdinalIgnoreCase)
                    || assemblyName.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
