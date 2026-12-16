using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using DigitalBrain;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Tests.E2E.Support;

internal static class InProcessRoslynSandboxSupport
{
    public static void Install(IServiceCollection services)
    {
        var compiler = InProcessRoslynCompiler.Shared;
        var bridge = new InProcessRoslynSandboxBridge(compiler);
        IBehaviorScriptCompiler.TestDefault = compiler;
        IRoslynSandboxBridge.TestDefault = bridge;
        services.RemoveAll<IBehaviorScriptCompiler>();
        services.AddSingleton<IBehaviorScriptCompiler>(compiler);
        services.RemoveAll<IRoslynSandboxBridge>();
        services.AddSingleton<IRoslynSandboxBridge>(bridge);
    }
}

internal sealed partial class InProcessRoslynCompiler : IBehaviorScriptCompiler
{
    public static readonly InProcessRoslynCompiler Shared = new();

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private const string GlobalUsingsSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using DigitalBrain;
        global using static DigitalBrainScriptBootstrap;
        """;

    private const string ScriptGlobalsSource = """
        public static class DigitalBrainScriptBootstrap
        {
            private static readonly System.Threading.AsyncLocal<(DigitalBrain.IBrain? Brain, System.Threading.CancellationToken Ct)> Ambient = new();
            public static DigitalBrain.IBrain brain => Ambient.Value.Brain ?? throw new System.InvalidOperationException("No ambient IBrain is bound.");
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

    private static readonly SyntaxTree GlobalUsingsTree = CSharpSyntaxTree.ParseText(GlobalUsingsSource, ParseOptions, "BehaviorGlobalUsings.g.cs", Encoding.UTF8);
    private static readonly SyntaxTree ScriptGlobalsTree = CSharpSyntaxTree.ParseText(ScriptGlobalsSource, ParseOptions, "DigitalBrainScriptBootstrap.g.cs", Encoding.UTF8);
    private static readonly Lazy<IReadOnlyList<MetadataReference>> AdmittedRefs = new(BuildAdmittedReferences);
    private readonly ConcurrentDictionary<string, BehaviorScriptCompilation> _cache = new(StringComparer.Ordinal);

    public Task<BehaviorScriptCompilation> CompileBehaviorScriptAsync(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var source = csharpSource ?? string.Empty;
        var sha = BehaviorScriptCompilation.ComputeSha256(source);
        if (_cache.TryGetValue(sha, out var cached))
        {
            return Task.FromResult(cached);
        }

        var safeId = new string([.. (scriptId ?? "script").Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_')]);
        var scriptTree = CSharpSyntaxTree.ParseText(source, ParseOptions, $"{safeId}.cs", Encoding.UTF8, ct);
        var compilation = CSharpCompilation.Create(
            assemblyName: $"IntoChat.Script.{sha[..12]}",
            syntaxTrees: [GlobalUsingsTree, ScriptGlobalsTree, scriptTree],
            references: AdmittedRefs.Value,
            options: new CSharpCompilationOptions(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Release));

        using var peStream = new MemoryStream();
        var emit = compilation.Emit(peStream, cancellationToken: ct);
        var errors = emit.Diagnostics
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString())
            .ToArray();

        var bytes = emit.Success ? peStream.ToArray() : [];
        if (emit.Success)
        {
            var peFindings = PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(bytes);
            if (peFindings.Length > 0)
            {
                errors = [.. peFindings];
            }
        }

        var subscribedSignals = BrainOnSignalRegex()
            .Matches(source)
            .Select(static m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var contracts = new SortedSet<string>(StringComparer.Ordinal);
        if (source.Contains("IDocumentationEntity", StringComparison.Ordinal))
        {
            contracts.Add("entity.docs.official");
        }
        if (source.Contains("ISourceControlEntity", StringComparison.Ordinal))
        {
            contracts.Add("entity.vcs");
        }
        if (source.Contains("IRasterCanvasEntity", StringComparison.Ordinal))
        {
            contracts.Add("entity.canvas.raster");
        }

        var succeeded = emit.Success && errors.Length == 0;
        var caps = new BehaviorCapabilities(scriptId ?? "script", sha, [.. contracts], subscribedSignals, [], succeeded, errors);
        var result = new BehaviorScriptCompilation(succeeded, bytes, [], caps, errors);
        if (succeeded)
        {
            _cache[sha] = result;
        }

        return Task.FromResult(result);
    }

    public Task<CompiledAppPackage> CompilePackageAsync(AppPackage package, CancellationToken ct = default)
        => Task.FromResult(new CompiledAppPackage(true, [], package, []));

    private static IReadOnlyList<MetadataReference> BuildAdmittedReferences()
    {
        _ = typeof(IDecisionGate).Assembly;
        _ = typeof(ISourceControlEntity).Assembly;
        _ = typeof(IBrain).Assembly;
        _ = typeof(IBehaviorHost).Assembly;
        _ = typeof(DigitalBrain.Graph.KnotModality).Assembly;

        var byName = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (!string.IsNullOrWhiteSpace(name) && SandboxAdmittedReferences.IsAssemblyAllowed(name) && File.Exists(path) && !byName.ContainsKey(name))
                {
                    byName[name] = MetadataReference.CreateFromFile(path);
                }
            }
        }

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.IsDynamic || string.IsNullOrWhiteSpace(asm.Location))
            {
                continue;
            }
            var name = asm.GetName().Name;
            if (name is not null && SandboxAdmittedReferences.IsAssemblyAllowed(name) && !byName.ContainsKey(name))
            {
                byName[name] = MetadataReference.CreateFromFile(asm.Location);
            }
        }

