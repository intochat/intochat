using System.Reflection;
using DigitalBrain.Time;

namespace DigitalBrain.Units;

public enum SynapseKind
{
    Reaction = 1,

    View = 2,
}

public sealed record SynapseDescriptor(
    SynapseKind Kind,
    MethodInfo Function,
    Type? Signal,
    Type State,
    string StateAlias,
    string Key,
    bool TakesCancellation,
    Schedule? Every)
{
    public string? SignalAlias { get; init; }

    public bool PerAnswer { get; init; }

    public string Name => Function.DeclaringType!.FullName + "." + Function.Name;
}

public static class SynapseReasons
{
    public const string GateNeedsSignal = "gate needs a signal";

    public const string AtMostOneSignal = "at most one signal";

    public const string StateRecord = "state record";

    public const string ViewTakesOnlyState = "view takes only the state";

    public const string PublicStatic = "public static";

    public const string UnknownParameter = "not a signal, the state or CancellationToken";

    public const string SignalFitsParameter = "declared signal type must be assignable to the signal parameter";

    public const string Schedule = "schedule";

    public const string EveryNeedsTick = "every needs a Tick reaction";

    public const string AliasNeedsEnvelope = "alias reaction takes a SignalEnvelope, not a signal type";

    public const string AnswerNeedsAnswered = "Answer parameter needs a synchronous reaction to Answered";
}

public static class SynapseShape
{
    public static SynapseDescriptor Of(MethodInfo function, IReadOnlyDictionary<string, Type> states)
    {
        ArgumentNullException.ThrowIfNull(function);
        var attribute = function.GetCustomAttribute<SynapseAttribute>()
            ?? throw new SynapseShapeException($"{function.DeclaringType?.FullName}.{function.Name}: the function is not marked [Synapse].");
        return Of(function, states, attribute);
    }

