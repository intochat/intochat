using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.UI;

public static class AggregateExplorer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TState> where TState : class, new()
{
    private sealed class ExplorationContext(
        Func<TState, Node>? render,
        ChoiceSet choices,
        int maxStates,
        Func<TState, string>? stateLabel)
    {
        public Func<TState, Node>? Render { get; } = render;
        public ChoiceSet Choices { get; } = choices;
        public int MaxStates { get; } = maxStates;
        public Func<TState, string>? StateLabel { get; } = stateLabel;
        public MethodInfo[] CommandMethods { get; } = DiscoverCommandMethods();
        public MemberInfo[] Invariants { get; } = DiscoverInvariants();
        public List<StateGraphState<TState>> States { get; } = [];
        public Dictionary<string, string> StateIdsByFingerprint { get; } = new(StringComparer.Ordinal);
        public List<StateGraphTransition> Transitions { get; } = [];
        public HashSet<string> SeenTransitions { get; } = new(StringComparer.Ordinal);
        public List<ExplorerViolation> Violations { get; } = [];
        public Queue<StateGraphState<TState>> Queue { get; } = new();
        public bool Truncated { get; set; }
    }

    public static StateGraph<TState> Explore(
        Func<TState, Node>? render = null,
        ChoiceSet? choices = null,
        int maxStates = 64,
        Func<TState, string>? stateLabel = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxStates, 1);
        var ctx = new ExplorationContext(render, choices ?? new ChoiceSet(), maxStates, stateLabel);
        var initial = new TState();
        var initialFp = Fingerprint(initial);
        var s0 = new StateGraphState<TState>("s0", 0, 0, FormatLabel(initial, stateLabel), initial, initialFp);
        ctx.States.Add(s0);
        ctx.StateIdsByFingerprint[initialFp] = s0.Id;
        ctx.Queue.Enqueue(s0);

