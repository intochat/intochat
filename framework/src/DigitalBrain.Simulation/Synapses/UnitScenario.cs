using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Units;

namespace DigitalBrain.Testing.Synapses;

public static partial class UnitScenario
{
    private const string NoState = "no state";
    private static readonly BrainId Brain = NeuronId.Parse("scenario/x/y").Brain;

    public static async Task<ScenarioTranscript> Run(SynapseSource source, IReadOnlyList<ScenarioStep> steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(steps);

        var (aliases, prepFailure) = await CompileAndVerifyAsync(source).ConfigureAwait(false);
        if (prepFailure is not null) { return prepFailure; }

        await using var os = TestOS.Local();
        using var person = os.Edge.Enter(os.Edge.Person(Brain.Value, Brain.Value, Brain));
        _ = os.Register<ScenarioInput>();
        os.Confirmations.ApproveAll();

        var (consented, deployFailure) = await DeployScenarioAsync(os, source, ct).ConfigureAwait(false);
        if (deployFailure is not null) { return deployFailure; }

        var (events, failures) = await ExecuteStepsAsync(os, steps, ct).ConfigureAwait(false);
        var views = await CollectViewsAsync(os, aliases!).ConfigureAwait(false);
        return new ScenarioTranscript(failures.Count == 0, events, failures, consented!, views);
    }

    private static async Task<(IReadOnlyList<string>? Aliases, ScenarioTranscript? Failure)> CompileAndVerifyAsync(SynapseSource source)
    {
        var build = SynapseCompiler.Default.Compile(source);
        if (!build.Success)
        {
            return (null, Failed([.. build.Diagnostics.Select(d => $"compile {d.File}({d.Line}) {d.Id}: {d.Message}")]));
        }
        if (SynapseCompiler.Verify(build) is { } outside)
        {
            return (null, Failed([$"boundary: {outside}"]));
        }
        try { return (await StateAliases(build).ConfigureAwait(false), null); }
        catch (Exception e) when (e is InvalidOperationException or BadImageFormatException or TypeLoadException or System.Reflection.ReflectionTypeLoadException)
        {
            return (null, Failed([$"load {e.GetType().Name}: {e.Message}"]));
        }
    }

    private static async Task<(List<string>? Consented, ScenarioTranscript? Failure)> DeployScenarioAsync(TestOS os, SynapseSource source, CancellationToken ct)
    {
        var bindings = source.Bindings ?? new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var outcome = await os.Synapses.Deploy(Brain, source, bindings, ct).ConfigureAwait(false);
        await os.Idle().ConfigureAwait(false);
        if (outcome.Status != DeployStatus.Deployed)
        {
            return (null, Failed([$"deploy {outcome.Status}: {outcome.Reason}", .. outcome.Diagnostics.Select(d => $"deploy {d.File}({d.Line}) {d.Id}: {d.Message}")]));
        }
        var refused = outcome.Installs.Where(i => i.Value.Status == InstallStatus.Refused).Select(i => $"install {i.Key}: {i.Value.Reason}").ToList();
        if (refused.Count > 0) { return (null, Failed(refused)); }
        var consented = outcome.Installs.Values.Where(i => i.Status != InstallStatus.Refused && !string.IsNullOrEmpty(i.Sentence)).Select(i => i.Sentence).ToList();
        return (consented, null);
    }