    internal static SynapseDescriptor Of(MethodInfo function, IReadOnlyDictionary<string, Type> states, SynapseAttribute attribute)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(states);
        var name = function.DeclaringType?.FullName + "." + function.Name;
        ValidateDeclaration(function, name);
        var alias = attribute.State;
        var state = states.TryGetValue(alias, out var known) ? known : null;
        var scan = ScanParameters(function, attribute, state, name);
        return BuildDescriptor(function, attribute, state, alias, name, scan);
    }

    private static void ValidateDeclaration(MethodInfo function, string name)
    {
        if (!function.IsPublic || !function.IsStatic) { throw new SynapseShapeException($"{name}: a synapse function must be {SynapseReasons.PublicStatic}."); }
        var owner = function.DeclaringType!;
        if (owner.IsNested && !(owner.DeclaringType!.IsAbstract && owner.DeclaringType.IsSealed))
        {
            throw new SynapseShapeException($"{name}: a synapse function must be {SynapseReasons.PublicStatic} on a static class or a top-level type, not nested in a non-static class.");
        }
    }

    private readonly record struct ParameterScan(Type? Signal, int Tokens, int Answers);

    private static ParameterScan ScanParameters(MethodInfo function, SynapseAttribute attribute, Type? state, string name)
    {
        Type? signal = null;
        int signals = 0, envelopes = 0, stateCount = 0, tokens = 0, answers = 0;
        bool unknown = false, misplacedToken = false;
        var parameters = function.GetParameters();
        for (var i = 0; i < parameters.Length; i++)
        {
            var type = parameters[i].ParameterType;
            if (typeof(Signal).IsAssignableFrom(type)) { signals++; signal = type; }
            else if (type == typeof(SignalEnvelope) && attribute.SignalAlias is not null) { envelopes++; }
            else if (type == typeof(CancellationToken)) { tokens++; misplacedToken |= i != parameters.Length - 1; }
            else if (type == typeof(Answer)) { answers++; }
            else if (state is not null && type == state) { stateCount++; }
            else { unknown = true; }
        }
        if (attribute.SignalAlias is not null && (signals > 0 || envelopes != 1)) { throw new SynapseShapeException($"{name}: an {SynapseReasons.AliasNeedsEnvelope}."); }
        if (signals > 1) { throw new SynapseShapeException($"{name}: a synapse takes {SynapseReasons.AtMostOneSignal}."); }
        if (state is null || stateCount != 1) { throw new SynapseShapeException($"{name}: a synapse takes exactly one {SynapseReasons.StateRecord} '{attribute.State}' parameter."); }
        if (unknown || tokens > 1 || misplacedToken) { throw new SynapseShapeException($"{name}: a parameter is {SynapseReasons.UnknownParameter}."); }
        return new(signal, tokens, answers);
    }

    private static SynapseDescriptor BuildDescriptor(
        MethodInfo function, SynapseAttribute attribute, Type? state, string alias, string name, ParameterScan scan)
    {
        var returned = Unwrap(function.ReturnType);
        var kind = returned == state || (returned.IsGenericType && returned.GetGenericTypeDefinition() == typeof(Reaction<>) && returned.GetGenericArguments()[0] == state)
            ? SynapseKind.Reaction : SynapseKind.View;
        var isAsync = returned != function.ReturnType;
        if (scan.Answers > 0 && (scan.Answers > 1 || attribute.Signal != typeof(Answered) || kind != SynapseKind.Reaction || isAsync || scan.Tokens > 0))
        {
            throw new SynapseShapeException($"{name}: an {SynapseReasons.AnswerNeedsAnswered}.");
        }
        if (attribute.SignalAlias is { } signalAlias)
        {
            if (kind != SynapseKind.Reaction) { throw new SynapseShapeException($"{name}: an {SynapseReasons.AliasNeedsEnvelope}; an alias synapse must return the state."); }
            if (attribute.Every is not null) { throw new SynapseShapeException($"{name}: {SynapseReasons.EveryNeedsTick}."); }
            return new SynapseDescriptor(kind, function, typeof(SignalEnvelope), state!, alias, attribute.Key, scan.Tokens == 1, null) { SignalAlias = signalAlias, PerAnswer = scan.Answers == 1 };
        }
        ValidateSignalAndKind(attribute, name, kind, scan.Signal, scan.Tokens);
        var every = ParseSchedule(attribute, kind, name);
        return new SynapseDescriptor(kind, function, scan.Signal, state!, alias, attribute.Key, scan.Tokens == 1, every) { PerAnswer = scan.Answers == 1 };
    }

    private static void ValidateSignalAndKind(SynapseAttribute attribute, string name, SynapseKind kind, Type? signal, int tokens)
    {
        if (kind == SynapseKind.View)
        {
            if (signal is not null || tokens > 0 || attribute.Signal is not null)
            {
                throw new SynapseShapeException($"{name}: a {SynapseReasons.ViewTakesOnlyState}; a function with a signal must return the state.");
            }
            return;
        }
        if (signal is null || attribute.Signal is null) { throw new SynapseShapeException($"{name}: a {SynapseReasons.GateNeedsSignal} (a reaction as well), declared by [Synapse] and taken as a parameter."); }
        if (!signal.IsAssignableFrom(attribute.Signal)) { throw new SynapseShapeException($"{name}: the {SynapseReasons.SignalFitsParameter}."); }
    }

    private static Schedule? ParseSchedule(SynapseAttribute attribute, SynapseKind kind, string name)
    {
        if (attribute.Every is not { } text) { return null; }
        if (kind != SynapseKind.Reaction || attribute.Signal != typeof(Tick)) { throw new SynapseShapeException($"{name}: {SynapseReasons.EveryNeedsTick}."); }
        try { return Schedule.Parse(text); }
        catch (FormatException) { throw new SynapseShapeException($"{name}: a {SynapseReasons.Schedule}: {text} is not HH:mm, Mon HH:mm, every 5m or every 2h."); }
    }

    private static Type Unwrap(Type returned) =>
        returned.IsGenericType && returned.GetGenericTypeDefinition() == typeof(Task<>) ? returned.GetGenericArguments()[0] : returned;
}
