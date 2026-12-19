using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Contracts;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ShareableContractAnalyzer : DiagnosticAnalyzer
{
    internal const string ShareableAttribute = "DigitalBrain.Access.ShareableAttribute";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.ShareableContract);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!Rules.Has(type, ShareableAttribute))
        {
            return;
        }

        if (type.TypeKind != TypeKind.Interface)
        {
            if (!IsConcreteScreen(type))
            {
                var loc = type.Locations.Length > 0 ? type.Locations[0] : Location.None;
                context.ReportDiagnostic(Diagnostic.Create(Rules.ShareableContract, loc, type.Name));
            }

            return;
        }

        ValidateContractMethods(context, type);
    }

    private static bool IsConcreteScreen(INamedTypeSymbol type)
        => type.TypeKind == TypeKind.Class
            && !type.IsAbstract
            && type.AllInterfaces.Any(static iface => string.Equals(Rules.FullName(iface), "DigitalBrain.IScreen", StringComparison.Ordinal));

    private static void ValidateContractMethods(SymbolAnalysisContext context, INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is not IMethodSymbol method || method.IsStatic)
            {
                continue;
            }

            if (method.MethodKind is not (MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation))
            {
                continue;
            }

            ValidateMethodSignature(context, method);
        }
    }

    private static void ValidateMethodSignature(SymbolAnalysisContext context, IMethodSymbol method)
    {
        var loc = method.Locations.Length > 0 ? method.Locations[0] : Location.None;
        if (!ShareableTypeRules.IsValidReturnType(method.ReturnType, method.ReturnsVoid))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.ShareableContract, loc, method.Name));
            return;
        }

        foreach (var parameter in method.Parameters)
        {
            if (parameter.RefKind is RefKind.Ref or RefKind.Out || !ShareableTypeRules.IsShareableType(parameter.Type))
            {
                context.ReportDiagnostic(Diagnostic.Create(Rules.ShareableContract, loc, method.Name));
                return;
            }
        }
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method
            || method.Name != "Get" || !method.IsGenericMethod || method.TypeArguments.Length != 1)
        {
            return;
        }

        if (method.TypeArguments[0] is not INamedTypeSymbol targetType
            || targetType.TypeKind != TypeKind.Interface
            || Rules.Has(targetType, ShareableAttribute)
            || invocation.ArgumentList.Arguments.Count == 0)
        {
            return;
        }

        var firstArg = invocation.ArgumentList.Arguments[0].Expression;
        var constVal = context.SemanticModel.GetConstantValue(firstArg, context.CancellationToken);
        if (constVal.HasValue && constVal.Value is string keyStr
            && (keyStr.StartsWith("brain:", StringComparison.OrdinalIgnoreCase) || keyStr.StartsWith("cross:", StringComparison.OrdinalIgnoreCase)))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.ShareableContract, invocation.GetLocation(), targetType.Name));
        }
    }
}
