using System;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers;

internal static class Rules
{
    public static readonly DiagnosticDescriptor PillarPurity = new(
        "DB0003",
        "Transport serialization attribute on a DigitalBrain domain type",
        "'{0}' carries '{1}'; keep Signal, INeuron, and ISynapse contracts free of Orleans transport attributes",
        "DigitalBrain",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TurnContinuation = new(
        "DB0050",
        "ConfigureAwait(false) inside a neuron or grain turn",
        "'{0}' leaves the actor turn with ConfigureAwait(false); use a bare await or ConfigureAwait(true)",
        "DigitalBrain",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static string FullName(INamedTypeSymbol? type)
        => type?.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? string.Empty;

    public static bool Implements(INamedTypeSymbol type, string interfaceFullName)
    {
        if (string.Equals(FullName(type), interfaceFullName, StringComparison.Ordinal)) { return true; }
        foreach (var iface in type.AllInterfaces)
        {
            if (string.Equals(FullName(iface), interfaceFullName, StringComparison.Ordinal)) { return true; }
        }

        return false;
    }

    public static bool DerivesFrom(INamedTypeSymbol type, string baseFullName)
    {
        for (var cur = type; cur is not null; cur = cur.BaseType)
        {
            if (string.Equals(FullName(cur), baseFullName, StringComparison.Ordinal)) { return true; }
        }

        return false;
    }

    public static bool HasAttributeNamed(INamedTypeSymbol type, string shortAttributeName)
    {
        foreach (var attr in type.GetAttributes())
        {
            if (string.Equals(attr.AttributeClass?.Name, shortAttributeName, StringComparison.Ordinal)) { return true; }
        }

        return false;
    }

    public static bool IsOrleansAttribute(INamedTypeSymbol? attributeClass)
    {
        for (var ns = attributeClass?.ContainingNamespace; ns is not null && !ns.IsGlobalNamespace; ns = ns.ContainingNamespace)
        {
            if (string.Equals(ns.Name, "Orleans", StringComparison.Ordinal)) { return true; }
        }

        return false;
    }
}
