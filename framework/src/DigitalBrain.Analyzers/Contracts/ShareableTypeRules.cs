using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Contracts;

internal static class ShareableTypeRules
{
    public static bool IsValidReturnType(ITypeSymbol returnType, bool returnsVoid)
    {
        if (returnsVoid || returnType.SpecialType == SpecialType.System_Void)
        {
            return true;
        }

        if (returnType is not INamedTypeSymbol namedReturn)
        {
            return false;
        }

        var fullName = Rules.FullName(namedReturn.OriginalDefinition);
        if (fullName is "System.Threading.Tasks.Task" or "System.Threading.Tasks.ValueTask")
        {
            return true;
        }

        return namedReturn.IsGenericType
            && namedReturn.TypeArguments.Length == 1
            && fullName is "System.Threading.Tasks.Task`1" or "System.Threading.Tasks.ValueTask`1"
            && IsShareableType(namedReturn.TypeArguments[0]);
    }

    public static bool IsShareableType(ITypeSymbol? type)
    {
        if (type is null || type.SpecialType is SpecialType.System_Object or SpecialType.System_Void)
        {
            return false;
        }

        var namedSymbol = type as INamedTypeSymbol;
        var fullName = Rules.FullName(namedSymbol);
        if (fullName == "System.IO.Stream" || Rules.IsOrDerivesFrom(type, "System.IO.Stream"))
        {
            return false;
        }

        if (namedSymbol is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 })
        {
            return IsShareableType(namedSymbol.TypeArguments[0]);
        }

        if (type is IArrayTypeSymbol arrayType)
        {
            return IsShareableType(arrayType.ElementType);
        }

        return IsShareablePrimitiveOrKnown(type, namedSymbol, fullName) || IsShareableComposite(type, namedSymbol);
    }

    private static bool IsShareablePrimitiveOrKnown(ITypeSymbol type, INamedTypeSymbol? namedSymbol, string fullName)
    {
        if (type.TypeKind == TypeKind.Enum)
        {
            return true;
        }

        if (type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_String or SpecialType.System_DateTime)
        {
            return true;
        }

        return fullName is "System.Guid" or "System.DateTimeOffset" or "System.TimeSpan" or "System.Threading.CancellationToken"
            or "System.Text.Json.JsonElement" or "DigitalBrain.BrainId" or "DigitalBrain.NeuronId";
    }

    private static bool IsShareableComposite(ITypeSymbol type, INamedTypeSymbol? namedSymbol)
    {
        if (HasAttribute(type, ShareableContractAnalyzer.ShareableAttribute, "Shareable"))
        {
            return true;
        }

        if (namedSymbol is { IsRecord: true } || namedSymbol?.OriginalDefinition is { IsRecord: true })
        {
            return true;
        }

        if (HasAttribute(type, "Orleans.GenerateSerializerAttribute", "GenerateSerializer")
            || HasAttribute(type, "Orleans.AliasAttribute", "Alias"))
        {
            return true;
        }

        if (namedSymbol is not { IsGenericType: true } || namedSymbol.TypeArguments.Length == 0)
        {
            return false;
        }

        var ns = namedSymbol.ContainingNamespace?.ToDisplayString();
        var isSupportedCollection = ns is "System.Collections.Generic" or "System.Collections.Immutable" or "System.Collections.ObjectModel";
        var isTuple = ns == "System" && (namedSymbol.Name == "ValueTuple" || namedSymbol.Name == "Tuple");
        return (isSupportedCollection || isTuple) && namedSymbol.TypeArguments.All(IsShareableType);
    }

    private static bool HasAttribute(ISymbol symbol, string fullAttributeName, string shortName)
    {
        if (CheckAttributes(symbol.GetAttributes(), fullAttributeName, shortName))
        {
            return true;
        }

        if (symbol is INamedTypeSymbol { IsGenericType: true } named && !SymbolEqualityComparer.Default.Equals(named, named.OriginalDefinition))
        {
            return CheckAttributes(named.OriginalDefinition.GetAttributes(), fullAttributeName, shortName);
        }

        return false;
    }

    private static bool CheckAttributes(ImmutableArray<AttributeData> attributes, string fullAttributeName, string shortName)
    {
        foreach (var attr in attributes)
        {
            var attrClass = attr.AttributeClass;
            if (attrClass is null)
            {
                continue;
            }

            if (Rules.FullName(attrClass) == fullAttributeName
                || attrClass.Name == shortName
                || attrClass.Name == shortName + "Attribute")
            {
                return true;
            }
        }

        return false;
    }
}
