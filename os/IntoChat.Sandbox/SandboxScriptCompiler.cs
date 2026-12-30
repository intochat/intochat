using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Sandbox.Wire;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.Sandbox;

/// <summary>
/// Ephemeral Roslyn compiler for <c>/compiler/compile</c>, <c>/rules/evaluate</c>, and <c>/skills/verify</c>.
/// Resolves admitted metadata references strictly from the trusted Sandbox base directory.
/// </summary>
public sealed class SandboxScriptCompiler
{
    public const int MaxAssemblyBytes = 1024 * 1024;

    private static readonly Lazy<MetadataReference[]> TrustedReferences = new(BuildTrustedReferences);

    public CompileScriptWireResponse Compile(CompileScriptWireRequest request)
    {
        if (request.Files is null || request.Files.Length == 0)
        {
            return new CompileScriptWireResponse(false, string.Empty, null, [], [], [], ["No source files supplied."]);
        }

        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var trees = request.Files
            .Select(f =>
            {
                var parsed = CSharpSyntaxTree.ParseText(f.Code ?? string.Empty, parseOptions, path: f.Path ?? "script.cs");
                return !request.IsPackage && request.Files.Length == 1
                    ? SandboxTopLevelScriptRewriter.WrapIfTopLevel(parsed, parseOptions)
                    : parsed;
            })
            .ToArray();

        var compilation = CSharpCompilation.Create(
            assemblyName: SanitizeAssemblyName(request.ScriptId),
            syntaxTrees: trees,
            references: TrustedReferences.Value,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: false,
                optimizationLevel: OptimizationLevel.Release));

