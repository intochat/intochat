using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using Reqnroll;

namespace DigitalBrain.Testing.Bdd;

/// <summary>The Gherkin keyword of a parsed step.</summary>
public enum GherkinStepKind
{
    /// <summary>A <c>Given</c> precondition step.</summary>
    Given = 0,

    /// <summary>A <c>When</c> action step.</summary>
    When = 1,

    /// <summary>A <c>Then</c> assertion step.</summary>
    Then = 2,
}

/// <summary>A parsed Gherkin data table attached to a step.</summary>
public sealed class GherkinDataTable
{
    /// <summary>Initializes a new data table from parsed rows.</summary>
    /// <param name="rows">The parsed cell rows.</param>
    public GherkinDataTable(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        Rows = rows ?? throw new ArgumentNullException(nameof(rows));
    }

    /// <summary>All rows in the table, including the header row at index 0 when present.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }
}

/// <summary>A single parsed Gherkin step.</summary>
public sealed record GherkinStep(
    GherkinStepKind Kind,
    string Keyword,
    string Text,
    int LineNumber,
    string? DocString = null,
    GherkinDataTable? Table = null);

/// <summary>A parsed Gherkin scenario (expanded when originating from a <c>Scenario Outline</c>).</summary>
public sealed record GherkinScenario(
    string Name,
    IReadOnlyList<string> Tags,
    IReadOnlyList<GherkinStep> Steps);

/// <summary>A parsed Gherkin feature document.</summary>
public sealed record GherkinFeature(
    string Name,
    IReadOnlyList<string> Tags,
    IReadOnlyList<GherkinScenario> Scenarios);

/// <summary>The execution outcome of a single Gherkin step.</summary>
public sealed record StepRunResult(
    GherkinStep Step,
    bool Passed,
    TimeSpan Elapsed,
    string? FailureMessage = null);

/// <summary>The execution outcome of a single Gherkin scenario.</summary>
public sealed record ScenarioRunResult(
    string ScenarioName,
    bool Passed,
    IReadOnlyList<StepRunResult> Steps,
    TimeSpan Elapsed,
    string? FailureMessage = null,
    IReadOnlyList<string>? JournaledSignals = null);

/// <summary>The aggregate execution outcome of a full Gherkin feature.</summary>
public sealed record FeatureRunResult(
    string FeatureName,
    bool Passed,
    IReadOnlyList<ScenarioRunResult> Scenarios);

/// <summary>
/// Lightweight in-memory Gherkin <c>.feature</c> parser and step runner for executing dynamic feature text
/// against <see cref="TestOS"/> and Reqnroll <c>[Binding]</c> classes at runtime without MSBuild.
/// </summary>
public sealed partial class InMemoryFeatureRunner
{
    private readonly List<Action<TestOSOptions>> _optionConfigurators = [];
    private readonly List<Type> _bindingTypes = [];
    private readonly List<RegisteredStep> _customSteps = [];

    /// <summary>Initializes a new runner with <see cref="CoreBrainSteps"/> pre-registered.</summary>
    public InMemoryFeatureRunner()
    {
        RegisterBindingType(typeof(CoreBrainSteps));
    }

    /// <summary>Registers a <see cref="TestOSOptions"/> configurator applied to each scenario run.</summary>
    /// <param name="configure">The options callback.</param>
    public InMemoryFeatureRunner ConfigureTestOS(Action<TestOSOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _optionConfigurators.Add(configure);
        return this;
    }

    /// <summary>Discovers and registers all public Reqnroll <c>[Binding]</c> classes in <paramref name="assembly"/>.</summary>
    /// <param name="assembly">The assembly to scan for <see cref="BindingAttribute"/> types.</param>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "BDD step binding classes are preserved by AotPreservationGenerator or executed on JIT test hosts.")]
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

    /// <summary>Registers a specific Reqnroll <c>[Binding]</c> class with the runner.</summary>
    /// <typeparam name="TBinding">The binding class type.</typeparam>
    public InMemoryFeatureRunner RegisterBinding<TBinding>() where TBinding : class => RegisterBindingType(typeof(TBinding));

    /// <summary>Registers a specific Reqnroll <c>[Binding]</c> class with the runner.</summary>
    /// <param name="bindingType">The binding class type.</param>
    public InMemoryFeatureRunner RegisterBindingType(Type bindingType)
    {
        ArgumentNullException.ThrowIfNull(bindingType);
        if (!_bindingTypes.Contains(bindingType))
        {
            _bindingTypes.Add(bindingType);
        }

        return this;
    }

