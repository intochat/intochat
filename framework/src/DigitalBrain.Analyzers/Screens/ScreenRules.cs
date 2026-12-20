using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Screens;

public static class ScreenRules
{
    public const string Category = "DigitalBrain.Screens";

    public static readonly DiagnosticDescriptor HandWrittenJson = Create(
        "DB0025", "Hand-written JSON",
        "Screen '{0}' writes JSON by hand with '{1}'; use typed records", DiagnosticSeverity.Warning);

    public static readonly ImmutableArray<DiagnosticDescriptor> All = ImmutableArray.Create(
        HandWrittenJson);

    public static DiagnosticDescriptor? ById(string id)
    {
        foreach (var descriptor in All)
        {
            if (descriptor.Id == id) { return descriptor; }
        }
        return null;
    }

    internal static bool IsScreen(INamedTypeSymbol? type)
    {
        if (type is not { TypeKind: TypeKind.Class }) { return false; }
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.Name == "Screen" && (current.ContainingNamespace?.ToDisplayString() is "DigitalBrain" or "DigitalBrain.Screens"))
            {
                return true;
            }
        }
        return false;
    }

    internal static INamedTypeSymbol? ContainingScreen(ISymbol? symbol)
    {
        for (var type = symbol as INamedTypeSymbol ?? symbol?.ContainingType; type is not null; type = type.ContainingType)
        {
            if (IsScreen(type)) { return type; }
        }
        return null;
    }

    private static DiagnosticDescriptor Create(string id, string title, string message, DiagnosticSeverity severity, params string[] customTags)
        => new(id, title, message, Category, severity, isEnabledByDefault: true, customTags: customTags);
}
