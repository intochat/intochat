using DigitalBrain.Units;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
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

/// <summary>Compiles synapse source with every shipped DigitalBrain analyzer plus DB0041-DB0045; caches successful builds by hash.</summary>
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
        => RuntimeFeature.IsDynamicCodeSupported
            ? ImmutableArray.Create<DiagnosticAnalyzer>([.. AnalyzerSet.All, .. AnalyzerSet.Synapses])
            : ImmutableArray<DiagnosticAnalyzer>.Empty;
#endif

    private readonly ReferenceSet references;
#if !DIGITALBRAIN_AOT
    private readonly ImmutableArray<DiagnosticAnalyzer> analyzers;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SynapseBuild> cache = new(StringComparer.Ordinal);
#endif
#pragma warning disable CS0649
    private int emits;
#pragma warning restore CS0649

    private static readonly Lazy<SynapseCompiler> DefaultInstance = new(() => new SynapseCompiler(ReferenceSet.FromDefaultContext()));

    /// <summary>The shared process-wide compiler over <see cref="ReferenceSet.FromDefaultContext"/>.</summary>
    public static SynapseCompiler Default => DefaultInstance.Value;

    /// <summary>The contract ABI fingerprint this compiler compiles against.</summary>
    public string ContractAbiHash => references.ContractAbiHash;

    /// <summary>Creates a compiler over the given references.</summary>
    /// <param name="references">The references the source compiles against.</param>
    public SynapseCompiler(ReferenceSet references)
    {
        ArgumentNullException.ThrowIfNull(references);
        this.references = references;
#if !DIGITALBRAIN_AOT
        analyzers = GetDefaultAnalyzers();
#endif
    }

#if !DIGITALBRAIN_AOT
    // withoutBannedApis drops DB0045 so a test can emit a build that only the host's own banned-API check stands in front of.
    internal SynapseCompiler(ReferenceSet references, IEnumerable<DiagnosticAnalyzer> extraAnalyzers, bool withoutBannedApis = false)
    {
        ArgumentNullException.ThrowIfNull(references);
        this.references = references;
        analyzers = RuntimeFeature.IsDynamicCodeSupported
            ? [.. GetDefaultAnalyzers().Where(analyzer => !withoutBannedApis || analyzer is not BannedApiAnalyzer), .. extraAnalyzers]
            : ImmutableArray<DiagnosticAnalyzer>.Empty;
    }
