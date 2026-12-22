using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;
using Reqnroll;

namespace IntoChat.SkillVerifier.Testing.Bdd;

public sealed class InMemoryFeatureRunner
{
    private readonly List<Action<TestHostOptions>> _optionConfigurators = [];
    private readonly List<Type> _bindingTypes = [];
    private readonly List<RegisteredStep> _customSteps = [];

    public InMemoryFeatureRunner() => RegisterBindingType(typeof(CoreBrainSteps));

    public InMemoryFeatureRunner ConfigureTestOS(Action<TestHostOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _optionConfigurators.Add(configure);
        return this;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "BDD step binding classes are preserved by AotPreservationGenerator or executed on JIT test hosts.")]
    public InMemoryFeatureRunner RegisterBindings(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        foreach (var type in assembly.GetTypes())
        {
            if (type is { IsClass: true, IsAbstract: false } && type.IsDefined(typeof(BindingAttribute), inherit: false))
            {
                RegisterBindingType(type);
            }
        }
        return this;
    }

    public InMemoryFeatureRunner RegisterBinding<TBinding>() where TBinding : class => RegisterBindingType(typeof(TBinding));

    public InMemoryFeatureRunner RegisterBindingType(Type bindingType)
    {
        ArgumentNullException.ThrowIfNull(bindingType);
        if (!_bindingTypes.Contains(bindingType)) { _bindingTypes.Add(bindingType); }
        return this;
    }

    public InMemoryFeatureRunner RegisterGiven(string pattern, Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
        => RegisterStep(GherkinStepKind.Given, pattern, handler);

    public InMemoryFeatureRunner RegisterWhen(string pattern, Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
        => RegisterStep(GherkinStepKind.When, pattern, handler);

    public InMemoryFeatureRunner RegisterThen(string pattern, Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
        => RegisterStep(GherkinStepKind.Then, pattern, handler);

    public static GherkinFeature Parse(string featureText) => GherkinFeatureParser.Parse(featureText);

    public Task<FeatureRunResult> RunAsync(string featureText, CancellationToken ct = default) => RunAsync(Parse(featureText), ct);

    public async Task<FeatureRunResult> RunAsync(GherkinFeature feature, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ct.ThrowIfCancellationRequested();

        var discovered = BddBindingInvoker.DiscoverBindingMetadata(_bindingTypes);
        var scenarioResults = new List<ScenarioRunResult>(feature.Scenarios.Count);
        foreach (var scenario in feature.Scenarios)
        {
            ct.ThrowIfCancellationRequested();
            scenarioResults.Add(await RunScenarioAsync(scenario, discovered, ct).ConfigureAwait(false));
        }

        return new FeatureRunResult(feature.Name, scenarioResults.All(static s => s.Passed), scenarioResults);
    }

    private InMemoryFeatureRunner RegisterStep(
        GherkinStepKind kind, string pattern, Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(handler);
        _customSteps.Add(new RegisteredStep(kind, BddBindingInvoker.CompilePattern(pattern), handler));
        return this;
    }

    private async Task<ScenarioRunResult> RunScenarioAsync(
        GherkinScenario scenario, BddBindingInvoker.BindingCatalog catalog, CancellationToken ct)
    {
        var totalStopwatch = Stopwatch.StartNew();
        await using var context = CreateContext();
        var instances = new Dictionary<Type, object>();
        var stepResults = new List<StepRunResult>(scenario.Steps.Count);
        string? scenarioFailure = null;
        var passed = true;

        try
        {
            await RunBeforeHooksAsync(catalog.BeforeScenarioHooks, context, instances).ConfigureAwait(false);
            (passed, scenarioFailure) = await RunStepsAsync(scenario.Steps, context, catalog, instances, stepResults, ct).ConfigureAwait(false);
        }
        finally
        {
            var journaled = await ReadSignalsBestEffortAsync(context, ct).ConfigureAwait(false);
            (passed, scenarioFailure) = await RunAfterHooksAsync(catalog.AfterScenarioHooks, context, instances, passed, scenarioFailure, ct).ConfigureAwait(false);
            context.Items["__journaled__"] = journaled;
        }

        var signals = context.Items.TryGetValue("__journaled__", out var obj) ? obj as IReadOnlyList<string> ?? [] : [];
        return new ScenarioRunResult(scenario.Name, passed, stepResults, totalStopwatch.Elapsed, scenarioFailure, signals);
    }

    private TestOsBddContext CreateContext()
    {
        var context = new TestOsBddContext();
        foreach (var configurator in _optionConfigurators) { context.ConfigureOptions(configurator); }
        return context;
    }

    private static async Task RunBeforeHooksAsync(
        IReadOnlyList<BddBindingInvoker.HookBinding> hooks, TestOsBddContext context, Dictionary<Type, object> instances)
    {
        foreach (var hook in hooks) { await BddBindingInvoker.InvokeHookAsync(hook, context, instances).ConfigureAwait(false); }
    }

    private async Task<(bool Passed, string? Failure)> RunStepsAsync(
        IReadOnlyList<GherkinStep> steps,
        TestOsBddContext context,
        BddBindingInvoker.BindingCatalog catalog,
        Dictionary<Type, object> instances,
        List<StepRunResult> stepResults,
        CancellationToken ct)
    {
        foreach (var step in steps)
        {
            ct.ThrowIfCancellationRequested();
            var stepWatch = Stopwatch.StartNew();
            try
            {
                await ExecuteStepAsync(step, context, catalog, instances, ct).ConfigureAwait(false);
                stepResults.Add(new StepRunResult(step, Passed: true, stepWatch.Elapsed));
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                stepResults.Add(new StepRunResult(step, Passed: false, stepWatch.Elapsed, error.Message));
                return (false, $"Line {step.LineNumber} ({step.Keyword} {step.Text}): {error.Message}");
            }
        }
        return (true, null);
    }

    private static async Task<IReadOnlyList<string>> ReadSignalsBestEffortAsync(TestOsBddContext context, CancellationToken ct)
    {
        try
        {
            return (await context.ReadJournaledSignalsAsync(ct: ct).ConfigureAwait(false))
                .Select(static s => TestOsBddContext.SignalAliasOf(s.Signal))
                .ToArray();
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return []; }
    }

    private static async Task<(bool Passed, string? Failure)> RunAfterHooksAsync(
        IReadOnlyList<BddBindingInvoker.HookBinding> hooks,
        TestOsBddContext context,
        Dictionary<Type, object> instances,
        bool passed,
        string? scenarioFailure,
        CancellationToken ct)
    {
        foreach (var hook in hooks)
        {
            try { await BddBindingInvoker.InvokeHookAsync(hook, context, instances).ConfigureAwait(false); }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                if (passed)
                {
                    passed = false;
                    scenarioFailure = $"AfterScenario hook failed: {error.Message}";
                }
            }
        }
        return (passed, scenarioFailure);
    }

    private async Task ExecuteStepAsync(
        GherkinStep step, TestOsBddContext context, BddBindingInvoker.BindingCatalog catalog, Dictionary<Type, object> instances, CancellationToken ct)
    {
        if (await TryExecuteCustomStepAsync(step, context, ct).ConfigureAwait(false)) { return; }

        foreach (var binding in catalog.Steps)
        {
            if (binding.Kind is { } kind && kind != step.Kind) { continue; }
            var match = binding.Regex.Match(step.Text);
            if (!match.Success) { continue; }

            var instance = BddBindingInvoker.ResolveBindingInstance(binding.DeclaringType, context, instances);
            var args = BddBindingInvoker.BindParameters(binding.Method, match, step, ct);
            await BddBindingInvoker.InvokeMethodAsync(instance, binding.Method, args).ConfigureAwait(false);
            return;
        }

        throw new InvalidOperationException($"No step binding matched '{step.Keyword} {step.Text}' (line {step.LineNumber}).");
    }

    private async Task<bool> TryExecuteCustomStepAsync(GherkinStep step, TestOsBddContext context, CancellationToken ct)
    {
        foreach (var custom in _customSteps)
        {
            if (custom.Kind != step.Kind) { continue; }
            var match = custom.Regex.Match(step.Text);
            if (!match.Success) { continue; }

            var captures = new string[match.Groups.Count - 1];
            for (var i = 1; i < match.Groups.Count; i++) { captures[i - 1] = match.Groups[i].Value; }
            if (step.DocString is not null) { context.Items["__last_docstring__"] = step.DocString; }
            else { context.Items.Remove("__last_docstring__"); }

            await custom.Handler(context, captures, ct).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    private sealed record RegisteredStep(
        GherkinStepKind Kind, Regex Regex, Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> Handler);
}