    /// <summary>Registers an inline <c>Given</c> step handler.</summary>
    /// <param name="pattern">Regex or Cucumber expression pattern.</param>
    /// <param name="handler">Async handler receiving context, captured groups, and cancellation token.</param>
    public InMemoryFeatureRunner RegisterGiven(
        string pattern,
        Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
        => RegisterStep(GherkinStepKind.Given, pattern, handler);

    /// <summary>Registers an inline <c>When</c> step handler.</summary>
    /// <param name="pattern">Regex or Cucumber expression pattern.</param>
    /// <param name="handler">Async handler receiving context, captured groups, and cancellation token.</param>
    public InMemoryFeatureRunner RegisterWhen(
        string pattern,
        Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
        => RegisterStep(GherkinStepKind.When, pattern, handler);

    /// <summary>Registers an inline <c>Then</c> step handler.</summary>
    /// <param name="pattern">Regex or Cucumber expression pattern.</param>
    /// <param name="handler">Async handler receiving context, captured groups, and cancellation token.</param>
    public InMemoryFeatureRunner RegisterThen(
        string pattern,
        Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
        => RegisterStep(GherkinStepKind.Then, pattern, handler);

    /// <summary>Parses raw Gherkin <c>.feature</c> text into a <see cref="GherkinFeature"/> model.</summary>
    /// <param name="featureText">The raw Gherkin feature text.</param>
    public static GherkinFeature Parse(string featureText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(featureText);

        var lines = featureText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var featureName = "Untitled Feature";
        var featureTags = new List<string>();
        var pendingTags = new List<string>();
        var backgroundSteps = new List<GherkinStep>();
        var scenarios = new List<GherkinScenario>();

        SectionState section = SectionState.Header;
        var currentScenarioName = string.Empty;
        var currentScenarioTags = new List<string>();
        var currentSteps = new List<GherkinStep>();
        var currentExamples = new List<IReadOnlyList<string>>();
        var currentStepKind = GherkinStepKind.Given;
        var inExamples = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var rawLine = lines[i];
            var trimmed = rawLine.Trim();

            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (trimmed.StartsWith('@'))
            {
                foreach (var token in trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token.StartsWith('@') && token.Length > 1)
                    {
                        pendingTags.Add(token[1..]);
                    }
                }
                continue;
            }

            if (TryAfterPrefix(trimmed, "Feature:", out var parsedFeatureName))
            {
                featureName = parsedFeatureName;
                featureTags.AddRange(pendingTags);
                pendingTags.Clear();
                continue;
            }

            if (TryAfterPrefix(trimmed, "Background:", out _))
            {
                FlushScenario(
                    section,
                    currentScenarioName,
                    currentScenarioTags,
                    backgroundSteps,
                    currentSteps,
                    currentExamples,
                    scenarios);
                currentSteps.Clear();
                currentExamples.Clear();
                pendingTags.Clear();
                inExamples = false;
                section = SectionState.Background;
                currentStepKind = GherkinStepKind.Given;
                continue;
            }

            if (TryAfterPrefix(trimmed, "Scenario Outline:", out var outlineName)
                || TryAfterPrefix(trimmed, "Scenario Template:", out outlineName))
            {
                FlushScenario(
                    section,
                    currentScenarioName,
                    currentScenarioTags,
                    backgroundSteps,
                    currentSteps,
                    currentExamples,
                    scenarios);
                currentScenarioName = outlineName;
                currentScenarioTags = [.. featureTags, .. pendingTags];
                pendingTags.Clear();
                currentSteps = [];
                currentExamples = [];
                inExamples = false;
                section = SectionState.ScenarioOutline;
                currentStepKind = GherkinStepKind.Given;
                continue;
            }

            if (TryAfterPrefix(trimmed, "Scenario:", out var scenarioName)
                || TryAfterPrefix(trimmed, "Example:", out scenarioName))
            {
                FlushScenario(
                    section,
                    currentScenarioName,
                    currentScenarioTags,
                    backgroundSteps,
                    currentSteps,
                    currentExamples,
                    scenarios);
                currentScenarioName = scenarioName;
                currentScenarioTags = [.. featureTags, .. pendingTags];
                pendingTags.Clear();
                currentSteps = [];
                currentExamples = [];
                inExamples = false;
                section = SectionState.Scenario;
                currentStepKind = GherkinStepKind.Given;
                continue;
            }

            if (TryAfterPrefix(trimmed, "Examples:", out _)
                || TryAfterPrefix(trimmed, "Scenarios:", out _))
            {
                inExamples = true;
                pendingTags.Clear();
                continue;
            }

            if (trimmed.StartsWith('|'))
            {
                var row = ParseTableRow(trimmed);
                if (inExamples)
                {
                    currentExamples.Add(row);
                }
                else
                {
                    var targetList = section == SectionState.Background ? backgroundSteps : currentSteps;
                    if (targetList.Count > 0)
                    {
                        var last = targetList[^1];
                        var rows = last.Table is null
                            ? new List<IReadOnlyList<string>> { row }
                            : [.. last.Table.Rows, row];
                        targetList[^1] = last with { Table = new GherkinDataTable(rows) };
                    }
                }
                continue;
            }

            if (trimmed.StartsWith("\"\"\"", StringComparison.Ordinal))
            {
                var doc = new StringBuilder();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith("\"\"\"", StringComparison.Ordinal))
                {
                    if (doc.Length > 0)
                    {
                        doc.Append('\n');
                    }
                    doc.Append(lines[i]);
                    i++;
                }

                var targetList = section == SectionState.Background ? backgroundSteps : currentSteps;
                if (targetList.Count > 0)
                {
                    targetList[^1] = targetList[^1] with { DocString = doc.ToString() };
                }
                continue;
            }

            if (TryParseStepLine(trimmed, currentStepKind, out var keyword, out var kind, out var stepText))
            {
                inExamples = false;
                currentStepKind = kind;
                var step = new GherkinStep(kind, keyword, stepText, lineNumber);
                if (section == SectionState.Background)
                {
                    backgroundSteps.Add(step);
                }
                else if (section is SectionState.Scenario or SectionState.ScenarioOutline)
                {
                    currentSteps.Add(step);
                }
            }
        }

        FlushScenario(
            section,
            currentScenarioName,
            currentScenarioTags,
            backgroundSteps,
            currentSteps,
            currentExamples,
            scenarios);

        return new GherkinFeature(featureName, featureTags, scenarios);
    }

