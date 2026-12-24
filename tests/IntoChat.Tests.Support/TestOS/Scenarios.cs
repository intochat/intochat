using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.UI;

namespace IntoChat.Testing.Scenarios
{
    internal static class RunNeuronBridgeRegistration
    {
#pragma warning disable CA2255
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Register()
        {
            ContractGrainBridge.Register<IRun>("test.run", null, static (_, _) => new RunNeuron());
        }
    }
    public sealed record UiScenario(string Name, string AppId, IReadOnlyList<ScenarioStep> Steps);

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "step")]
    [JsonDerivedType(typeof(Act), "act")]
    [JsonDerivedType(typeof(Expect), "expect")]
    [JsonDerivedType(typeof(ExpectShown), "expectShown")]
    public abstract record ScenarioStep(string Target);

    public sealed record Act(string Target, string Signal, JsonElement? Args = null) : ScenarioStep(Target);

    public sealed record Expect(string Target, string Contains) : ScenarioStep(Target);

    public sealed record ExpectShown(string Target) : ScenarioStep(Target);

    public sealed record RunVerdict(bool Passed, int? FailedStep = null, string? Reason = null, string? EvidenceRef = null);

    public sealed record StepTaken(int Index, ScenarioStep Step, string Outcome, string? Shown = null, string? EvidenceRef = null) : Signal;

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

    [IntoChat.Neurons.Neuron("test.run")]
    public sealed class RunNeuron : AggregateGrainBase<ScenarioRunState>, IRun
    {
        public Task Start(string scenario, string driver)
            => Store(new ScenarioRunState(scenario, driver, 0, null));

        public Task Step(int index, ScenarioStep step, string outcome, string? shown, string? evidenceRef)
            => Save(State with { Steps = State.Steps + 1 }, [new StepTaken(index, step, outcome, shown, evidenceRef)]);

        public Task Finish(RunVerdict verdict)
            => Store(State with { Verdict = verdict });

        public Task<ScenarioRunState> Read() => Task.FromResult(State);
    }

    public interface IScenarioDriver
    {
        string Name { get; }
        Task Act(Act step, CancellationToken ct);
        Task<string> Read(string target, CancellationToken ct);
        Task<string?> Evidence(int stepIndex, CancellationToken ct);
    }

    public static class ScenarioJson
    {
        private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Web) { WriteIndented = true };

        public static string Write(IReadOnlyList<UiScenario> scenarios)
            => JsonSerializer.Serialize(scenarios, Options).ReplaceLineEndings("\n") + "\n";

        public static IReadOnlyList<UiScenario> Read(string json)
            => JsonSerializer.Deserialize<UiScenario[]>(json, Options) ?? [];
    }

    public static class ScenarioRunner
    {
        public static async Task<RunVerdict> Run(UiScenario scenario, IScenarioDriver driver, IRun run, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(scenario);
            ArgumentNullException.ThrowIfNull(driver);
            ArgumentNullException.ThrowIfNull(run);
            await run.Start(scenario.Name, driver.Name);
            var verdict = new RunVerdict(true);
            for (var index = 0; index < scenario.Steps.Count; index++)
            {
                var step = scenario.Steps[index];
                string? failure = null;
                string? shown = null;
                try
                {
                    switch (step)
                    {
                        case Act act:
                            await driver.Act(act, ct);
                            break;
                        case Expect expect:
                            shown = await driver.Read(expect.Target, ct);
                            if (!shown.Contains(expect.Contains, StringComparison.Ordinal))
                            {
                                failure = $"Expected '{expect.Contains}' in '{expect.Target}'.";
                            }
                            break;
                        case ExpectShown expectShown:
                            shown = await driver.Read(expectShown.Target, ct);
                            if (string.IsNullOrWhiteSpace(shown))
                            {
                                failure = $"Expected '{expectShown.Target}' to be shown.";
                            }
                            break;
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    failure = ex.Message;
                }

                var evidence = await driver.Evidence(index, ct);
                var outcome = failure is null ? (step is Act ? "acted" : "held") : "failed: " + failure;
                await run.Step(index, step, outcome, shown, evidence);
                if (failure is not null)
                {
                    verdict = new RunVerdict(false, index, failure, evidence);
                    break;
                }
            }

            await run.Finish(verdict);
            return verdict;
        }
    }
}

namespace IntoChat.Testing.Conformance
{
    public abstract class ConformanceHarness<TSubject> : IAsyncDisposable
    {
        protected const int Timeout = 30_000;
        private TSubject? _subject;
        private bool _opened;

        protected abstract Task<TSubject> ConnectSubject(CancellationToken ct);

        protected async Task<(TSubject Subject, CancellationToken Ct)> Open(CancellationToken ct = default)
        {
            if (!_opened)
            {
                _subject = await ConnectSubject(ct);
                _opened = true;
            }
            return (_subject!, ct);
        }

        public virtual async ValueTask DisposeAsync()
        {
            if (_subject is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync();
            }
            else if (_subject is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
