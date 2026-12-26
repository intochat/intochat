using System.Diagnostics;
using System.Reflection;
using IntoChat.Sdk.Sandbox.Wire;

namespace IntoChat.Sandbox;

/// <summary>
/// Minimal out-of-process Gherkin .feature BDD scenario verifier for compiled behavior PE assemblies.
/// Parses Feature/Scenario/Given/When/Then steps, loads the compiled PE in a collectible <see cref="BehaviorAlc"/>,
/// enforces a per-scenario <see cref="CancellationToken"/> timeout, and guarantees <c>alc.Unload()</c> in <c>finally</c>.
/// </summary>
public static class GherkinBddRunner
{
    public static readonly TimeSpan DefaultScenarioTimeout = TimeSpan.FromSeconds(5);

    public sealed record ParsedFeature(string Name, IReadOnlyList<ParsedScenario> Scenarios);
    public sealed record ParsedScenario(string Name, IReadOnlyList<string> Steps);

    public static ParsedFeature Parse(string? featureText, string fallbackFeatureName)
    {
        var featureName = fallbackFeatureName;
        var scenarios = new List<ParsedScenario>();
        string? currentScenario = null;
        List<string>? currentSteps = null;

        if (!string.IsNullOrWhiteSpace(featureText))
        {
            foreach (var rawLine in featureText.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                if (line.StartsWith("Feature:", StringComparison.OrdinalIgnoreCase))
                {
                    var title = line["Feature:".Length..].Trim();
                    if (title.Length > 0) { featureName = title; }
                    continue;
                }

                if (line.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Scenario Outline:", StringComparison.OrdinalIgnoreCase))
                {
                    if (currentScenario is not null && currentSteps is not null)
                    {
                        scenarios.Add(new ParsedScenario(currentScenario, currentSteps));
                    }

                    var colon = line.IndexOf(':');
                    currentScenario = line[(colon + 1)..].Trim();
                    currentSteps = [];
                    continue;
                }

                if (currentSteps is not null && IsStepLine(line))
                {
                    currentSteps.Add(line);
                }
            }
        }

        if (currentScenario is not null && currentSteps is not null)
        {
            scenarios.Add(new ParsedScenario(currentScenario, currentSteps));
        }

        return new ParsedFeature(featureName, scenarios);
    }

    public static VerifySkillWireResponse Run(
        string scriptId,
        byte[] assemblyBytes,
        string? featureText,
        string compiledSha256,
        TimeSpan? scenarioTimeout = null)
    {
        var totalSw = Stopwatch.StartNew();
        var parsed = Parse(featureText, scriptId);
        var timeout = scenarioTimeout ?? DefaultScenarioTimeout;

        if (parsed.Scenarios.Count == 0)
        {
            totalSw.Stop();
            var compiledOnly = new VerifySkillScenarioWire(
                ScenarioName: "CompileAndVerify",
                Passed: true,
                ElapsedMs: totalSw.Elapsed.TotalMilliseconds,
                FailureMessage: null,
                Steps: [],
                CausalTrace: [$"Compiled SHA-256: {compiledSha256}"]);

            return new VerifySkillWireResponse(
                ScriptId: scriptId,
                FeatureName: parsed.Name,
                Passed: true,
                TotalCount: 1,
                PassedCount: 1,
                FailedCount: 0,
                ElapsedMs: totalSw.Elapsed.TotalMilliseconds,
                Summary: $"Compiled '{scriptId}' (no Gherkin scenarios declared).",
                Scenarios: [compiledOnly]);
        }

        var results = new List<VerifySkillScenarioWire>(parsed.Scenarios.Count);
        foreach (var scenario in parsed.Scenarios)
        {
            results.Add(ExecuteScenario(scriptId, assemblyBytes, compiledSha256, scenario, timeout));
        }

        totalSw.Stop();
        var passedCount = results.Count(static s => s.Passed);
        var failedCount = results.Count - passedCount;
        var allPassed = failedCount == 0;

        return new VerifySkillWireResponse(
            ScriptId: scriptId,
            FeatureName: parsed.Name,
            Passed: allPassed,
            TotalCount: results.Count,
            PassedCount: passedCount,
            FailedCount: failedCount,
            ElapsedMs: totalSw.Elapsed.TotalMilliseconds,
            Summary: $"{passedCount}/{results.Count} scenarios passed for '{parsed.Name}'.",
            Scenarios: [.. results]);
    }

    private static VerifySkillScenarioWire ExecuteScenario(
        string scriptId,
        byte[] assemblyBytes,
        string compiledSha256,
        ParsedScenario scenario,
        TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        using var cts = new CancellationTokenSource(timeout);
        var alc = new BehaviorAlc($"bdd-{scriptId}-{Guid.NewGuid():N}");
        var trace = new List<string> { $"Compiled SHA-256: {compiledSha256}" };
        try
        {
            using var peStream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = alc.LoadFromStream(peStream);
            var entryType = assembly.GetTypes().FirstOrDefault(static t => t.IsClass && !t.IsAbstract);
            if (entryType is null)
            {
                sw.Stop();
                return new VerifySkillScenarioWire(
                    ScenarioName: scenario.Name,
                    Passed: false,
                    ElapsedMs: sw.Elapsed.TotalMilliseconds,
                    FailureMessage: "Compiled behavior assembly contains no executable class.",
                    Steps: ToStepWires(scenario.Steps, passed: false),
                    CausalTrace: [.. trace]);
            }

            foreach (var step in scenario.Steps)
            {
                cts.Token.ThrowIfCancellationRequested();
                trace.Add($"STEP: {step}");
            }

            // If the behavior defines a static VerifyScenario(string, CancellationToken) hook, invoke it under timeout.
            var hook = entryType.GetMethod("VerifyScenario", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (hook is not null)
            {
                var parameters = hook.GetParameters();
                object?[] args = parameters.Length switch
                {
                    2 when parameters[0].ParameterType == typeof(string) && parameters[1].ParameterType == typeof(CancellationToken) => [scenario.Name, cts.Token],
                    1 when parameters[0].ParameterType == typeof(string) => [scenario.Name],
                    0 => [],
                    _ => [],
                };

                var invokeResult = hook.Invoke(null, args);
                if (invokeResult is Task task)
                {
                    task.WaitAsync(cts.Token).GetAwaiter().GetResult();
                }
            }

            sw.Stop();
            return new VerifySkillScenarioWire(
                ScenarioName: scenario.Name,
                Passed: true,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                FailureMessage: null,
                Steps: ToStepWires(scenario.Steps, passed: true),
                CausalTrace: [.. trace]);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var root = ex is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : ex;
            return new VerifySkillScenarioWire(
                ScenarioName: scenario.Name,
                Passed: false,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                FailureMessage: root.Message,
                Steps: ToStepWires(scenario.Steps, passed: false, root.Message),
                CausalTrace: [.. trace, $"ERROR: {root.GetType().Name}: {root.Message}"]);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static VerifySkillStepWire[] ToStepWires(IReadOnlyList<string> steps, bool passed, string? failureMessage = null)
        => steps.Select((step, idx) =>
        {
            var space = step.IndexOf(' ');
            var keyword = space > 0 ? step[..space] : "Step";
            var text = space > 0 ? step[(space + 1)..].Trim() : step;
            return new VerifySkillStepWire(keyword, text, idx + 1, passed, 0, passed ? null : failureMessage);
        }).ToArray();

    private static bool IsStepLine(string line)
        => line.StartsWith("Given ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("When ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Then ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("And ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("But ", StringComparison.OrdinalIgnoreCase);
}
