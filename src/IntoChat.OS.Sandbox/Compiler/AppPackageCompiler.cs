using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Compiles pure top-level C# Behavior Scripts (<see cref="OutputKind.ConsoleApplication"/>) alongside
/// generated <c>DigitalBrainScriptBootstrap</c> ambient bindings, validates API safety and <c>[Neuron]</c>
/// restrictions via Roslyn's <see cref="SemanticModel"/>, and extracts exact capability, signal, and
/// <c>[PersonOnly]</c> metadata.
/// </summary>
internal sealed class AppPackageCompiler
{
    internal static AppPackageCompiler Shared { get; } = new();

    private const int CacheCapacity = 256;

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private const string GlobalUsingsPath = "BehaviorGlobalUsings.g.cs";
    private const string GlobalUsingsSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using DigitalBrain;
        global using DigitalBrain.Rules;
        global using DigitalBrain.Time;
        global using DigitalBrain.UI;
        global using IntoChat.OS.UI;
        global using static IntoChat.OS.UI.Kit;
        global using IntoChat.OS.Modules.AI.Memory;
        global using IntoChat.OS.Modules.Apps;
        global using IntoChat.OS.Modules.Apps.Scripts;
        global using IntoChat.OS.Modules.Behaviors;
        global using IntoChat.OS.Modules.Flutter.Conversations;
        global using IntoChat.OS.Modules.Google.Gmail;
        global using IntoChat.OS.Modules.Linear;
        global using IntoChat.OS.Modules.Microsoft.GitHub;
        global using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
        """;

    private const string ScriptGlobalsPath = "DigitalBrainScriptBootstrap.g.cs";
    private const string ScriptGlobalsSource = """
        global using static DigitalBrainScriptBootstrap;

        public static class DigitalBrainScriptBootstrap
        {
            private static readonly System.Threading.AsyncLocal<(DigitalBrain.IBrain? Brain, System.Threading.CancellationToken Ct)> Ambient = new();
            public static DigitalBrain.IBrain brain => Ambient.Value.Brain ?? throw new System.InvalidOperationException("No ambient IBrain is bound to this behavior script.");
            public static DigitalBrain.IBrain Brain => brain;
            public static System.Threading.CancellationToken ct => Ambient.Value.Ct;