#endif

    /// <summary>How many builds this compiler has emitted (cache hits do not count).</summary>
    internal int Emits => Volatile.Read(ref emits);

    /// <summary>Compiles the source, or returns the cached build for the same hash.</summary>
    /// <param name="source">The synapse source.</param>
    /// <returns>The build; <see cref="SynapseBuild.Success"/> is false when any error is reported.</returns>
    public SynapseBuild Compile(SynapseSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var files = source.Files.OrderBy(file => file.Key, StringComparer.Ordinal).ToList();
        var contractAbiHash = references.ContractAbiHash;
        var hash = Hash(source.SourceKey, files, contractAbiHash);
        var assemblyName = $"synapse.{source.SourceKey}.{hash[..8]}";

#if DIGITALBRAIN_AOT
        return new SynapseBuild(
            false,
            [new SynapseDiagnostic("", "DB0049", 0, "Runtime C# compilation is not supported in Native AOT Kernel; compile in the DevKit/Sandbox client")],
            [],
            [],
            hash,
            assemblyName,
            contractAbiHash);
#else
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return new SynapseBuild(
                false,
                [new SynapseDiagnostic("", "DB0049", 0, "Runtime C# compilation is not supported in Native AOT Kernel; compile in the DevKit/Sandbox client")],
                [],
                [],
                hash,
                assemblyName,
                contractAbiHash);
        }

        if (cache.TryGetValue(hash, out var hit))
        {
            return hit;
        }

        // Only .cs files compile; the rest (spec.md, scenarios.json) ride along in the source and its hash, size-capped.
        var oversized = files.Where(file => !IsCode(file.Key) && file.Value.Length > MaxSidecarChars).ToList();
        if (oversized.Count > 0)
        {
            return new SynapseBuild(
                false,
                [.. oversized.Select(file => new SynapseDiagnostic(file.Key, "DB0047", 0, $"'{file.Key}' is larger than {MaxSidecarChars} characters; a non-code file in a synapse source is capped"))],
                [],
                [],
                hash,
                assemblyName,
                contractAbiHash);
        }

        var trees = files
            .Where(file => IsCode(file.Key))
            .Select(file => CSharpSyntaxTree.ParseText(file.Value, ParseOptions, file.Key, Encoding.UTF8))
            .Append(CSharpSyntaxTree.ParseText(GlobalUsings, ParseOptions, GlobalUsingsPath, Encoding.UTF8));
        var compilation = CSharpCompilation.Create(
            assemblyName,
            trees,
            references.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, deterministic: true, allowUnsafe: false));

        var analyzed = compilation.WithAnalyzers(analyzers).GetAllDiagnosticsAsync().GetAwaiter().GetResult();
        if (analyzed.Any(IsError))
        {
            return new SynapseBuild(false, Map(analyzed), [], [], hash, assemblyName, contractAbiHash);
        }

        using var peStream = new MemoryStream();
        using var pdbStream = new MemoryStream();
        var emitted = compilation.Emit(peStream, pdbStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        var diagnostics = analyzed.Concat(emitted.Diagnostics).Distinct().ToList();
        if (!emitted.Success || diagnostics.Any(IsError))
        {
            return new SynapseBuild(false, Map(diagnostics), [], [], hash, assemblyName, contractAbiHash);
        }

        if (peStream.Length > MaxAssemblyBytes)
        {
            return new SynapseBuild(
                false,
                [new SynapseDiagnostic("", "DB0048", 0, $"Compiled assembly '{assemblyName}' is {peStream.Length} bytes, exceeding the {MaxAssemblyBytes}-byte cap")],
                [],
                [],
                hash,
                assemblyName,
                contractAbiHash);
        }

        Interlocked.Increment(ref emits);
        var build = new SynapseBuild(true, Map(diagnostics), peStream.ToArray(), pdbStream.ToArray(), hash, assemblyName, contractAbiHash);
        if (cache.Count >= Capacity)
        {
            cache.Clear();
        }

        return cache.GetOrAdd(hash, build);
#endif
    }

    /// <summary>The largest non-code file (in characters) a synapse source may carry beside its .cs files.</summary>
    public const int MaxSidecarChars = 256 * 1024;

    /// <summary>The largest compiled PE assembly (in bytes, <c>1 MiB</c>) a synapse build may emit.</summary>
    public const int MaxAssemblyBytes = 1024 * 1024;

#if !DIGITALBRAIN_AOT
    private static bool IsCode(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
#endif

    /// <summary>
    /// Checks a build against the host boundary without loading it: every type and member it references must be on the allow-list.
    /// The synapse host runs the same check on every deploy and restore.
    /// </summary>
    /// <param name="build">A successful build.</param>
    /// <returns>Why the build is refused, or null when it is inside the boundary.</returns>
    public static string? Verify(SynapseBuild build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return AllowedReferences.FirstDisallowed(build.Assembly) is { } disallowed
            ? $"'{disallowed}' is outside the surface a synapse assembly may reference"
            : null;
    }

    private string Hash(string sourceKey, List<KeyValuePair<string, string>> files, string contractAbiHash)
    {
        // The key names the assembly, and the contract ABI names the shape of what it compiled against: both are identity.
        var text = new StringBuilder(references.Fingerprint).Append('\0').Append(contractAbiHash).Append('\0').Append(sourceKey);
        foreach (var (path, content) in files)
        {
            text.Append('\0').Append(path).Append('\0').Append(content);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

#if !DIGITALBRAIN_AOT
    // AD0001 is a crashed analyzer: the source was not vetted, so it is refused like an error.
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
}
