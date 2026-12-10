using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Contracts;

/// <summary>
/// DB0034: validates <c>IBrain.Get&lt;TContract&gt;(...)</c> and <c>IBrain.On&lt;TSignal&gt;(...)</c> invocations at compile time.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BrainGetAnalyzer : DiagnosticAnalyzer
{
    private const string BrainInterface = "DigitalBrain.IBrain";
    private const string ScreenInterface = "DigitalBrain.IScreen";
    private const string ViewReaderInterface = "DigitalBrain.Units.IViewReader";
    private const string DefaultNeuronTypeAttr = "DigitalBrain.Contracts.DefaultNeuronTypeAttribute";
    private const string DefaultNeuronKeyAttr = "DigitalBrain.Contracts.DefaultNeuronKeyAttribute";
    private const string NeuronAliasAttr = "DigitalBrain.Contracts.NeuronAliasAttribute";
    private const string ConnectionContractAttr = "DigitalBrain.Contracts.ConnectionContractAttribute";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.BrainGetContract);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        if (Rules.FullName(method.ContainingType) != BrainInterface)
        {
            return;
        }

        if (method.Name == "Get" && method.TypeArguments.Length == 1)
        {
            AnalyzeGet(context, invocation, method, method.TypeArguments[0]);
            return;
        }

        if (method.Name == "On")
        {
            AnalyzeOn(context, invocation, method);
        }
    }

    private static void AnalyzeGet(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax invocation, IMethodSymbol method, ITypeSymbol contract)
    {
        if (contract.TypeKind is TypeKind.TypeParameter or TypeKind.Error)
        {
            return;
        }

        var caller = EnclosingName(context);
        if (contract.TypeKind != TypeKind.Interface || contract is not INamedTypeSymbol named)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.BrainGetContract,
                invocation.GetLocation(),
                caller,
                contract.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                "Get",
                "type argument must be a contract interface, not a concrete class or value type"));
            return;
        }

        if (method.Parameters.Length == 0)
        {
            var full = Rules.FullName(named);
            if (full == ScreenInterface)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rules.BrainGetContract,
                    invocation.GetLocation(),
                    caller,
                    named.Name,
                    "Get",
                    "IScreen requires an explicit screen key; call Get<IScreen>(key)"));
                return;
            }

            if (IsConnectionContract(named))
            {
                if (!DeclaresDefaultKey(named))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        Rules.BrainGetContract,
                        invocation.GetLocation(),
                        caller,
                        named.Name,
                        "Get",
                        "connection contracts without [DefaultNeuronKey] require an explicit connection key"));
                }
                return;
            }

            if (!DeclaresNeuronType(named))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rules.BrainGetContract,
                    invocation.GetLocation(),
                    caller,
                    named.Name,
                    "Get",
                    "contract declares no [DefaultNeuronType] attribute for parameterless resolution"));
            }
        }
        else if (method.Parameters.Length == 1 && method.Parameters[0].Type.SpecialType == SpecialType.System_String)
        {
            var full = Rules.FullName(named);
            if (full != ScreenInterface && full != ViewReaderInterface && !IsConnectionContract(named) && !DeclaresNeuronType(named))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rules.BrainGetContract,
                    invocation.GetLocation(),
                    caller,
                    named.Name,
                    "Get",
                    "contract declares no [DefaultNeuronType] attribute; pass a NeuronId or annotate the contract with [DefaultNeuronType]"));
            }
        }
    }

    private static void AnalyzeOn(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax invocation, IMethodSymbol method)
    {
        if (method.TypeArguments.Length > 0)
        {
            foreach (var signal in method.TypeArguments)
            {
                if (signal.TypeKind is TypeKind.TypeParameter or TypeKind.Error)
                {
                    continue;
                }

                if (!Rules.IsOrDerivesFrom(signal, Rules.SignalType))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        Rules.BrainGetContract,
                        invocation.GetLocation(),
                        EnclosingName(context),
                        signal.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                        "On",
                        "type argument must derive from DigitalBrain.Signal"));
                }
            }
            return;
        }

        if (invocation.ArgumentList.Arguments.Count == 0)
        {
            return;
        }

        foreach (var node in invocation.ArgumentList.Arguments[0].Expression.DescendantNodesAndSelf())
        {
            if (node is not TypeOfExpressionSyntax typeOfSyntax)
            {
                continue;
            }

            var info = context.SemanticModel.GetTypeInfo(typeOfSyntax.Type, context.CancellationToken).Type;
            if (info is null || info.TypeKind is TypeKind.TypeParameter or TypeKind.Error)
            {
                continue;
            }

            if (!Rules.IsOrDerivesFrom(info, Rules.SignalType))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rules.BrainGetContract,
                    typeOfSyntax.GetLocation(),
                    EnclosingName(context),
                    info.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                    "On",
                    "every watched type must derive from DigitalBrain.Signal"));
            }
        }
    }

    private static bool DeclaresNeuronType(INamedTypeSymbol iface)
    {
        if (Rules.Has(iface, DefaultNeuronTypeAttr) || Rules.Has(iface, NeuronAliasAttr))
        {
            return true;
        }

        foreach (var inherited in iface.AllInterfaces)
        {
            if (Rules.Has(inherited, DefaultNeuronTypeAttr))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsConnectionContract(INamedTypeSymbol iface) => Rules.Has(iface, ConnectionContractAttr);

    private static bool DeclaresDefaultKey(INamedTypeSymbol iface)
    {
        if (Rules.Has(iface, DefaultNeuronKeyAttr))
        {
            return true;
        }

        foreach (var inherited in iface.AllInterfaces)
        {
            if (Rules.Has(inherited, DefaultNeuronKeyAttr))
            {
                return true;
            }
        }

        return false;
    }

    private static string EnclosingName(SyntaxNodeAnalysisContext context)
        => context.ContainingSymbol is { } symbol
            ? (symbol.ContainingType is { } owner ? owner.Name + "." + symbol.Name : symbol.Name)
            : "<unknown>";
}
