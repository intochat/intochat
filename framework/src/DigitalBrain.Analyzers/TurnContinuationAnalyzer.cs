using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DigitalBrain.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TurnContinuationAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rules.TurnContinuation);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var target = invocation.TargetMethod;
        if (!string.Equals(target.Name, "ConfigureAwait", StringComparison.Ordinal)
            || !IsAwaitableConfigureTarget(target.ContainingType)
            || !LeavesTurn(invocation)
            || !InsideTurn(context.ContainingSymbol))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rules.TurnContinuation,
            invocation.Syntax.GetLocation(),
            context.ContainingSymbol.Name));
    }

    private static bool IsAwaitableConfigureTarget(INamedTypeSymbol? type)
        => Rules.FullName(type) is "System.Threading.Tasks.Task"
            or "System.Threading.Tasks.Task<TResult>"
            or "System.Threading.Tasks.ValueTask"
            or "System.Threading.Tasks.ValueTask<TResult>"
            or "System.Threading.Tasks.TaskAsyncEnumerableExtensions";

    private static bool LeavesTurn(IInvocationOperation invocation)
    {
        foreach (var arg in invocation.Arguments)
        {
            if (arg.Value.ConstantValue is not { HasValue: true, Value: { } value })
            {
                continue;
            }

            if (value is bool capture) { return !capture; }
            if (value is int options && string.Equals(arg.Parameter?.Type.Name, "ConfigureAwaitOptions", StringComparison.Ordinal))
            {
                return (options & 1) == 0;
            }
        }

        return false;
    }

    private static bool InsideTurn(ISymbol symbol)
    {
        for (var type = symbol as INamedTypeSymbol ?? symbol.ContainingType; type is not null; type = type.ContainingType)
        {
            if (Rules.Implements(type, "DigitalBrain.INeuron")
                || Rules.DerivesFrom(type, "Orleans.Grain")
                || Rules.HasAttributeNamed(type, "TurnBoundAttribute"))
            {
                return true;
            }
        }

        return false;
    }
}
