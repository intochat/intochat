using System.Collections.Concurrent;
using System.Text;
using IntoChat.Modules.Apps.Scripts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace IntoChat.Modules.Apps;

internal sealed class AppPackageCompiler
{
    internal static AppPackageCompiler Shared { get; } = new();

    private const int CacheCapacity = 256;
    private const string GlobalUsingsPath = "BehaviorGlobalUsings.g.cs";
    private const string ScriptGlobalsPath = "DigitalBrainScriptBootstrap.g.cs";
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private const string GlobalUsingsSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using DigitalBrain;
        global using IntoChat;
        global using IntoChat.Rules;
        global using IntoChat.Time;
        global using IntoChat.UI;
        global using static IntoChat.UI.Kit;
        global using IntoChat.Modules.AI;
        global using IntoChat.Modules.AI.Memory;
        global using IntoChat.Modules.Apps;
        global using IntoChat.Modules.Apps.Scripts;
        global using IntoChat.Modules.Apps.Signals;
        global using IntoChat.Modules.Behaviors;
        global using IntoChat.Modules.Flutter;
        global using IntoChat.Modules.Flutter.Views;
        global using IntoChat.Chat;
        global using IntoChat.Modules.Google.Gmail;
        global using IntoChat.Modules.Linear;
        global using IntoChat.Modules.Microsoft.GitHub;
        global using IntoChat.Modules.Microsoft.GitHub.Signals;
        """;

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

    private static readonly SyntaxTree GlobalUsingsTree = CSharpSyntaxTree.ParseText(GlobalUsingsSource, ParseOptions, GlobalUsingsPath, Encoding.UTF8);
    private static readonly SyntaxTree ScriptGlobalsTree = CSharpSyntaxTree.ParseText(ScriptGlobalsSource, ParseOptions, ScriptGlobalsPath, Encoding.UTF8);

    private readonly IReadOnlyList<MetadataReference> _references;
    private readonly string _referencesFingerprint;
    private readonly ConcurrentDictionary<string, BehaviorScriptCompilation> _cache = new(StringComparer.Ordinal);

    public AppPackageCompiler() : this(null) { }

    internal AppPackageCompiler(ReferenceSet? references)
    {
        if (references is null)
        {
            AppPackageCompilerRefs.EnsureAdmittedContractAssembliesLoaded();
        }

        var resolved = references ?? ReferenceSet.FromDefaultContext();
        _references = resolved.References;
        _referencesFingerprint = resolved.Fingerprint;
    }

    public static string ComputeSha256(string csharpSource) => AppPackageCompilerRefs.ComputeSha256(csharpSource);
    internal static Type? ResolveLoadedType(string fullName) => AppPackageCompilerRefs.ResolveLoadedType(fullName);
    internal static string SignalAliasOf(Type signal) => AppPackageCompilerRefs.SignalAliasOf(signal);
    internal static string FullTypeName(ITypeSymbol type) => AppPackageCompilerRefs.FullTypeName(type);
    internal static string ClrTypeName(INamedTypeSymbol type) => AppPackageCompilerRefs.ClrTypeName(type);

    public CompiledAppPackage Compile(AppPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var csFiles = package.SourceFiles.Where(static file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).OrderBy(static file => file.Path, StringComparer.Ordinal).ToArray();
        if (csFiles.Length == 0)
        {
            return new CompiledAppPackage(false, [], null, ["Package contains no C# source files."]);
        }

        var compilation = CompileTrees(package.Key, csFiles.Select(static f => (f.Path, f.Code)), ComputeSha256(string.Join('\0', csFiles.Select(static f => f.Code))));
        if (!compilation.Succeeded)
        {
            return new CompiledAppPackage(false, [], null, compilation.Errors);
        }

        var enriched = package with { Needs = new AppPackageNeeds([], compilation.Capabilities.SubscribedSignals, [], []) };
        var digest = AppPackage.ComputeDigest(enriched.Key, enriched.Version, enriched.SourceFiles, enriched.DefaultSettingsJson);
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
            var caps = new BehaviorCapabilities(scriptId, sha256, [], [], [], false, ["Behavior script source cannot be empty."]);
            return new BehaviorScriptCompilation(false, [], [], caps, caps.ValidationErrors);
        }

        var cacheKey = $"{scriptId}\0{sha256}\0{_referencesFingerprint}";
        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var result = CompileTrees(scriptId, [($"{AppPackageCompilerRefs.SanitizeScriptFileName(scriptId)}.cs", source)], sha256);
        if (_cache.Count >= CacheCapacity)
        {
            _cache.Clear();
        }

        return _cache.GetOrAdd(cacheKey, result);
    }

    internal BehaviorScriptCompilation CompileFiles(string scriptId, IReadOnlyList<(string Path, string Source)> userFiles, string sha256)
        => CompileTrees(scriptId, userFiles, sha256);

    private BehaviorScriptCompilation CompileTrees(string scriptId, IEnumerable<(string Path, string Source)> userFiles, string sha256)
    {
        var userTrees = userFiles.Select(static f => LegacyOsNamespaceRewriter.Normalize(CSharpSyntaxTree.ParseText(f.Source, ParseOptions, f.Path, Encoding.UTF8), ParseOptions)).ToArray();
        var assemblyName = $"behavior.{AppPackageCompilerRefs.SanitizeScriptFileName(scriptId)}.{sha256[..8]}";
        var compilation = CSharpCompilation.Create(assemblyName, [.. userTrees, GlobalUsingsTree, ScriptGlobalsTree], _references, new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable, deterministic: true, allowUnsafe: false));
        var (errors, scoped, signals, personOnly) = InspectTrees(compilation, userTrees);
        if (AddCompilationDiagnostics(compilation, errors))
        {
            return BuildFailedResult(scriptId, sha256, scoped, signals, personOnly, errors);
        }

        return EmitCompilation(compilation, scriptId, sha256, errors, scoped, signals, personOnly);
    }

    private static (HashSet<string> Errors, SortedSet<string> Scoped, SortedSet<string> Signals, SortedSet<string> PersonOnly) InspectTrees(
        CSharpCompilation compilation,
        SyntaxTree[] userTrees)
    {
        var errors = new HashSet<string>(StringComparer.Ordinal);
        var scoped = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var signals = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var personOnly = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tree in userTrees)
        {
            new BehaviorScriptSemanticInspector(compilation.GetSemanticModel(tree), errors, scoped, signals, personOnly).Visit(tree.GetRoot());
        }

        return (errors, scoped, signals, personOnly);
    }

    private static bool AddCompilationDiagnostics(CSharpCompilation compilation, HashSet<string> errors)
    {
        var compilerErrors = compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).Select(AppPackageCompilerRefs.FormatDiagnostic).ToArray();
        foreach (var err in compilerErrors)
        {
            errors.Add(err);
        }

        return compilerErrors.Length > 0;
    }

    private static BehaviorScriptCompilation EmitCompilation(
        CSharpCompilation compilation,
        string scriptId,
        string sha256,
        HashSet<string> errors,
        SortedSet<string> scoped,
        SortedSet<string> signals,
        SortedSet<string> personOnly)
    {
        using var peStream = new MemoryStream();
        using var pdbStream = new MemoryStream();
        var emitResult = compilation.Emit(peStream, pdbStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        if (!emitResult.Success)
        {
            AddEmitFailureDiagnostics(emitResult, errors);
            return BuildFailedResult(scriptId, sha256, scoped, signals, personOnly, errors);
        }

        var assemblyBytes = peStream.ToArray();
        var symbolsBytes = pdbStream.ToArray();
        AppPackageCompilerRefs.ValidateEmittedPePInvoke(assemblyBytes, errors);
        var finalErrors = errors.ToArray();
        var capabilities = new BehaviorCapabilities(scriptId, sha256, [.. scoped], [.. signals], [.. personOnly], finalErrors.Length == 0, finalErrors);
        return finalErrors.Length > 0
            ? new BehaviorScriptCompilation(false, [], [], capabilities, finalErrors)
            : new BehaviorScriptCompilation(true, assemblyBytes, symbolsBytes, capabilities, []);
    }

    private static void AddEmitFailureDiagnostics(EmitResult emitResult, HashSet<string> errors)
    {
        foreach (var d in emitResult.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error))
        {
            errors.Add(AppPackageCompilerRefs.FormatDiagnostic(d));
        }

        if (errors.Count == 0)
        {
            errors.Add("Behavior script compilation failed.");
        }
        else if (errors.Any(static e => e.Contains("CS5001", StringComparison.Ordinal)))
        {
            errors.Add("Hint: Behavior scripts are top-level C# programs (no wrapping class/Main needed) with pre-bound `Brain` and `ct` globals. Example: `await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct)) { await Brain.SendAsync(new PostChatAssistantReply(ChatDefaults.KeyOf(ev.Signal.Id), \"ino\", \"hi\"), ct); }`");
        }
    }

    private static BehaviorScriptCompilation BuildFailedResult(
        string scriptId,
        string sha256,
        SortedSet<string> scoped,
        SortedSet<string> signals,
        SortedSet<string> personOnly,
        HashSet<string> errors)
    {
        var caps = new BehaviorCapabilities(scriptId, sha256, [.. scoped], [.. signals], [.. personOnly], false, [.. errors]);
        return new BehaviorScriptCompilation(false, [], [], caps, caps.ValidationErrors);
    }
}
