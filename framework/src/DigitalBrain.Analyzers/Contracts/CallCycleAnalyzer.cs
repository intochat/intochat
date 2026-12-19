using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Contracts;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CallCycleAnalyzer : DiagnosticAnalyzer
{
    private const string ContractsOneWayCallAttribute = "DigitalBrain.Contracts.OneWayCallAttribute";
    private const string RootOneWayCallAttribute = "DigitalBrain.OneWayCallAttribute";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.CallCycle);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static compilationContext =>
        {
            var state = new Tracker();
            compilationContext.RegisterSemanticModelAction(sm => AnalyzeSemanticModel(sm, state));
            compilationContext.RegisterCompilationEndAction(end => ReportCycles(end, state));
        });
    }

    private sealed class Tracker
    {
        public readonly List<CallEdge> Edges = new();
        public readonly List<INamedTypeSymbol> NeuronTypes = new();
        public readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> InterfaceToNeuron = new(SymbolEqualityComparer.Default);
        public bool Collected;
    }

    private sealed class CallEdge(INamedTypeSymbol from, INamedTypeSymbol to, Location callLocation)
    {
        public INamedTypeSymbol From { get; } = from;
        public INamedTypeSymbol To { get; } = to;
        public Location CallLocation { get; } = callLocation;
    }

    private static void EnsureCollected(Compilation compilation, Tracker state)
    {
        if (state.Collected)
        {
            return;
        }

        CollectNeuronTypes(compilation.GlobalNamespace, state.NeuronTypes);
        foreach (var neuron in state.NeuronTypes)
        {
            foreach (var iface in neuron.AllInterfaces)
            {
                if (!state.InterfaceToNeuron.TryGetValue(iface, out var list))
                {
                    list = new List<INamedTypeSymbol>();
                    state.InterfaceToNeuron[iface] = list;
                }

                list.Add(neuron);
            }
        }

        state.Collected = true;
    }

    private static void AnalyzeSemanticModel(SemanticModelAnalysisContext context, Tracker state)
    {
        lock (state.Edges)
        {
            EnsureCollected(context.SemanticModel.Compilation, state);
            var root = context.SemanticModel.SyntaxTree.GetRoot(context.CancellationToken);
            foreach (var awaitExpr in root.DescendantNodes().OfType<AwaitExpressionSyntax>())
            {
                AnalyzeAwaitExpression(context, state, awaitExpr);
            }
        }
    }

    private static void AnalyzeAwaitExpression(SemanticModelAnalysisContext context, Tracker state, AwaitExpressionSyntax awaitExpr)
    {
        var enclosingClass = awaitExpr.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (enclosingClass is null
            || context.SemanticModel.GetDeclaredSymbol(enclosingClass, context.CancellationToken) is not INamedTypeSymbol neuron
            || !state.NeuronTypes.Contains(neuron, SymbolEqualityComparer.Default))
        {
            return;
        }

        foreach (var inv in awaitExpr.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            RecordInvocationEdge(context, state, neuron, inv);
        }
    }

    private static void RecordInvocationEdge(SemanticModelAnalysisContext context, Tracker state, INamedTypeSymbol neuron, InvocationExpressionSyntax inv)
    {
        if (context.SemanticModel.GetSymbolInfo(inv, context.CancellationToken).Symbol is not IMethodSymbol targetMethod
            || targetMethod.Name is "Publish" or "Save"
            || Rules.Has(targetMethod, ContractsOneWayCallAttribute)
            || Rules.Has(targetMethod, RootOneWayCallAttribute)
            || targetMethod.ContainingType is not { } targetType)
        {
            return;
        }

        if (targetType.TypeKind == TypeKind.Interface && state.InterfaceToNeuron.TryGetValue(targetType, out var targets))
        {
            foreach (var target in targets)
            {
                if (!SymbolEqualityComparer.Default.Equals(neuron, target))
                {
                    state.Edges.Add(new CallEdge(neuron, target, inv.GetLocation()));
                }
            }
        }
        else if (state.NeuronTypes.Contains(targetType, SymbolEqualityComparer.Default) && !SymbolEqualityComparer.Default.Equals(neuron, targetType))
        {
            state.Edges.Add(new CallEdge(neuron, targetType, inv.GetLocation()));
        }
    }

    private static void ReportCycles(CompilationAnalysisContext endContext, Tracker state)
    {
        lock (state.Edges)
        {
            foreach (var edge in state.Edges)
            {
                var visited = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
                var path = new List<INamedTypeSymbol> { edge.From };
                if (HasPath(edge.To, edge.From, state.Edges, visited, path))
                {
                    var cycleStr = string.Join(" -> ", path.Select(static p => p.Name).Concat([edge.From.Name]));
                    endContext.ReportDiagnostic(Diagnostic.Create(Rules.CallCycle, edge.CallLocation, cycleStr));
                }
            }
        }
    }

    private static bool HasPath(
        INamedTypeSymbol current,
        INamedTypeSymbol target,
        List<CallEdge> edges,
        HashSet<INamedTypeSymbol> visited,
        List<INamedTypeSymbol> path)
    {
        if (SymbolEqualityComparer.Default.Equals(current, target))
        {
            return true;
        }

        if (!visited.Add(current))
        {
            return false;
        }

        path.Add(current);
        foreach (var edge in edges)
        {
            if (SymbolEqualityComparer.Default.Equals(edge.From, current) && HasPath(edge.To, target, edges, visited, path))
            {
                return true;
            }
        }

        path.RemoveAt(path.Count - 1);
        return false;
    }

    private static void CollectNeuronTypes(INamespaceOrTypeSymbol container, List<INamedTypeSymbol> neuronTypes)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamespaceSymbol childNs)
            {
                CollectNeuronTypes(childNs, neuronTypes);
            }
            else if (member is INamedTypeSymbol type)
            {
                if (type.TypeKind == TypeKind.Class && (Rules.DerivesFrom(type, Rules.NeuronType) || Rules.Has(type, "DigitalBrain.NeuronAttribute")))
                {
                    neuronTypes.Add(type);
                }

                CollectNeuronTypes(type, neuronTypes);
            }
        }
    }
}