        return [.. byName.Values];
    }

    [GeneratedRegex(@"Brain\.On<\s*([A-Za-z0-9_.]+)\s*>")]
    private static partial Regex BrainOnSignalRegex();
}

internal sealed partial class InProcessRoslynSandboxBridge(InProcessRoslynCompiler compiler) : IRoslynSandboxBridge
{
    public Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
        string operation,
        TRequest request,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
        => throw new NotSupportedException($"Roslyn operation '{operation}' not needed in in-process E2E Roslyn sandbox bridge.");

    public async Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
    {
        var source = string.Join("\n", request.Files.Select(static f => f.Code));
        var compiled = await compiler.CompileBehaviorScriptAsync(request.ScriptId, source, ct).ConfigureAwait(false);
        return new CompileScriptWireResponse(
            compiled.Succeeded,
            compiled.Capabilities.Sha256,
            compiled.AssemblyBytes.Length > 0 ? Convert.ToBase64String(compiled.AssemblyBytes) : null,
            compiled.Capabilities.ScopedContracts,
            compiled.Capabilities.SubscribedSignals,
            compiled.Capabilities.PersonOnlyCalls,
            compiled.Errors);
    }

    public async Task<VerifySkillWireResponse> VerifySkillAsync(VerifySkillWireRequest request, CancellationToken ct = default)
    {
        var compiled = await compiler.CompileBehaviorScriptAsync(request.ScriptId, request.CSharpSource, ct).ConfigureAwait(false);
        var scenarioMatches = ScenarioLineRegex().Matches(request.FeatureText ?? string.Empty);
        var scenarios = scenarioMatches
            .Select(m => new VerifySkillScenarioWire(
                m.Groups[1].Value.Trim(),
                compiled.Succeeded,
                0.5,
                compiled.Succeeded ? null : string.Join("; ", compiled.Errors),
                [new VerifySkillStepWire("Then", "script is valid", 1, compiled.Succeeded, 0.5)],
                compiled.Capabilities.SubscribedSignals))
            .ToArray();

        var total = scenarios.Length;
        var passed = compiled.Succeeded ? total : 0;
        return new VerifySkillWireResponse(
            request.ScriptId,
            request.ScriptId,
            compiled.Succeeded && total > 0,
            total,
            passed,
            total - passed,
            0.5,
            compiled.Succeeded ? $"Verified {passed}/{total} BDD scenarios in-process." : string.Join("; ", compiled.Errors),
            scenarios);
    }

    [GeneratedRegex(@"^\s*Scenario(?:\s+Outline)?\s*:\s*(.+)$", RegexOptions.Multiline)]
    private static partial Regex ScenarioLineRegex();
}
