using DigitalBrain.Neurons;

namespace DigitalBrain.Testing.Scenarios;

[Signal("test.run.started")]
public sealed record RunStarted(string Scenario, string Driver) : Signal;

[Signal("test.run.step")]
public sealed record StepTaken(int Index, ScenarioStep Step, string Outcome, string? Shown = null, string? EvidenceRef = null) : Signal;

[Signal("test.run.finished")]
public sealed record RunFinished(RunVerdict Verdict) : Signal;

public sealed record ScenarioRunState(string Scenario, string Driver, int Steps, RunVerdict? Verdict)
{
    public ScenarioRunState() : this("", "", 0, null) { }
}

public interface IRun
{
    Task Start(string scenario, string driver);

    Task Step(int index, ScenarioStep step, string outcome, string? shown, string? evidenceRef);

    Task Finish(RunVerdict verdict);

    Task<ScenarioRunState> Read();
}

[Neuron("test.run")]
public sealed class RunNeuron : Neuron<ScenarioRunState>, IRun
{
    public Task Start(string scenario, string driver)
        => Save(new ScenarioRunState(scenario, driver, 0, null), [new RunStarted(scenario, driver)]);

    public Task Step(int index, ScenarioStep step, string outcome, string? shown, string? evidenceRef)
        => Save(State with { Steps = State.Steps + 1 }, [new StepTaken(index, step, outcome, shown, evidenceRef)]);

    public Task Finish(RunVerdict verdict)
        => Save(State with { Verdict = verdict }, [new RunFinished(verdict)]);

    public Task<ScenarioRunState> Read() => Task.FromResult(State);
}