    private static async Task<(List<ScenarioEvent> Events, List<string> Failures)> ExecuteStepsAsync(TestOS os, IReadOnlyList<ScenarioStep> steps, CancellationToken ct)
    {
        var journal = os.Journal(Brain);
        var position = (await journal.Read(long.MaxValue, 1, ct).ConfigureAwait(false)).Last;
        var seenFailures = os.Failures.Count;
        var events = new List<ScenarioEvent>();
        var failures = new List<string>();
        var input = os.Get<IScenarioInput>(NeuronId.Parse($"{Brain}/{ScenarioInput.Alias}/default"));
        var state = new StepWindow();

        for (var i = 0; i < steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var step = steps[i];
            if (step is Publish or Tick) { state.Reset(events.Count, failures.Count); }
            await ExecuteStepSafeAsync(os, input, step, i, events, failures, state, ct).ConfigureAwait(false);
            foreach (var error in os.Failures.Skip(seenFailures)) { failures.Add($"step {i} {step.GetType().Name}: {error.GetType().Name}: {error.Message}"); }
            seenFailures = os.Failures.Count;
            if (step is Publish or Tick) { state.StimulusFailureCount = failures.Count - state.StimulusFailureStart; }
            position = await Drain(journal, position, i, events, ct).ConfigureAwait(false);
        }
        return (events, failures);
    }

    private static async Task ExecuteStepSafeAsync(
        TestOS os, IScenarioInput input, ScenarioStep step, int index, List<ScenarioEvent> events, List<string> failures, StepWindow state, CancellationToken ct)
    {
        try { await ExecuteStepAsync(os, input, step, index, events, failures, state, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { failures.Add($"step {index} {step.GetType().Name}: {e.GetType().Name}: {e.Message}"); }
    }

    private static async Task ExecuteStepAsync(
        TestOS os, IScenarioInput input, ScenarioStep step, int index, List<ScenarioEvent> events, List<string> failures, StepWindow state, CancellationToken ct)
    {
        switch (step)
        {
            case Publish publish:
                using (os.Edge.EnterKernel(Brain)) { await input.Publish(publish.SignalAlias, publish.Payload).ConfigureAwait(false); }
                await os.Idle().ConfigureAwait(false);
                break;
            case Tick tick: await ExecuteTickAsync(os, tick, index, failures).ConfigureAwait(false); break;
            case ExpectState expect: await CheckExpectStateAsync(os, expect, index, failures, ct).ConfigureAwait(false); break;
            case ExpectSignal expect: CheckExpectSignal(expect, index, events, failures, state); break;
            case ExpectView expect: await CheckExpectViewAsync(os, expect, index, failures).ConfigureAwait(false); break;
            case ExpectNoSignal expect: CheckExpectNoSignal(expect, index, events, failures); break;
            case ExpectFailure expect: CheckExpectFailure(expect, index, events, failures, state); break;
            default: failures.Add($"step {index} {step.GetType().Name}: unknown step"); break;
        }
    }

    private static async Task ExecuteTickAsync(TestOS os, Tick tick, int index, List<string> failures)
    {
        var now = os.Clock.GetUtcNow();
        if (tick.At <= now) { failures.Add($"step {index} Tick: At is not after now ({tick.At:O} <= {now:O})"); return; }
        os.Clock.Advance(tick.At - now);
        await os.Idle().ConfigureAwait(false);
    }

    private static ScenarioTranscript Failed(List<string> failures) => new(false, [], failures.Count == 0 ? ["failed"] : failures, [], []);

    private static Task<IReadOnlyList<string>> StateAliases(SynapseBuild build)
    {
        var loader = new UnitLoader();
        var image = new BuildImage(new BuildRef("scenario", build.Hash), build.AssemblyName, build.Assembly, build.Symbols, build.ContractAbiHash);
        using var handle = loader.Acquire(image);
        return Task.FromResult<IReadOnlyList<string>>([.. handle.Catalog.States.Keys]);
    }

    private static async Task<long> Drain(TestJournal journal, long position, int step, List<ScenarioEvent> events, CancellationToken ct)
    {
        while (true)
        {
            var page = await journal.Read(position, SignalPage.MaxLimit, ct).ConfigureAwait(false);
            if (page.Signals.Count == 0) { return Math.Max(position, page.Last); }
            foreach (var signal in page.Signals) { events.Add(new ScenarioEvent(step, signal)); }
            position = page.Signals[^1].Sequence;
        }
    }
}
