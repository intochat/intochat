using System.Diagnostics;
using System.Globalization;
using IntoChat.SkillVerifier.Testing.Bdd;
using IntoChat.Apps.Creator;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Sandbox.Wire;

namespace IntoChat.SkillVerifier;

internal static class SkillVerifierEngine
{
    public static async Task<VerifySkillWireResponse> VerifyAsync(
        VerifySkillWireRequest request,
        IRoslynSandboxBridge? roslynBridge = null,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ScriptId);

        var scriptId = request.ScriptId.Trim();
        var csharpSource = request.CSharpSource ?? string.Empty;
        var capabilities = InspectCapabilities(scriptId, csharpSource, request.SubscribedSignals);
        var totalWatch = Stopwatch.StartNew();
        var parsed = ParseFeature(request.FeatureText);

        if (parsed.Scenarios.Count == 0)
        {
            return MissingScenariosResponse(scriptId, parsed.Name, totalWatch);
        }

        if (!capabilities.IsValid)
        {
            return InvalidCapabilitiesResponse(scriptId, parsed, capabilities, totalWatch);
        }

        var runner = SkillScenarioSteps.BuildRunner(scriptId, csharpSource, capabilities, logger, roslynBridge);
        var runResult = await runner.RunAsync(parsed, ct).ConfigureAwait(false);
        totalWatch.Stop();
        return BuildSuccessResponse(scriptId, runResult, totalWatch);
    }

    private static BehaviorCapabilities InspectCapabilities(
        string scriptId,
        string csharpSource,
        string[]? suppliedSignals)
    {
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(scriptId, csharpSource);
        var sha = CreatorBehaviorCatalog.ComputeSha256(csharpSource);
        var isValid = !string.IsNullOrWhiteSpace(csharpSource);
        var signals = suppliedSignals is { Length: > 0 } supplied ? supplied : [.. summary.Triggers];
        return new BehaviorCapabilities(
            scriptId,
            sha,
            [.. summary.Capabilities],
            signals,
            [],
            isValid,
            isValid ? [] : ["Behavior script source cannot be empty."]);
    }

    private static GherkinFeature ParseFeature(string? featureText)
        => string.IsNullOrWhiteSpace(featureText)
            ? new GherkinFeature("Untitled Feature", [], [])
            : InMemoryFeatureRunner.Parse(featureText);

    private static VerifySkillWireResponse MissingScenariosResponse(string scriptId, string featureName, Stopwatch watch)
    {
        watch.Stop();
        const string error = "No Gherkin Scenario blocks were found in the .feature specification.";
        var elapsed = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        var synthetic = new VerifySkillScenarioWire(
            "Specification validation",
            Passed: false,
            ElapsedMs: elapsed,
            FailureMessage: error,
            Steps: [new VerifySkillStepWire("Given", "a valid .feature specification", 1, false, 0, error)],
            CausalTrace: []);
        return new VerifySkillWireResponse(scriptId, featureName, false, 1, 0, 1, elapsed, $"âœ— Specification validation ({error})", [synthetic]);
    }

    private static VerifySkillWireResponse InvalidCapabilitiesResponse(
        string scriptId,
        GherkinFeature parsed,
        BehaviorCapabilities capabilities,
        Stopwatch watch)
    {
        watch.Stop();
        var compileFailure = capabilities.ValidationErrors.Length > 0
            ? string.Join("; ", capabilities.ValidationErrors)
            : "Behavior script failed Roslyn/sandbox compilation.";
        var failedScenarios = parsed.Scenarios.Select(sc => new VerifySkillScenarioWire(
            sc.Name,
            Passed: false,
            ElapsedMs: 0,
            FailureMessage: compileFailure,
            Steps: [.. sc.Steps.Select(s => new VerifySkillStepWire(s.Keyword, s.Text, s.LineNumber, false, 0, compileFailure))],
            CausalTrace: [])).ToArray();
        return new VerifySkillWireResponse(
            scriptId,
            parsed.Name,
            Passed: false,
            TotalCount: failedScenarios.Length,
            PassedCount: 0,
            FailedCount: failedScenarios.Length,
            ElapsedMs: Math.Round(watch.Elapsed.TotalMilliseconds, 2),
            Summary: string.Join('\n', failedScenarios.Select(s => $"âœ— {s.ScenarioName}: {s.FailureMessage}")),
            Scenarios: failedScenarios);
    }

    private static VerifySkillWireResponse BuildSuccessResponse(string scriptId, FeatureRunResult runResult, Stopwatch watch)
    {
        var scenarios = runResult.Scenarios.Select(ToScenarioWire).ToArray();
        var passedCount = scenarios.Count(static s => s.Passed);
        var summary = string.Join('\n', scenarios.Select(r => r.Passed
            ? string.Create(CultureInfo.InvariantCulture, $"âœ“ {r.ScenarioName} ({r.ElapsedMs:0.0}ms)")
            : string.Create(CultureInfo.InvariantCulture, $"âœ— {r.ScenarioName}: {r.FailureMessage}")));
        return new VerifySkillWireResponse(
            ScriptId: scriptId,
            FeatureName: runResult.FeatureName,
            Passed: runResult.Passed,
            TotalCount: scenarios.Length,
            PassedCount: passedCount,
            FailedCount: scenarios.Length - passedCount,
            ElapsedMs: Math.Round(watch.Elapsed.TotalMilliseconds, 2),
            Summary: summary,
            Scenarios: scenarios);
    }

    private static VerifySkillScenarioWire ToScenarioWire(ScenarioRunResult sc)
    {
        var steps = sc.Steps.Select(step => new VerifySkillStepWire(
            step.Step.Keyword,
            step.Step.Text,
            step.Step.LineNumber,
            step.Passed,
            Math.Round(step.Elapsed.TotalMilliseconds, 2),
            step.FailureMessage)).ToArray();
        var trace = sc.JournaledSignals is { Count: > 0 } journaled
            ? journaled.Select(static s => $"signal:{s}").ToArray()
            : [];
        return new VerifySkillScenarioWire(sc.ScenarioName, sc.Passed, Math.Round(sc.Elapsed.TotalMilliseconds, 2), sc.FailureMessage, steps, trace);
    }
}
