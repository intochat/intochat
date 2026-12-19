using System.Diagnostics;

namespace DigitalBrain.Testing.Scenarios;

public static class ScenarioRunner
{
    public static async Task<RunVerdict> Run(UiScenario scenario, IScenarioDriver driver, IRun run, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(driver);
        ArgumentNullException.ThrowIfNull(run);
        await run.Start(scenario.Name, driver.Name).ConfigureAwait(false);
        var verdict = new RunVerdict(true);
        for (var index = 0; index < scenario.Steps.Count; index++)
        {
            var failure = await RunStepAsync(scenario.Name, index, scenario.Steps[index], driver, run, ct).ConfigureAwait(false);
            if (failure.Failure is null) { continue; }
            verdict = new RunVerdict(false, index, failure.Failure, failure.Evidence);
            break;
        }
        await run.Finish(verdict).ConfigureAwait(false);
        return verdict;
    }

    private static async Task<(string? Failure, string? Evidence)> RunStepAsync(
        string scenarioName, int index, ScenarioStep step, IScenarioDriver driver, IRun run, CancellationToken ct)
    {
        var (failure, shown) = await ExecuteStepAsync(scenarioName, index, step, driver, ct).ConfigureAwait(false);
        var evidence = await Evidence(driver, index, ct).ConfigureAwait(false);
        var outcome = failure is null ? (step is Act ? "acted" : "held") : "failed: " + failure;
        await run.Step(index, step, outcome, shown, evidence).ConfigureAwait(false);
        return (failure, evidence);
    }

    private static async Task<(string? Failure, string? Shown)> ExecuteStepAsync(
        string scenarioName, int index, ScenarioStep step, IScenarioDriver driver, CancellationToken ct)
    {
        try
        {
            return await Take(step, driver, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            Trace.TraceWarning($"Scenario {scenarioName} step {index}: the {driver.Name} driver threw {error}");
            return ($"{step.Target}: the {driver.Name} driver failed: {error.GetType().Name}: {error.Message}", null);
        }
    }

    private static async Task<(string? Failure, string? Shown)> Take(ScenarioStep step, IScenarioDriver driver, CancellationToken ct)
    {
        switch (step)
        {
            case Act act:
                await driver.Act(act, ct).ConfigureAwait(false);
                return (null, null);
            case Expect expect:
                var shown = await driver.Read(expect.Target, ct).ConfigureAwait(false);
                return (shown.Contains(expect.Contains, StringComparison.Ordinal)
                    ? null
                    : $"{expect.Target}: expected \"{expect.Contains}\" but it shows \"{Clip(shown)}\"", Clip(shown));
            case ExpectShown shownStep:
                return await ReadShownAsync(shownStep, driver, ct).ConfigureAwait(false);
            default:
                return ($"{step.Target}: unknown step {step.GetType().Name}", null);
        }
    }

    private static async Task<(string? Failure, string? Shown)> ReadShownAsync(ExpectShown shownStep, IScenarioDriver driver, CancellationToken ct)
    {
        try
        {
            return (null, Clip(await driver.Read(shownStep.Target, ct).ConfigureAwait(false)));
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            Trace.TraceWarning($"The {driver.Name} driver shows no {shownStep.Target}: {error}");
            return ($"{shownStep.Target}: expected it to be shown but the {driver.Name} driver found none: {error.Message}", null);
        }
    }

    private static async Task<string?> Evidence(IScenarioDriver driver, int index, CancellationToken ct)
    {
        try { return await driver.Evidence(index, ct).ConfigureAwait(false); }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            Trace.TraceWarning($"The {driver.Name} driver captured no evidence at step {index}: {error}");
            return null;
        }
    }

    private static string Clip(string text) => text.Length <= 200 ? text : text[..200] + "...";
}
