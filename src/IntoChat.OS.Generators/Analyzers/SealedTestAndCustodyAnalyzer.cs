using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace IntoChat.OS.Generators.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SealedTestAndCustodyAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    [
        RepoHygieneDescriptors.SealedTestClass,
        RepoHygieneDescriptors.CustodySafety,
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
        context.RegisterCompilationStartAction(RegisterCustodyChecks);
    }

    private static void RegisterCustodyChecks(CompilationStartAnalysisContext context)
    {
        if (IsTestAssembly(context.Compilation.AssemblyName))
        {
            return;
        }

        context.RegisterSyntaxNodeAction(AnalyzeObjectCreation, SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeStringLiteral, SyntaxKind.StringLiteralExpression);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.IsSealed || IsAllGenerated(type) || !HasTestMethod(type))
        {
            return;
        }

        var location = type.Locations.Length > 0 ? type.Locations[0] : Location.None;
        context.ReportDiagnostic(Diagnostic.Create(RepoHygieneDescriptors.SealedTestClass, location, type.Name));
    }

    private static void AnalyzeObjectCreation(SyntaxNodeAnalysisContext context)
    {
        if (RepoHygieneDescriptors.IsGeneratedPath(context.Node.SyntaxTree.FilePath))
        {
            return;
        }

        var type = context.SemanticModel.GetTypeInfo(context.Node, context.CancellationToken).Type;
        if (type?.Name != "KeyFileMachineKeyProtector")
        {
            return;
        }

        var containingType = context.ContainingSymbol?.ContainingType?.Name;
        if (string.Equals(containingType, "MachineKeyProtectors", StringComparison.Ordinal))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            RepoHygieneDescriptors.CustodySafety,
            context.Node.GetLocation(),
            "Do not instantiate KeyFileMachineKeyProtector directly outside MachineKeyProtectors"));
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        if (!IsCustodyType(context.ContainingSymbol?.ContainingType))
        {
            return;
        }

        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method
            || method.ContainingType?.ToDisplayString() != "System.IO.Path")
        {
            return;
        }

        if (method.Name is "GetTempPath" or "GetTempFileName")
        {
            context.ReportDiagnostic(Diagnostic.Create(
                RepoHygieneDescriptors.CustodySafety,
                invocation.GetLocation(),
                $"Do not call Path.{method.Name}() inside custody type '{context.ContainingSymbol!.ContainingType!.Name}'"));
        }
    }

    private static void AnalyzeStringLiteral(SyntaxNodeAnalysisContext context)
    {
        if (!IsCustodyType(context.ContainingSymbol?.ContainingType))
        {
            return;
        }

        var literal = (LiteralExpressionSyntax)context.Node;
        var value = literal.Token.ValueText;
        if (string.Equals(value, "/tmp", StringComparison.Ordinal)
            || value.StartsWith("/tmp/", StringComparison.Ordinal))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                RepoHygieneDescriptors.CustodySafety,
                literal.GetLocation(),
                $"Do not use '/tmp' path literals inside custody type '{context.ContainingSymbol!.ContainingType!.Name}'"));
        }
    }

    private static bool IsTestAssembly(string? assemblyName)
        => !string.IsNullOrEmpty(assemblyName)
            && (assemblyName!.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
                || assemblyName.IndexOf(".Tests.", StringComparison.OrdinalIgnoreCase) >= 0);

    private static bool IsCustodyType(INamedTypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        var name = type.Name;
        return name.IndexOf("Custody", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("SecretSealer", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("VaultPort", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("KeyProtector", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsAllGenerated(INamedTypeSymbol type)
    {
        if (type.DeclaringSyntaxReferences.Length == 0)
        {
            return true;
        }

        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (!RepoHygieneDescriptors.IsGeneratedPath(reference.SyntaxTree.FilePath))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasTestMethod(INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is not IMethodSymbol method)
            {
                continue;
            }

            foreach (var attribute in method.GetAttributes())
            {
                if (IsTestAttribute(attribute.AttributeClass))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsTestAttribute(INamedTypeSymbol? attribute)
    {
        for (var current = attribute; current is not null; current = current.BaseType)
        {
            var fullName = current.ToDisplayString();
            if (fullName is "Xunit.FactAttribute" or "Xunit.TheoryAttribute")
            {
                return true;
            }
        }

        return false;
    }
}