        var inspection = BehaviorScriptSemanticInspector.Inspect(compilation);
        if (inspection.Errors.Length > 0)
        {
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: string.Empty,
                AssemblyBase64: null,
                ScopedContracts: inspection.ScopedContracts,
                SubscribedSignals: inspection.SubscribedSignals,
                PersonOnlyCalls: inspection.PersonOnlyCalls,
                Errors: inspection.Errors);
        }

        using var peStream = new MemoryStream();
        var emitResult = compilation.Emit(peStream);
        if (!emitResult.Success)
        {
            var diagnostics = emitResult.Diagnostics
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Select(static d => d.ToString())
                .ToArray();
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: string.Empty,
                AssemblyBase64: null,
                ScopedContracts: inspection.ScopedContracts,
                SubscribedSignals: inspection.SubscribedSignals,
                PersonOnlyCalls: inspection.PersonOnlyCalls,
                Errors: diagnostics);
        }

        var peBytes = peStream.ToArray();
        if (peBytes.Length > MaxAssemblyBytes)
        {
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: string.Empty,
                AssemblyBase64: null,
                ScopedContracts: inspection.ScopedContracts,
                SubscribedSignals: inspection.SubscribedSignals,
                PersonOnlyCalls: inspection.PersonOnlyCalls,
                Errors: [$"Compiled assembly is {peBytes.Length} bytes, exceeding the {MaxAssemblyBytes}-byte (1 MiB) cap."]);
        }

        var peErrors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        if (peErrors.Length > 0)
        {
            return new CompileScriptWireResponse(
                Succeeded: false,
                Sha256: string.Empty,
                AssemblyBase64: null,
                ScopedContracts: inspection.ScopedContracts,
                SubscribedSignals: inspection.SubscribedSignals,
                PersonOnlyCalls: inspection.PersonOnlyCalls,
                Errors: peErrors);
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(peBytes));
        return new CompileScriptWireResponse(
            Succeeded: true,
            Sha256: sha256,
            AssemblyBase64: Convert.ToBase64String(peBytes),
            ScopedContracts: inspection.ScopedContracts,
            SubscribedSignals: inspection.SubscribedSignals,
            PersonOnlyCalls: inspection.PersonOnlyCalls,
            Errors: []);
    }

    public EvaluateRuleWireResponse EvaluateRule(EvaluateRuleWireRequest request)
    {
        var sw = Stopwatch.StartNew();
        var wrappedSource = $$"""
            using System;
            using System.Collections.Generic;
            namespace IntoChat.Sandbox.Rules;
            public static class RuleEntry
            {
                public static object? Evaluate(IReadOnlyDictionary<string, string> ctx, string? utterance)
                {
                    return ({{request.CSharpExpressionSource}});
                }
            }
            """;

        var compile = Compile(new CompileScriptWireRequest(
            ScriptId: $"rule_{request.RuleId}",
            Files: [new SourceFileEntry("rule.cs", wrappedSource)],
            IsPackage: false));

        if (!compile.Succeeded || string.IsNullOrEmpty(compile.AssemblyBase64))
        {
            sw.Stop();
            return new EvaluateRuleWireResponse(
                Succeeded: false,
                Abstained: true,
                CompiledSha256: compile.Sha256,
                ResultValueJson: null,
                ResponseText: null,
                PlannedCalls: [],
                ElapsedMicroseconds: (long)(sw.Elapsed.TotalMilliseconds * 1000),
                AllocatedBytes: 0,
                Errors: compile.Errors);
        }

        var peBytes = Convert.FromBase64String(compile.AssemblyBase64);
        var peErrors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        if (peErrors.Length > 0)
        {
            sw.Stop();
            return new EvaluateRuleWireResponse(
                Succeeded: false,
                Abstained: true,
                CompiledSha256: compile.Sha256,
                ResultValueJson: null,
                ResponseText: null,
                PlannedCalls: [],
                ElapsedMicroseconds: (long)(sw.Elapsed.TotalMilliseconds * 1000),
                AllocatedBytes: 0,
                Errors: peErrors);
        }

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var alc = new BehaviorAlc($"rule-{request.RuleId}");
        try
        {
            using var ms = new MemoryStream(peBytes, writable: false);
            var asm = alc.LoadFromStream(ms);
            var type = asm.GetType("IntoChat.Sandbox.Rules.RuleEntry");
            var method = type?.GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static);
            var result = method?.Invoke(null, [request.ContextBindings ?? new Dictionary<string, string>(), request.Utterance]);
            var allocated = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - allocBefore);
            sw.Stop();

            if (request.MaxAllocatedBytes > 0 && allocated > request.MaxAllocatedBytes)
            {
                return new EvaluateRuleWireResponse(
                    Succeeded: false,
                    Abstained: true,
                    CompiledSha256: compile.Sha256,
                    ResultValueJson: null,
                    ResponseText: null,
                    PlannedCalls: [],
                    ElapsedMicroseconds: (long)(sw.Elapsed.TotalMilliseconds * 1000),
                    AllocatedBytes: allocated,
                    Errors: [$"Rule evaluation allocated {allocated} bytes, exceeding cap {request.MaxAllocatedBytes}."]);
            }

            var text = result?.ToString();
            var json = System.Text.Json.JsonSerializer.Serialize(text);
            return new EvaluateRuleWireResponse(
                Succeeded: true,
                Abstained: result is null,
                CompiledSha256: compile.Sha256,
                ResultValueJson: json,
                ResponseText: text,
                PlannedCalls: [],
                ElapsedMicroseconds: (long)(sw.Elapsed.TotalMilliseconds * 1000),
                AllocatedBytes: allocated,
                Errors: []);
        }
        finally
        {
            alc.Unload();
        }
    }

    public VerifySkillWireResponse VerifySkill(VerifySkillWireRequest request)
    {
        var sw = Stopwatch.StartNew();
        var compile = Compile(new CompileScriptWireRequest(
            ScriptId: request.ScriptId,
            Files: [new SourceFileEntry($"{request.ScriptId}.cs", request.CSharpSource ?? string.Empty)],
            IsPackage: false));

        sw.Stop();
        if (!compile.Succeeded || string.IsNullOrEmpty(compile.AssemblyBase64))
        {
            var failedScenario = new VerifySkillScenarioWire(
                ScenarioName: "Compile",
                Passed: false,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                FailureMessage: string.Join("; ", compile.Errors),
                Steps: [],
                CausalTrace: compile.Errors);
            return new VerifySkillWireResponse(
                ScriptId: request.ScriptId,
                FeatureName: request.ScriptId,
                Passed: false,
                TotalCount: 1,
                PassedCount: 0,
                FailedCount: 1,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                Summary: $"Compilation failed: {failedScenario.FailureMessage}",
                Scenarios: [failedScenario]);
        }

        var peBytes = Convert.FromBase64String(compile.AssemblyBase64);
        var peErrors = PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(peBytes);
        if (peErrors.Length > 0)
        {
            var failedScenario = new VerifySkillScenarioWire(
                ScenarioName: "VerifyPeSurface",
                Passed: false,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                FailureMessage: string.Join("; ", peErrors),
                Steps: [],
                CausalTrace: peErrors);
            return new VerifySkillWireResponse(
                ScriptId: request.ScriptId,
                FeatureName: request.ScriptId,
                Passed: false,
                TotalCount: 1,
                PassedCount: 0,
                FailedCount: 1,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                Summary: $"PE verification failed: {failedScenario.FailureMessage}",
                Scenarios: [failedScenario]);
        }

        return GherkinBddRunner.Run(
            request.ScriptId,
            peBytes,
            request.FeatureText,
            compile.Sha256);
    }

    private static string SanitizeAssemblyName(string scriptId)
    {
        var sb = new StringBuilder("IntoChat.Behavior.");
        foreach (var ch in scriptId ?? "script")
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch is '_' or '.' ? ch : '_');
        }

        return sb.ToString();
    }

    private static MetadataReference[] BuildTrustedReferences()
    {
        var refs = new List<MetadataReference>();
        var trustedDir = AppContext.BaseDirectory;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string path)
        {
            if (File.Exists(path) && seen.Add(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        // Core BCL from trusted runtime directory
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string[] coreBcl =
        [
            "System.Private.CoreLib.dll",
            "System.Runtime.dll",
            "System.Collections.dll",
            "System.Collections.Concurrent.dll",
            "System.Collections.Immutable.dll",
            "System.Linq.dll",
            "System.Memory.dll",
            "System.Text.Json.dll",
            "System.Text.RegularExpressions.dll",
            "System.Threading.dll",
            "System.Threading.Tasks.dll",
            "netstandard.dll",
        ];
        foreach (var dll in coreBcl)
        {
            TryAdd(Path.Combine(runtimeDir, dll));
        }

        // Admitted SDK & *.Contracts strictly from the trusted Sandbox base directory
        string[] sdkDlls =
        [
            "DigitalBrain.dll",
            "Orleans.Core.Abstractions.dll",
            "IntoChat.dll",
            "IntoChat.Sdk.Orleans.dll",
            "IntoChat.Sdk.Secrets.dll",
            "IntoChat.Sdk.Connectors.dll",
            "IntoChat.Sdk.Settings.dll",
            "IntoChat.Sdk.Identity.dll",
            "IntoChat.Sdk.Cloud.dll",
            "IntoChat.Sdk.UI.dll",
            "IntoChat.Sdk.AI.dll",
            "IntoChat.Sdk.Storage.dll",
            "IntoChat.Sdk.Data.dll",
            "IntoChat.Sdk.Memory.dll",
            "IntoChat.Sdk.Tools.dll",
            "IntoChat.Sdk.Sandbox.dll",
            "Microsoft.Extensions.Logging.Abstractions.dll",
        ];
        foreach (var dll in sdkDlls)
        {
            TryAdd(Path.Combine(trustedDir, dll));
        }

        if (Directory.Exists(trustedDir))
        {
            foreach (var resolvedRefPath in ResolveAdmittedSoftwareReferencePaths(trustedDir))
            {
                TryAdd(resolvedRefPath);
            }
        }

        return [.. refs];
    }

    public static IReadOnlyList<string> ResolveAdmittedSoftwareReferencePaths(string trustedDir)
    {
        if (!Directory.Exists(trustedDir))
        {
            return [];
        }

        var result = new List<string>();
        var refDir = Path.Combine(trustedDir, "ref");
        foreach (var dllPath in Directory.EnumerateFiles(trustedDir, "*.dll", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileNameWithoutExtension(dllPath);
            if (!PeAssemblyVerifier.IsTrustedAdmittedContractAssembly(name, trustedDir))
            {
                continue;
            }

            // Prefer metadata-only Reference Assembly (ref/<Name>.dll) for Roslyn compile-time references.
            var refPath = Path.Combine(refDir, Path.GetFileName(dllPath));
            result.Add(File.Exists(refPath) ? refPath : dllPath);
        }

        return result;
    }
}
