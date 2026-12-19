using DigitalBrain.Units;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
#if !DIGITALBRAIN_AOT
using DigitalBrain.Analyzers.Screens;
using DigitalBrain.Analyzers.Synapses;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
#endif

namespace DigitalBrain.Runtime.Synapses;

public sealed class SynapseCompiler
{
#if !DIGITALBRAIN_AOT
    private const int Capacity = 256;
    private const string GlobalUsingsPath = "GlobalUsings.cs";

    private const string GlobalUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using DigitalBrain;
        global using DigitalBrain.Rules;
        global using DigitalBrain.Time;
        global using DigitalBrain.UI;
        """;

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private static ImmutableArray<DiagnosticAnalyzer> GetDefaultAnalyzers()
        => RuntimeFeature.IsDynamicCodeSupported ? [.. AnalyzerSet.All, .. AnalyzerSet.Synapses] : [];
#endif

    private readonly ReferenceSet references;
#if !DIGITALBRAIN_AOT
    private readonly ImmutableArray<DiagnosticAnalyzer> analyzers;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SynapseBuild> cache = new(StringComparer.Ordinal);
    private int emits;
#endif

    private static readonly Lazy<SynapseCompiler> DefaultInstance = new(() => new SynapseCompiler(ReferenceSet.FromDefaultContext()));

    public static SynapseCompiler Default => DefaultInstance.Value;

    public string ContractAbiHash => references.ContractAbiHash;

    public SynapseCompiler(ReferenceSet references)
    {
        ArgumentNullException.ThrowIfNull(references);
        this.references = references;
#if !DIGITALBRAIN_AOT
        analyzers = GetDefaultAnalyzers();
#endif
    }

#if !DIGITALBRAIN_AOT
    internal SynapseCompiler(ReferenceSet references, IEnumerable<DiagnosticAnalyzer> extraAnalyzers, bool withoutBannedApis = false)
    {
        ArgumentNullException.ThrowIfNull(references);
        this.references = references;
        analyzers = RuntimeFeature.IsDynamicCodeSupported
            ? [.. GetDefaultAnalyzers().Where(analyzer => !withoutBannedApis || analyzer is not BannedApiAnalyzer), .. extraAnalyzers]
            : [];
    }
#endif

#if !DIGITALBRAIN_AOT
    internal int Emits => Volatile.Read(ref emits);
#else
    internal int Emits => 0;
#endif

    public SynapseBuild Compile(SynapseSource source)
    {
        try
        {
            return CompileAsync(source).Result;
        }
        catch (AggregateException error) when (error.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    public async Task<SynapseBuild> CompileAsync(SynapseSource source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var files = source.Files.OrderBy(file => file.Key, StringComparer.Ordinal).ToList();
        var contractAbiHash = references.ContractAbiHash;
        var hash = Hash(source.SourceKey, files, contractAbiHash);
        var assemblyName = $"synapse.{source.SourceKey}.{hash[..8]}";

#if DIGITALBRAIN_AOT
        await Task.CompletedTask.ConfigureAwait(false);
        return UnsupportedAotBuild(hash, assemblyName, contractAbiHash);
#else
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return UnsupportedAotBuild(hash, assemblyName, contractAbiHash);
        }

        if (cache.TryGetValue(hash, out var hit))
        {
            return hit;
        }

        return CheckOversizedSidecars(files, hash, assemblyName, contractAbiHash)
            ?? await CompileAndCacheAsync(files, hash, assemblyName, contractAbiHash, ct).ConfigureAwait(false);
#endif
    }

    public const int MaxSidecarChars = 256 * 1024;
    public const int MaxAssemblyBytes = 1024 * 1024;

    public static string? Verify(SynapseBuild build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return AllowedReferences.FirstDisallowed(build.Assembly) is { } disallowed
            ? $"'{disallowed}' is outside the surface a synapse assembly may reference"
            : null;
    }

    private static SynapseBuild UnsupportedAotBuild(string hash, string assemblyName, string contractAbiHash)
        => new(false, [new SynapseDiagnostic("", "DB0049", 0, "Runtime C# compilation is not supported in Native AOT Kernel; compile in the DevKit/Sandbox client")], [], [], hash, assemblyName, contractAbiHash);

#if !DIGITALBRAIN_AOT
    private static SynapseBuild? CheckOversizedSidecars(
        List<KeyValuePair<string, string>> files,
        string hash,
        string assemblyName,
        string contractAbiHash)
    {
        var oversized = files.Where(file => !IsCode(file.Key) && file.Value.Length > MaxSidecarChars).ToList();
        return oversized.Count == 0
            ? null
            : new SynapseBuild(
                false,
                [.. oversized.Select(file => new SynapseDiagnostic(file.Key, "DB0047", 0, $"'{file.Key}' is larger than {MaxSidecarChars} characters; a non-code file in a synapse source is capped"))],
                [], [], hash, assemblyName, contractAbiHash);
    }

    private async Task<SynapseBuild> CompileAndCacheAsync(
        List<KeyValuePair<string, string>> files,
        string hash,
        string assemblyName,
        string contractAbiHash,
        CancellationToken ct)
    {
        var compilation = CreateCompilation(files, assemblyName);
        var analyzed = await compilation.WithAnalyzers(analyzers).GetAllDiagnosticsAsync(ct).ConfigureAwait(false);
        if (analyzed.Any(IsError))
        {
            return new SynapseBuild(false, Map(analyzed), [], [], hash, assemblyName, contractAbiHash);
        }

        return EmitAndCache(compilation, analyzed, hash, assemblyName, contractAbiHash, ct);
    }

    private SynapseBuild EmitAndCache(
        CSharpCompilation compilation, ImmutableArray<Diagnostic> analyzed, string hash, string assemblyName, string contractAbiHash, CancellationToken ct)
    {
        using var peStream = new MemoryStream();
        using var pdbStream = new MemoryStream();
        var emitted = compilation.Emit(peStream, pdbStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb), cancellationToken: ct);
        var diagnostics = analyzed.Concat(emitted.Diagnostics).Distinct().ToList();
        if (!emitted.Success || diagnostics.Any(IsError))
        {
            return new SynapseBuild(false, Map(diagnostics), [], [], hash, assemblyName, contractAbiHash);
        }

        if (peStream.Length > MaxAssemblyBytes)
        {
            return new SynapseBuild(false, [new SynapseDiagnostic("", "DB0048", 0, $"Compiled assembly '{assemblyName}' is {peStream.Length} bytes, exceeding the {MaxAssemblyBytes}-byte cap")], [], [], hash, assemblyName, contractAbiHash);
        }

        _ = Interlocked.Increment(ref emits);
        var build = new SynapseBuild(true, Map(diagnostics), peStream.ToArray(), pdbStream.ToArray(), hash, assemblyName, contractAbiHash);
        if (cache.Count >= Capacity)
        {
            cache.Clear();
        }

        return cache.GetOrAdd(hash, build);
    }

    private CSharpCompilation CreateCompilation(List<KeyValuePair<string, string>> files, string assemblyName)
    {
        var trees = files
            .Where(file => IsCode(file.Key))
            .Select(file => CSharpSyntaxTree.ParseText(file.Value, ParseOptions, file.Key, Encoding.UTF8))
            .Append(CSharpSyntaxTree.ParseText(GlobalUsings, ParseOptions, GlobalUsingsPath, Encoding.UTF8));
        return CSharpCompilation.Create(
            assemblyName,
            trees,
            references.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, deterministic: true, allowUnsafe: false));
    }

    private static bool IsCode(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    private static bool IsError(Diagnostic diagnostic) => diagnostic.Severity == DiagnosticSeverity.Error || diagnostic.Id == "AD0001";

    private static List<SynapseDiagnostic> Map(IEnumerable<Diagnostic> diagnostics) =>
    [
        .. diagnostics.Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning || diagnostic.Id == "AD0001").Select(diagnostic =>
        {
            var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
            if (!diagnostic.Location.IsInSource)
            {
                return new SynapseDiagnostic("", diagnostic.Id, 0, message);
            }

            var span = diagnostic.Location.GetLineSpan();
            return new SynapseDiagnostic(span.Path, diagnostic.Id, span.StartLinePosition.Line + 1, message);
        }),
    ];
#endif

    private string Hash(string sourceKey, List<KeyValuePair<string, string>> files, string contractAbiHash)
    {
        var text = new StringBuilder(references.Fingerprint).Append('\0').Append(contractAbiHash).Append('\0').Append(sourceKey);
        foreach (var (path, content) in files)
        {
            _ = text.Append('\0').Append(path).Append('\0').Append(content);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
