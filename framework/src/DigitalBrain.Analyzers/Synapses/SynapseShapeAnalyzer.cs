using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Synapses;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SynapseShapeAnalyzer : DiagnosticAnalyzer
{
    private const string CancellationTokenType = "System.Threading.CancellationToken";
    private const string TaskType = "System.Threading.Tasks.Task`1";
    private const string ReactionType = "DigitalBrain.Reaction`1";
    private const string EnvelopeType = "DigitalBrain.SignalEnvelope";
    private const string AnswerType = "DigitalBrain.Answer";
    private const string LegacyAnswerType = "DigitalBrain.Units.Answer";
    private const string AnsweredType = "DigitalBrain.Answered";
    private const string LegacyAnsweredType = "DigitalBrain.Units.Answered";

    private static readonly Regex ScheduleRule = new(
        @"^(?:(?:[01][0-9]|2[0-3]):[0-5][0-9]|(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun) (?:[01][0-9]|2[0-3]):[0-5][0-9]|every (?<n>[0-9]{1,6})[mh])\z",
        RegexOptions.CultureInvariant);

    private sealed record ParameterShape(
        int Signals,
        int Envelopes,
        int StateCount,
        int Tokens,
        int Answers,
        bool Unknown,
        bool MisplacedToken,
        ITypeSymbol? SignalParameter)
    {
        public int Signals { get; } = Signals;
        public int Envelopes { get; } = Envelopes;
        public int StateCount { get; } = StateCount;
        public int Tokens { get; } = Tokens;
        public int Answers { get; } = Answers;
        public bool Unknown { get; } = Unknown;
        public bool MisplacedToken { get; } = MisplacedToken;
        public ITypeSymbol? SignalParameter { get; } = SignalParameter;
    }

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.SynapseShape);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(Analyze, SymbolKind.Method);
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;
        var attribute = FindAttribute(method);
        if (attribute is null || attribute.ConstructorArguments.Length == 0) { return; }

        var reason = Refusal(method, attribute, context.Compilation);
        if (reason is null) { return; }

        var owner = method.ContainingType?.ToDisplayString();
        var name = owner is null ? method.Name : owner + "." + method.Name;
        context.ReportDiagnostic(Diagnostic.Create(Rules.SynapseShape, method.Locations[0], name, reason));
    }

    private static AttributeData? FindAttribute(IMethodSymbol method)
    {
        foreach (var data in method.GetAttributes())
        {
            if (Rules.FullName(data.AttributeClass) == Rules.SynapseAttribute) { return data; }
        }
        return null;
    }

    private static string? Refusal(IMethodSymbol method, AttributeData attribute, Compilation compilation)
    {
        if (method.DeclaredAccessibility != Accessibility.Public || !method.IsStatic)
        {
            return $"a synapse function must be {Rules.SynapseReasons.PublicStatic}.";
        }

        if (method.ContainingType is { ContainingType: { } outer } && !outer.IsStatic)
        {
            return $"a synapse function must be {Rules.SynapseReasons.PublicStatic} on a static class or a top-level type, not nested in a non-static class.";
        }

        var args = attribute.ConstructorArguments;
        var hasSignal = args.Length > 1;
        var byAlias = hasSignal && args[0].Value is string;
        var into = (hasSignal ? args[1] : args[0]).Value as string ?? string.Empty;
        var alias = into.IndexOf('/') is var slash && slash < 0 ? into : into.Substring(0, slash);
        var state = FindState(compilation, alias);

        var p = InspectParameters(method, byAlias, state);
        if (ValidateParameterShape(p, byAlias, alias, state) is { } paramError) { return paramError; }
        return ValidateReturnAndAttribute(method, attribute, p, state, hasSignal, byAlias);
    }

    private static ParameterShape InspectParameters(IMethodSymbol method, bool byAlias, INamedTypeSymbol? state)
    {
        int signals = 0, envelopes = 0, stateCount = 0, tokens = 0, answers = 0;
        bool unknown = false, misplacedToken = false;
        ITypeSymbol? signalParameter = null;
        for (var i = 0; i < method.Parameters.Length; i++)
        {
            var type = method.Parameters[i].Type;
            var full = Rules.FullName(type as INamedTypeSymbol);
            if (Rules.IsOrDerivesFrom(type, Rules.SignalType)) { signals++; signalParameter = type; }
            else if (byAlias && full == EnvelopeType) { envelopes++; }
            else if (full == CancellationTokenType) { tokens++; misplacedToken |= i != method.Parameters.Length - 1; }
            else if (full == AnswerType || full == LegacyAnswerType) { answers++; }
            else if (state is not null && SymbolEqualityComparer.Default.Equals(type, state)) { stateCount++; }
            else { unknown = true; }
        }
        return new ParameterShape(signals, envelopes, stateCount, tokens, answers, unknown, misplacedToken, signalParameter);
    }

    private static string? ValidateParameterShape(ParameterShape p, bool byAlias, string alias, INamedTypeSymbol? state)
    {
        if (byAlias && (p.Signals > 0 || p.Envelopes != 1)) { return $"an {Rules.SynapseReasons.AliasNeedsEnvelope}."; }
        if (p.Signals > 1) { return $"a synapse takes {Rules.SynapseReasons.AtMostOneSignal}."; }
        if (state is null || p.StateCount != 1) { return $"a synapse takes exactly one {Rules.SynapseReasons.StateRecord} '{alias}' parameter."; }
        if (p.Unknown || p.Tokens > 1 || p.MisplacedToken) { return $"a parameter is {Rules.SynapseReasons.UnknownParameter}."; }
        return null;
    }

    private static string? ValidateReturnAndAttribute(
        IMethodSymbol method,
        AttributeData attribute,
        ParameterShape p,
        INamedTypeSymbol? state,
        bool hasSignal,
        bool byAlias)
    {
        var returned = Unwrap(method.ReturnType);
        var isReaction = SymbolEqualityComparer.Default.Equals(returned, state)
            || (returned is INamedTypeSymbol { IsGenericType: true } generic
                && Rules.FullName(generic.OriginalDefinition) == ReactionType
                && SymbolEqualityComparer.Default.Equals(generic.TypeArguments[0], state));
        var declared = hasSignal && !byAlias ? attribute.ConstructorArguments[0].Value as INamedTypeSymbol : null;

        if (p.Answers > 0 && (p.Answers > 1 || !IsAnsweredType(declared) || !isReaction || !SymbolEqualityComparer.Default.Equals(returned, method.ReturnType) || p.Tokens > 0))
        {
            return $"an {Rules.SynapseReasons.AnswerNeedsAnswered}.";
        }
        if (byAlias)
        {
            return isReaction ? EveryRefusal(attribute, isReaction: false, declared: null) : $"an {Rules.SynapseReasons.AliasNeedsEnvelope}.";
        }
        if (!isReaction)
        {
            return p.Signals > 0 || p.Tokens > 0 || hasSignal
                ? $"a {Rules.SynapseReasons.ViewTakesOnlyState}; a function with a signal must return the state."
                : EveryRefusal(attribute, isReaction: false, declared: null);
        }
        return ValidateReactionSignal(attribute, p, hasSignal, declared);
    }

    private static bool IsAnsweredType(INamedTypeSymbol? declared)
        => Rules.FullName(declared) is AnsweredType or LegacyAnsweredType;

    private static string? ValidateReactionSignal(AttributeData attribute, ParameterShape p, bool hasSignal, INamedTypeSymbol? declared)
    {
        if (p.Signals == 0 || !hasSignal)
        {
            return $"a {Rules.SynapseReasons.GateNeedsSignal} (a reaction as well), declared by [Synapse] and taken as a parameter.";
        }
        if (declared is not null && p.SignalParameter is INamedTypeSymbol parameter && !Rules.IsOrDerivesFrom(declared, Rules.FullName(parameter)))
        {
            return $"the {Rules.SynapseReasons.SignalFitsParameter}.";
        }
        return EveryRefusal(attribute, isReaction: true, declared);
    }

    private static string? EveryRefusal(AttributeData attribute, bool isReaction, INamedTypeSymbol? declared)
    {
        foreach (var named in attribute.NamedArguments)
        {
            if (named.Key != "Every") { continue; }
            if (named.Value.Value is not string text) { return null; }
            if (!isReaction || Rules.FullName(declared) != Rules.TickType) { return $"an {Rules.SynapseReasons.EveryNeedsTick}."; }

            var match = ScheduleRule.Match(text);
            var valid = match.Success
                && (!match.Groups["n"].Success || int.Parse(match.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture) >= 1);
            return valid ? null : $"a {Rules.SynapseReasons.Schedule}: {text} is not HH:mm, Mon HH:mm, every 5m or every 2h.";
        }

        return null;
    }

    private static ITypeSymbol Unwrap(ITypeSymbol returned) =>
        returned is INamedTypeSymbol { IsGenericType: true } generic && Rules.FullName(generic.OriginalDefinition) == TaskType
            ? generic.TypeArguments[0]
            : returned;

    private static INamedTypeSymbol? FindState(Compilation compilation, string alias)
        => Find(compilation.Assembly.GlobalNamespace, alias)
            ?? compilation.SourceModule.ReferencedAssemblySymbols.Select(assembly => Find(assembly.GlobalNamespace, alias)).FirstOrDefault(found => found is not null);

    private static INamedTypeSymbol? Find(INamespaceOrTypeSymbol container, string alias)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamespaceSymbol or INamedTypeSymbol)
            {
                if (member is INamedTypeSymbol type && IsState(type, alias)) { return type; }
                var nested = Find((INamespaceOrTypeSymbol)member, alias);
                if (nested is not null) { return nested; }
            }
        }
        return null;
    }

    private static bool IsState(INamedTypeSymbol type, string alias)
    {
        foreach (var data in type.GetAttributes())
        {
            if (Rules.FullName(data.AttributeClass) == Rules.StateAttribute
                && data.ConstructorArguments.Length == 1
                && data.ConstructorArguments[0].Value as string == alias)
            {
                return true;
            }
        }
        return false;
    }
}