    /// <summary>Parses and runs every scenario in <paramref name="featureText"/>.</summary>
    /// <param name="featureText">The raw Gherkin feature text.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task<FeatureRunResult> RunAsync(string featureText, CancellationToken ct = default)
        => RunAsync(Parse(featureText), ct);

    /// <summary>Runs every scenario in <paramref name="feature"/>.</summary>
    /// <param name="feature">The parsed feature document.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<FeatureRunResult> RunAsync(GherkinFeature feature, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ct.ThrowIfCancellationRequested();

        var discovered = DiscoverBindingMetadata();
        var scenarioResults = new List<ScenarioRunResult>(feature.Scenarios.Count);

        foreach (var scenario in feature.Scenarios)
        {
            ct.ThrowIfCancellationRequested();
            var result = await RunScenarioAsync(scenario, discovered, ct).ConfigureAwait(false);
            scenarioResults.Add(result);
        }

        var passed = scenarioResults.All(static s => s.Passed);
        return new FeatureRunResult(feature.Name, passed, scenarioResults);
    }

    private InMemoryFeatureRunner RegisterStep(
        GherkinStepKind kind,
        string pattern,
        Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(handler);
        _customSteps.Add(new RegisteredStep(kind, CompilePattern(pattern), handler));
        return this;
    }

    private async Task<ScenarioRunResult> RunScenarioAsync(
        GherkinScenario scenario,
        BindingCatalog catalog,
        CancellationToken ct)
    {
        var totalStopwatch = Stopwatch.StartNew();
        await using var context = new TestOsBddContext();
        foreach (var configurator in _optionConfigurators)
        {
            context.ConfigureOptions(configurator);
        }

        var instances = new Dictionary<Type, object>();
        var stepResults = new List<StepRunResult>(scenario.Steps.Count);
        string? scenarioFailure = null;
        var passed = true;

        IReadOnlyList<string> journaled = [];
        try
        {
            foreach (var hook in catalog.BeforeScenarioHooks)
            {
                await InvokeHookAsync(hook, context, instances).ConfigureAwait(false);
            }

            foreach (var step in scenario.Steps)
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
                    passed = false;
                    scenarioFailure = $"Line {step.LineNumber} ({step.Keyword} {step.Text}): {error.Message}";
                    stepResults.Add(new StepRunResult(step, Passed: false, stepWatch.Elapsed, error.Message));
                    break;
                }
            }
        }
        finally
        {
            try
            {
                journaled = (await context.ReadJournaledSignalsAsync(ct: ct).ConfigureAwait(false))
                    .Select(static s => TestOsBddContext.SignalAliasOf(s.Signal))
                    .ToArray();
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                journaled = [];
            }

            foreach (var hook in catalog.AfterScenarioHooks)
            {
                try
                {
                    await InvokeHookAsync(hook, context, instances).ConfigureAwait(false);
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    if (passed)
                    {
                        passed = false;
                        scenarioFailure = $"AfterScenario hook failed: {error.Message}";
                    }
                }
            }
        }

        return new ScenarioRunResult(
            scenario.Name,
            passed,
            stepResults,
            totalStopwatch.Elapsed,
            scenarioFailure,
            journaled);
    }

    private async Task ExecuteStepAsync(
        GherkinStep step,
        TestOsBddContext context,
        BindingCatalog catalog,
        Dictionary<Type, object> instances,
        CancellationToken ct)
    {
        foreach (var custom in _customSteps)
        {
            if (custom.Kind != step.Kind)
            {
                continue;
            }

            var match = custom.Regex.Match(step.Text);
            if (!match.Success)
            {
                continue;
            }

            var captures = new string[match.Groups.Count - 1];
            for (var i = 1; i < match.Groups.Count; i++)
            {
                captures[i - 1] = match.Groups[i].Value;
            }

            if (step.DocString is not null)
            {
                context.Items["__last_docstring__"] = step.DocString;
            }
            else
            {
                context.Items.Remove("__last_docstring__");
            }

            await custom.Handler(context, captures, ct).ConfigureAwait(false);
            return;
        }

        foreach (var binding in catalog.Steps)
        {
            if (binding.Kind is { } kind && kind != step.Kind)
            {
                continue;
            }

            var match = binding.Regex.Match(step.Text);
            if (!match.Success)
            {
                continue;
            }

            var instance = ResolveBindingInstance(binding.DeclaringType, context, instances);
            var args = BindParameters(binding.Method, match, step, ct);
            await InvokeMethodAsync(instance, binding.Method, args).ConfigureAwait(false);
            return;
        }

        throw new InvalidOperationException(
            $"No step binding matched '{step.Keyword} {step.Text}' (line {step.LineNumber}).");
    }

    private static async Task InvokeHookAsync(
        HookBinding hook,
        TestOsBddContext context,
        Dictionary<Type, object> instances)
    {
        var instance = hook.Method.IsStatic ? null : ResolveBindingInstance(hook.DeclaringType, context, instances);
        var parameters = hook.Method.GetParameters();
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].ParameterType == typeof(TestOsBddContext))
            {
                args[i] = context;
            }
            else if (parameters[i].HasDefaultValue)
            {
                args[i] = parameters[i].DefaultValue;
            }
            else
            {
                throw new InvalidOperationException(
                    $"Cannot resolve hook parameter '{parameters[i].Name}' of type '{parameters[i].ParameterType.Name}' on {hook.DeclaringType.Name}.{hook.Method.Name}.");
            }
        }

        await InvokeMethodAsync(instance, hook.Method, args).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "BDD step binding classes and constructors are preserved by AotPreservationGenerator.")]
    private static object ResolveBindingInstance(
        Type bindingType,
        TestOsBddContext context,
        Dictionary<Type, object> instances)
    {
        if (instances.TryGetValue(bindingType, out var existing))
        {
            return existing;
        }

        var constructors = bindingType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (constructors.Length == 0)
        {
            throw new InvalidOperationException($"Binding type '{bindingType.FullName}' has no public constructor.");
        }

        var ctor = constructors.OrderByDescending(static c => c.GetParameters().Length).First();
        var parameters = ctor.GetParameters();
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var paramType = parameters[i].ParameterType;
            if (paramType == typeof(TestOsBddContext))
            {
                args[i] = context;
            }
            else if (paramType.IsClass && !paramType.IsAbstract && paramType != typeof(string))
            {
                args[i] = ResolveBindingInstance(paramType, context, instances);
            }
            else if (parameters[i].HasDefaultValue)
            {
                args[i] = parameters[i].DefaultValue;
            }
            else
            {
                throw new InvalidOperationException(
                    $"Cannot resolve constructor parameter '{parameters[i].Name}' ({paramType.Name}) for binding '{bindingType.Name}'.");
            }
        }

        var created = ctor.Invoke(args);
        instances[bindingType] = created;
        return created;
    }

    private static object?[] BindParameters(
        MethodInfo method,
        Match match,
        GherkinStep step,
        CancellationToken ct)
    {
        var parameters = method.GetParameters();
        var args = new object?[parameters.Length];
        var captureIndex = 1;

        for (var i = 0; i < parameters.Length; i++)
        {
            var param = parameters[i];
            if (param.ParameterType == typeof(CancellationToken))
            {
                args[i] = ct;
                continue;
            }

            if (param.ParameterType == typeof(GherkinDataTable))
            {
                args[i] = step.Table;
                continue;
            }

            if (captureIndex < match.Groups.Count)
            {
                args[i] = ConvertValue(match.Groups[captureIndex++].Value, param.ParameterType);
                continue;
            }

            if (param.ParameterType == typeof(string) && step.DocString is not null)
            {
                args[i] = step.DocString;
                continue;
            }

            if (param.HasDefaultValue)
            {
                args[i] = param.DefaultValue;
                continue;
            }

            throw new InvalidOperationException(
                $"Step method {method.DeclaringType?.Name}.{method.Name} expected parameter '{param.Name}' that was not captured.");
        }

        return args;
    }

    private static object? ConvertValue(string raw, Type targetType)
    {
        var nonNullType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (nonNullType == typeof(string))
        {
            return raw;
        }
        if (nonNullType == typeof(int))
        {
            return int.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
        if (nonNullType == typeof(long))
        {
            return long.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
        if (nonNullType == typeof(double))
        {
            return double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        if (nonNullType == typeof(decimal))
        {
            return decimal.Parse(raw, NumberStyles.Number, CultureInfo.InvariantCulture);
        }
        if (nonNullType == typeof(bool))
        {
            return bool.Parse(raw);
        }
        if (nonNullType == typeof(TimeSpan))
        {
            return CoreBrainSteps.ParseDuration(raw);
        }
        if (nonNullType.IsEnum)
        {
            return Enum.Parse(nonNullType, raw, ignoreCase: true);
        }

        return Convert.ChangeType(raw, nonNullType, CultureInfo.InvariantCulture);
    }

    private static async Task InvokeMethodAsync(object? instance, MethodInfo method, object?[] args)
    {
        object? result;
        try
        {
            result = method.Invoke(instance, args);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            return;
        }

        switch (result)
        {
            case Task task:
                await task.ConfigureAwait(false);
                break;
            case ValueTask valueTask:
                await valueTask.ConfigureAwait(false);
                break;
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "BDD step binding methods are preserved by AotPreservationGenerator.")]
    private BindingCatalog DiscoverBindingMetadata()
    {
        var steps = new List<StepBinding>();
        var beforeHooks = new List<HookBinding>();
        var afterHooks = new List<HookBinding>();

        foreach (var type in _bindingTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                foreach (var attr in method.GetCustomAttributes<StepDefinitionBaseAttribute>(inherit: true))
                {
                    if (string.IsNullOrEmpty(attr.Expression))
                    {
                        continue;
                    }

                    GherkinStepKind? kind = attr switch
                    {
                        GivenAttribute => GherkinStepKind.Given,
                        WhenAttribute => GherkinStepKind.When,
                        ThenAttribute => GherkinStepKind.Then,
                        _ => null,
                    };
                    steps.Add(new StepBinding(kind, CompilePattern(attr.Expression), type, method));
                }

                if (method.GetCustomAttribute<BeforeScenarioAttribute>(inherit: true) is { } beforeAttr)
                {
                    beforeHooks.Add(new HookBinding(beforeAttr.Order, type, method));
                }

                if (method.GetCustomAttribute<AfterScenarioAttribute>(inherit: true) is { } afterAttr)
                {
                    afterHooks.Add(new HookBinding(afterAttr.Order, type, method));
                }
            }
        }

        beforeHooks.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        afterHooks.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        return new BindingCatalog(steps, beforeHooks, afterHooks);
    }

    private static Regex CompilePattern(string pattern)
    {
        var normalized = CucumberPlaceholderRegex().Replace(pattern, static match => match.Value switch
        {
            "{string}" => "\"([^\"]*)\"",
            "{int}" => @"(-?\d+)",
            "{float}" => @"(-?\d+(?:\.\d+)?)",
            "{word}" => @"(\S+)",
            _ => match.Value,
        });

        var anchored = normalized.StartsWith('^') && normalized.EndsWith('$')
            ? normalized
            : $"^(?:{normalized})$";
        return new Regex(anchored, RegexOptions.CultureInvariant);
    }

    private static bool TryAfterPrefix(string line, string prefix, out string value)
    {
        if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = line[prefix.Length..].Trim();
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryParseStepLine(
        string line,
        GherkinStepKind previousKind,
        out string keyword,
        out GherkinStepKind kind,
        out string stepText)
    {
        ReadOnlySpan<(string Word, GherkinStepKind? Kind)> candidates =
        [
            ("Given ", GherkinStepKind.Given),
            ("When ", GherkinStepKind.When),
            ("Then ", GherkinStepKind.Then),
            ("And ", null),
            ("But ", null),
        ];

        foreach (var (word, candidateKind) in candidates)
        {
            if (line.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            {
                keyword = word.TrimEnd();
                kind = candidateKind ?? previousKind;
                stepText = line[word.Length..].Trim();
                return true;
            }
        }

        keyword = string.Empty;
        kind = previousKind;
        stepText = string.Empty;
        return false;
    }

    private static string[] ParseTableRow(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }
        if (trimmed.EndsWith('|'))
        {
            trimmed = trimmed[..^1];
        }

        return trimmed.Split('|').Select(static cell => cell.Trim()).ToArray();
    }

    private static void FlushScenario(
        SectionState section,
        string scenarioName,
        List<string> scenarioTags,
        List<GherkinStep> backgroundSteps,
        List<GherkinStep> scenarioSteps,
        List<IReadOnlyList<string>> examples,
        List<GherkinScenario> output)
    {
        if (section == SectionState.Scenario)
        {
            var combined = new List<GherkinStep>(backgroundSteps.Count + scenarioSteps.Count);
            combined.AddRange(backgroundSteps);
            combined.AddRange(scenarioSteps);
            output.Add(new GherkinScenario(scenarioName, [.. scenarioTags], combined));
            return;
        }

        if (section != SectionState.ScenarioOutline)
        {
            return;
        }

        if (examples.Count < 2)
        {
            var combined = new List<GherkinStep>(backgroundSteps.Count + scenarioSteps.Count);
            combined.AddRange(backgroundSteps);
            combined.AddRange(scenarioSteps);
            output.Add(new GherkinScenario(scenarioName, [.. scenarioTags], combined));
            return;
        }

        var headers = examples[0];
        for (var rowIndex = 1; rowIndex < examples.Count; rowIndex++)
        {
            var values = examples[rowIndex];
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var col = 0; col < headers.Count && col < values.Count; col++)
            {
                map[headers[col]] = values[col];
            }

            var expandedName = SubstitutePlaceholders(scenarioName, map);
            var expandedSteps = new List<GherkinStep>(backgroundSteps.Count + scenarioSteps.Count);
            expandedSteps.AddRange(backgroundSteps);
            foreach (var step in scenarioSteps)
            {
                expandedSteps.Add(step with
                {
                    Text = SubstitutePlaceholders(step.Text, map),
                    DocString = step.DocString is null ? null : SubstitutePlaceholders(step.DocString, map),
                });
            }

            output.Add(new GherkinScenario($"{expandedName} (Example {rowIndex})", [.. scenarioTags], expandedSteps));
        }
    }

    private static string SubstitutePlaceholders(string input, Dictionary<string, string> values)
    {
        var updated = input;
        foreach (var (key, value) in values)
        {
            updated = updated.Replace($"<{key}>", value, StringComparison.Ordinal);
        }

        return updated;
    }

    [GeneratedRegex(@"\{(string|int|float|word)\}", RegexOptions.CultureInvariant)]
    private static partial Regex CucumberPlaceholderRegex();

    private enum SectionState
    {
        Header = 0,
        Background = 1,
        Scenario = 2,
        ScenarioOutline = 3,
    }

    private sealed record RegisteredStep(
        GherkinStepKind Kind,
        Regex Regex,
        Func<TestOsBddContext, IReadOnlyList<string>, CancellationToken, Task> Handler);

    private sealed record StepBinding(
        GherkinStepKind? Kind,
        Regex Regex,
        Type DeclaringType,
        MethodInfo Method);

    private sealed record HookBinding(
        int Order,
        Type DeclaringType,
        MethodInfo Method);

    private sealed record BindingCatalog(
        IReadOnlyList<StepBinding> Steps,
        IReadOnlyList<HookBinding> BeforeScenarioHooks,
        IReadOnlyList<HookBinding> AfterScenarioHooks);
}
