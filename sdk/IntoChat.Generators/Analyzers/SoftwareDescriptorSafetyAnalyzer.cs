using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace IntoChat.Generators.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SoftwareDescriptorSafetyAnalyzer : DiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Rule = new(
        "IC0100",
        "ISoftware implementations must not declare static constructors or mutable static fields",
        "Software package '{0}' implements ISoftware and must remain pure declarative metadata without static constructors or mutable static fields",
        "Security",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        if (context.Symbol is not INamedTypeSymbol type || type.TypeKind != TypeKind.Class)
        {
            return;
        }

        var implementsISoftware = type.AllInterfaces.Any(static i =>
            i.Name == "ISoftware" && i.ContainingNamespace.ToDisplayString() == "IntoChat.Software");
        if (!implementsISoftware)
        {
            return;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IMethodSymbol { MethodKind: MethodKind.StaticConstructor } staticCtor
                && !staticCtor.IsImplicitlyDeclared)
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, staticCtor.Locations.FirstOrDefault() ?? type.Locations.FirstOrDefault(), type.Name));
            }
            else if (member is IFieldSymbol { IsStatic: true, IsReadOnly: false, IsConst: false, IsImplicitlyDeclared: false } mutableField)
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, mutableField.Locations.FirstOrDefault() ?? type.Locations.FirstOrDefault(), type.Name));
            }
        }
    }
}
