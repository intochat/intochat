using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Security;

/// <summary>
/// DB0052: refuses direct instantiation of <c>KeyFileMachineKeyProtector</c> outside the legacy
/// <c>MachineKeyProtectors</c> platform selector, and refuses <c>Path.GetTempPath()</c> / literal <c>/tmp</c>
/// storage roots inside key-custody, secret-vault, or secret-sealer types.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CustodyAndStatePathAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "DB0052";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.CustodyAndStatePath);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static start =>
        {
            var assemblyName = start.Compilation.AssemblyName ?? string.Empty;
            if (IsTestAssembly(assemblyName))
            {
                return;
            }

            start.RegisterSyntaxNodeAction(AnalyzeObjectCreation, SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression);
            start.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
            start.RegisterSyntaxNodeAction(AnalyzeStringLiteral, SyntaxKind.StringLiteralExpression);
        });
    }

    private static bool IsTestAssembly(string assemblyName)
        => assemblyName.EndsWith(".Tests", System.StringComparison.OrdinalIgnoreCase)
            || assemblyName.IndexOf(".Tests.", System.StringComparison.OrdinalIgnoreCase) >= 0;

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext context)
    {
        var typeInfo = context.SemanticModel.GetTypeInfo(context.Node, context.CancellationToken).Type as INamedTypeSymbol;
        if (typeInfo is null || typeInfo.Name != "KeyFileMachineKeyProtector")
        {
            return;
        }

        var containingType = ContainingType(context.ContainingSymbol);
        if (containingType is not null && containingType.Name == "MachineKeyProtectors")
        {
            return;
        }

        var owner = containingType?.Name ?? context.ContainingSymbol?.Name ?? "caller";
        context.ReportDiagnostic(Diagnostic.Create(
            Rules.CustodyAndStatePath,
            context.Node.GetLocation(),
            owner,
            "instantiates raw KeyFileMachineKeyProtector directly; route key protection through hardware/sealed IMasterKeyCustody or MachineKeyProtectors"));
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        var containingType = ContainingType(context.ContainingSymbol);
        if (containingType is null || !IsCustodyOrVaultType(containingType))
        {
            return;
        }

        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        if (method.Name is "GetTempPath" or "GetTempFileName"
            && Rules.FullName(method.ContainingType) == "System.IO.Path")
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.CustodyAndStatePath,
                invocation.GetLocation(),
                containingType.Name,
                $"calls Path.{method.Name}() inside a custody or secret-sealer type; store sealed keys and secrets only under a confined state or RAM-backed root"));
        }
    }

    private static void AnalyzeStringLiteral(SyntaxNodeAnalysisContext context)
    {
        var literal = (LiteralExpressionSyntax)context.Node;
        var containingType = ContainingType(context.ContainingSymbol);
        if (containingType is null || !IsCustodyOrVaultType(containingType))
        {
            return;
        }

        var text = literal.Token.ValueText;
        if (text == "/tmp" || text.StartsWith("/tmp/", System.StringComparison.Ordinal) || text.StartsWith("/var/tmp/", System.StringComparison.Ordinal))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.CustodyAndStatePath,
                literal.GetLocation(),
                containingType.Name,
                "uses a world-writable '/tmp' or '/var/tmp' path inside a custody or secret-sealer type"));
        }
    }

    private static INamedTypeSymbol? ContainingType(ISymbol? symbol)
        => symbol as INamedTypeSymbol ?? symbol?.ContainingType;

    private static bool IsCustodyOrVaultType(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var name = current.Name;
            if (name.IndexOf("Custody", System.StringComparison.Ordinal) >= 0
                || name.IndexOf("SecretSealer", System.StringComparison.Ordinal) >= 0
                || name.IndexOf("VaultPort", System.StringComparison.Ordinal) >= 0
                || name.IndexOf("KeyProtector", System.StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            foreach (var iface in current.Interfaces)
            {
                if (iface.Name is "IMasterKeyCustody" or "ISecretSealer" or "IBrainSecretSealer" or "IMachineKeyProtector")
                {
                    return true;
                }
            }
        }

        return false;
    }
}