            public static async System.Threading.Tasks.Task RunEntryPointAsync(DigitalBrain.IBrain targetBrain, System.Threading.CancellationToken cancellationToken)
            {
                Ambient.Value = (targetBrain, cancellationToken);
                var entryPoint = typeof(DigitalBrainScriptBootstrap).Assembly.EntryPoint
                    ?? throw new System.InvalidOperationException("Compiled behavior script assembly has no top-level entry point.");
                var parameters = entryPoint.GetParameters();
                var args = parameters.Length == 0 ? System.Array.Empty<object?>() : new object?[] { System.Array.Empty<string>() };
                var result = entryPoint.Invoke(null, args);
                if (result is System.Threading.Tasks.Task task)
                {
                    await task.ConfigureAwait(false);
                }
            }
        }
        """;

    private static readonly SyntaxTree GlobalUsingsTree =
        CSharpSyntaxTree.ParseText(GlobalUsingsSource, ParseOptions, GlobalUsingsPath, Encoding.UTF8);

    private static readonly SyntaxTree ScriptGlobalsTree =
        CSharpSyntaxTree.ParseText(ScriptGlobalsSource, ParseOptions, ScriptGlobalsPath, Encoding.UTF8);

    private readonly IReadOnlyList<MetadataReference> _references;
    private readonly string _referencesFingerprint;
    private readonly ConcurrentDictionary<string, BehaviorScriptCompilation> _cache = new(StringComparer.Ordinal);

    public AppPackageCompiler()
        : this(null)
    {
    }

    internal AppPackageCompiler(ReferenceSet? references)
    {
        if (references is null)
        {
            EnsureAdmittedContractAssembliesLoaded();
        }

        var resolved = references ?? ReferenceSet.FromDefaultContext();
        _references = resolved.References;
        _referencesFingerprint = resolved.Fingerprint;
    }

    private static void EnsureAdmittedContractAssembliesLoaded()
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

        foreach (var dir in probeDirs)
        {
            foreach (var dll in Directory.EnumerateFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                var simpleName = Path.GetFileNameWithoutExtension(dll);
                if (!IntoChat.OS.Host.Surface.SandboxAdmittedReferences.IsAssemblyAllowed(simpleName)
                    || (!simpleName.StartsWith("IntoChat.", StringComparison.OrdinalIgnoreCase)
                        && !simpleName.StartsWith("DigitalBrain", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (AppDomain.CurrentDomain.GetAssemblies().Any(a => !a.IsDynamic && string.Equals(a.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                try
                {
                    _ = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
                }
                catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or FileNotFoundException)
                {
                    System.Diagnostics.Debug.WriteLine($"Skipped contract preload for '{dll}': {ex.Message}");
                }
            }
        }
    }

    public static string ComputeSha256(string csharpSource)
    {
        ArgumentNullException.ThrowIfNull(csharpSource);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(csharpSource)));
    }

    public CompiledAppPackage Compile(AppPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var csFiles = package.SourceFiles
            .Where(static file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static file => file.Path, StringComparer.Ordinal)
            .ToArray();
        if (csFiles.Length == 0)
        {
            return new CompiledAppPackage(false, [], null, ["Package contains no C# source files."]);
        }

        var compilation = CompileTrees(
            package.Key,
            csFiles.Select(static f => (f.Path, f.Code)),
            ComputeSha256(string.Join('\0', csFiles.Select(static f => f.Code))));

        if (!compilation.Succeeded)
        {
            return new CompiledAppPackage(false, [], null, compilation.Errors);
        }

        var enriched = package with
        {
            Needs = new AppPackageNeeds(
                [],
                compilation.Capabilities.SubscribedSignals,
                [],
                []),
        };
        var digest = AppPackage.ComputeDigest(
            enriched.Key,
            enriched.Version,
            enriched.SourceFiles,
            enriched.DefaultSettingsJson);

        return new CompiledAppPackage(true, compilation.AssemblyBytes, enriched with { Digest = digest }, []);
    }

    public BehaviorCapabilities InspectBehaviorCapabilities(string scriptId, string csharpSource)
        => CompileBehaviorScript(scriptId, csharpSource).Capabilities;

    public BehaviorScriptCompilation CompileBehaviorScript(string scriptId, string csharpSource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        var source = csharpSource ?? string.Empty;
        var sha256 = ComputeSha256(source);

        if (string.IsNullOrWhiteSpace(source))
        {
            var caps = new BehaviorCapabilities(scriptId, sha256, [], [], [], IsValid: false, ["Behavior script source cannot be empty."]);
            return new BehaviorScriptCompilation(false, [], [], caps, caps.ValidationErrors);
        }

        var cacheKey = $"{scriptId}\0{sha256}\0{_referencesFingerprint}";
        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var fileName = $"{SanitizeScriptFileName(scriptId)}.cs";
        var result = CompileTrees(scriptId, [(fileName, source)], sha256);

        if (_cache.Count >= CacheCapacity)
        {
            _cache.Clear();
        }

        return _cache.GetOrAdd(cacheKey, result);
    }

    internal BehaviorScriptCompilation CompileFiles(
        string scriptId,
        IReadOnlyList<(string Path, string Source)> userFiles,
        string sha256)
        => CompileTrees(scriptId, userFiles, sha256);

    private BehaviorScriptCompilation CompileTrees(
        string scriptId,
        IEnumerable<(string Path, string Source)> userFiles,
        string sha256)
    {
        var userTrees = userFiles
            .Select(f => CSharpSyntaxTree.ParseText(f.Source, ParseOptions, f.Path, Encoding.UTF8))
            .ToArray();

        var assemblyName = $"behavior.{SanitizeScriptFileName(scriptId)}.{sha256[..8]}";
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [.. userTrees, GlobalUsingsTree, ScriptGlobalsTree],
            _references,
            new CSharpCompilationOptions(
                OutputKind.ConsoleApplication,
                nullableContextOptions: NullableContextOptions.Enable,
                deterministic: true,
                allowUnsafe: false));

        var errors = new HashSet<string>(StringComparer.Ordinal);
        var scopedContracts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var subscribedSignals = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var personOnlyCalls = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var tree in userTrees)
        {
            var semanticModel = compilation.GetSemanticModel(tree);
            var inspector = new BehaviorScriptSemanticInspector(
                semanticModel,
                errors,
                scopedContracts,
                subscribedSignals,
                personOnlyCalls);
            inspector.Visit(tree.GetRoot());
        }

        var compilerErrors = compilation.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => FormatDiagnostic(d))
            .ToArray();

        if (compilerErrors.Length > 0)
        {
            foreach (var err in compilerErrors)
            {
                errors.Add(err);
            }

            var failedCaps = new BehaviorCapabilities(
                scriptId,
                sha256,
                [.. scopedContracts],
                [.. subscribedSignals],
                [.. personOnlyCalls],
                IsValid: false,
                [.. errors]);
            return new BehaviorScriptCompilation(false, [], [], failedCaps, failedCaps.ValidationErrors);
        }

        using var peStream = new MemoryStream();
        using var pdbStream = new MemoryStream();
        var emitResult = compilation.Emit(
            peStream,
            pdbStream,
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

        if (!emitResult.Success)
        {
            foreach (var d in emitResult.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error))
            {
                errors.Add(FormatDiagnostic(d));
            }

            if (errors.Count == 0)
            {
                errors.Add("Behavior script compilation failed.");
            }
            else if (errors.Any(static e => e.Contains("CS5001", StringComparison.Ordinal)))
            {
                errors.Add("Hint: Behavior scripts are top-level C# programs (no wrapping class/Main needed) with pre-bound `Brain` and `ct` globals. Example: `await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct)) { var conv = Brain.Get<IConversation>(IConversation.KeyOf(ev.Signal.Id)); await conv.PostReply(\"ino\", \"hi\", ct: ct); }`");
            }

            var failedCaps = new BehaviorCapabilities(
                scriptId,
                sha256,
                [.. scopedContracts],
                [.. subscribedSignals],
                [.. personOnlyCalls],
                IsValid: false,
                [.. errors]);
            return new BehaviorScriptCompilation(false, [], [], failedCaps, failedCaps.ValidationErrors);
        }

        var assemblyBytes = peStream.ToArray();
        var symbolsBytes = pdbStream.ToArray();

        ValidateEmittedPePInvoke(assemblyBytes, errors);

        var finalErrors = errors.ToArray();
        var capabilities = new BehaviorCapabilities(
            scriptId,
            sha256,
            [.. scopedContracts],
            [.. subscribedSignals],
            [.. personOnlyCalls],
            IsValid: finalErrors.Length == 0,
            finalErrors);

        return finalErrors.Length > 0
            ? new BehaviorScriptCompilation(false, [], [], capabilities, finalErrors)
            : new BehaviorScriptCompilation(true, assemblyBytes, symbolsBytes, capabilities, []);
    }

    private static void ValidateEmittedPePInvoke(byte[] assemblyBytes, HashSet<string> errors)
    {
        using var pe = new PEReader(ImmutableArray.Create(assemblyBytes));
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

    private static string FormatDiagnostic(Diagnostic d)
    {
        if (!d.Location.IsInSource)
        {
            return $"{d.Id}: {d.GetMessage()}";
        }

        var span = d.Location.GetLineSpan();
        return $"{span.Path}({span.StartLinePosition.Line + 1}): {d.Id}: {d.GetMessage()}";
    }

    private static string SanitizeScriptFileName(string scriptId)
    {
        var chars = scriptId.Trim().Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray();
        return chars.Length == 0 ? "BehaviorScript" : new string(chars);
    }

    internal static Type? ResolveLoadedType(string fullName)
    {
        var normalized = NormalizeContractName(fullName);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible)
            {
                continue;
            }

            var direct = assembly.GetType(normalized, throwOnError: false);
            if (direct is not null)
            {
                return direct;
            }
        }

        return null;
    }

    private static string NormalizeContractName(string raw)
    {
        var comma = raw.IndexOf(',', StringComparison.Ordinal);
        return (comma >= 0 ? raw[..comma] : raw).Trim();
    }

    internal static string SignalAliasOf(Type signal)
        => signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.Name;

    internal static string FullTypeName(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named)
        {
            var def = named.OriginalDefinition;
            var name = def.Name;
            for (var outer = def.ContainingType; outer is not null; outer = outer.ContainingType)
            {
                name = outer.Name + "." + name;
            }

            return def.ContainingNamespace is { IsGlobalNamespace: false } ns
                ? ns.ToDisplayString() + "." + name
                : name;
        }

        return type.ToDisplayString();
    }

    internal static string ClrTypeName(INamedTypeSymbol type)
    {
        var def = type.OriginalDefinition;
        var leaf = def.Arity > 0 ? $"{def.Name}`{def.Arity}" : def.Name;
        var name = leaf;
        for (var outer = def.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            var outerLeaf = outer.Arity > 0 ? $"{outer.Name}`{outer.Arity}" : outer.Name;
            name = outerLeaf + "+" + name;
        }

        return def.ContainingNamespace is { IsGlobalNamespace: false } ns
            ? ns.ToDisplayString() + "." + name
            : name;
    }

}