        while (ctx.Queue.Count > 0) { ExploreNode(ctx, ctx.Queue.Dequeue()); }
        return new StateGraph<TState>(ctx.States, ctx.Transitions, ctx.Violations, ctx.Truncated);
    }

    public static StateGraph<TState> ExploreScreen(
        AggregateScreenBase<TState> screen,
        ChoiceSet? choices = null,
        int maxStates = 64,
        Func<TState, string>? stateLabel = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return Explore(screen.PreviewNode, choices, maxStates, stateLabel);
    }

    public static StateGraph<TState> ExploreScreen<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TScreen>(
        ChoiceSet? choices = null,
        int maxStates = 64,
        Func<TState, string>? stateLabel = null)
        where TScreen : AggregateScreenBase<TState>
        => Explore(CreateDetachedScreen<TScreen>().PreviewNode, choices, maxStates, stateLabel);

    public static Node PreviewNode<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TScreen>(TState state)
        where TScreen : AggregateScreenBase<TState>
        => CreateDetachedScreen<TScreen>().PreviewNode(state);

    public static AggregateScreenBase<TState> CreateDetachedScreen([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type screenType)
    {
        ArgumentNullException.ThrowIfNull(screenType);
        if (screenType.GetConstructor(Type.EmptyTypes) is { } emptyCtor)
        {
            return (AggregateScreenBase<TState>)emptyCtor.Invoke(null);
        }

        var ctor = screenType.GetConstructors().OrderByDescending(static c => c.GetParameters().Length).FirstOrDefault()
            ?? throw new InvalidOperationException($"Screen '{screenType.FullName}' has no public constructor.");
        return (AggregateScreenBase<TState>)ctor.Invoke([.. ctor.GetParameters().Select(ResolveDetachedParameter)]);
    }

    private static TScreen CreateDetachedScreen<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TScreen>() where TScreen : AggregateScreenBase<TState>
        => (TScreen)CreateDetachedScreen(typeof(TScreen));

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Value-type parameter defaults are zero-initialized via RuntimeHelpers.GetUninitializedObject.")]
    private static object? ResolveDetachedParameter(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        if (type == typeof(ILogger)) { return NullLogger.Instance; }
        if (type == typeof(ILoggerFactory)) { return NullLoggerFactory.Instance; }
        if (parameter.HasDefaultValue) { return parameter.DefaultValue; }
        return type.IsValueType ? RuntimeHelpers.GetUninitializedObject(type) : null;
    }

    private static void ExploreNode(ExplorationContext ctx, StateGraphState<TState> current)
    {
        AggregateExplorerVerifier<TState>.CheckInvariants(current, ctx.Invariants, ctx.Violations);
        AggregateExplorerVerifier<TState>.VerifyRender(current, ctx.Render, ctx.Violations);
        foreach (var invocation in AggregateExplorerVerifier<TState>.BuildCandidateInvocations(ctx.CommandMethods, ctx.Choices))
        {
            InvokeAndRecord(ctx, current, invocation);
        }
    }

    private static void InvokeAndRecord(ExplorationContext ctx, StateGraphState<TState> current, CandidateInvocation invocation)
    {
        object? raw;
        try { raw = invocation.Method.Invoke(current.State, invocation.Args); }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            ctx.Violations.Add(new ExplorerViolation(current.Id, current.Label, "CommandException", invocation.Label, $"{tie.InnerException.GetType().Name}: {tie.InnerException.Message}"));
            return;
        }

        if (raw is Decision<TState> { IsRefused: true } refused) { RecordRefused(ctx, current, invocation, refused.Rejection); return; }
        if (TryExtractNext(raw, out var nextState, out var signals)) { RecordAccepted(ctx, current, invocation, nextState, signals); }
    }

    private static bool TryExtractNext(object? raw, [NotNullWhen(true)] out TState? nextState, out IReadOnlyList<Signal> signals)
    {
        if (raw is Decision<TState> { IsAccepted: true } accepted) { nextState = accepted.Next; signals = accepted.Events; return true; }
        if (raw is TState pureNext) { nextState = pureNext; signals = []; return true; }
        nextState = null;
        signals = [];
        return false;
    }

    private static void RecordRefused(ExplorationContext ctx, StateGraphState<TState> current, CandidateInvocation invocation, Rejected rejection)
    {
        var key = $"{current.Id}|{invocation.Label}|refused|{string.Join(',', rejection.Rules)}";
        if (ctx.SeenTransitions.Add(key))
        {
            ctx.Transitions.Add(new StateGraphTransition(current.Id, current.Id, invocation.Label, false, [], rejection.Rules, rejection.Messages));
        }
    }

    private static void RecordAccepted(ExplorationContext ctx, StateGraphState<TState> current, CandidateInvocation invocation, TState nextState, IReadOnlyList<Signal> signals)
    {
        var nextFp = Fingerprint(nextState);
        if (!ctx.StateIdsByFingerprint.TryGetValue(nextFp, out var targetId))
        {
            if (ctx.States.Count >= ctx.MaxStates) { ctx.Truncated = true; return; }
            targetId = $"s{ctx.States.Count}";
            var created = new StateGraphState<TState>(targetId, ctx.States.Count, current.Depth + 1, FormatLabel(nextState, ctx.StateLabel), nextState, nextFp);
            ctx.States.Add(created);
            ctx.StateIdsByFingerprint[nextFp] = targetId;
            ctx.Queue.Enqueue(created);
        }

        var signalNames = signals.Select(SignalName).ToArray();
        var key = $"{current.Id}|{invocation.Label}|accepted|{targetId}|{string.Join(',', signalNames)}";
        if (ctx.SeenTransitions.Add(key))
        {
            ctx.Transitions.Add(new StateGraphTransition(current.Id, targetId, invocation.Label, true, signalNames, [], []));
        }
    }

    private static MethodInfo[] DiscoverCommandMethods()
        => [.. typeof(TState)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(static m => !m.IsSpecialName && m.DeclaringType != typeof(object) && !m.Name.Equals("Clone", StringComparison.Ordinal)
                && !m.Name.StartsWith('<') && m.GetCustomAttribute<IgnoreExploreAttribute>() is null
                && (m.ReturnType == typeof(TState) || m.ReturnType == typeof(Decision<TState>)))
            .OrderBy(static m => m.MetadataToken)];

    private static MemberInfo[] DiscoverInvariants()
        => [.. typeof(TState)
            .GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(static m => m.GetCustomAttribute<InvariantAttribute>(inherit: true) is not null)
            .OrderBy(static m => m.MetadataToken)];

    private static string Fingerprint(TState state)
        => Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(state, typeof(TState)));

    private static string FormatLabel(TState state, Func<TState, string>? customLabel)
    {
        if (customLabel is not null) { return customLabel(state); }
        var text = state.ToString() ?? typeof(TState).Name;
        var prefix = typeof(TState).Name + " ";
        if (text.StartsWith(prefix, StringComparison.Ordinal)) { text = text[prefix.Length..]; }
        return text.Length > 64 ? text[..61] + "…" : text;
    }

    private static string SignalName(Signal signal)
        => signal.GetType().GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.GetType().Name;
}
