using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}

namespace IntoChat.Generators
{
    internal static class OsSymbolHelpers
    {
        public static readonly SymbolDisplayFormat FullFormat = new(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
                | SymbolDisplayMiscellaneousOptions.UseSpecialTypes
                | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

        public static readonly SymbolDisplayFormat BareTypeFormat = new(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
                | SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

        public static readonly SymbolDisplayFormat NonGenericFullFormat = new(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.None,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

        public static string SanitizeIdentifier(string display)
        {
            var sb = new StringBuilder(display.Length);
            foreach (var ch in display)
            {
                sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            }

            return sb.ToString();
        }

        public static string FullName(INamedTypeSymbol? type)
        {
            if (type is null)
            {
                return string.Empty;
            }

            return type.ContainingNamespace is { IsGlobalNamespace: false } ns
                ? ns.ToDisplayString() + "." + type.MetadataName
                : type.MetadataName;
        }

        public static bool DerivesFrom(INamedTypeSymbol type, string fullName)
        {
            for (var current = type.BaseType; current is not null; current = current.BaseType)
            {
                var name = FullName(current);
                if (name == fullName || name == fullName + "`1")
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The assembly that composes every package into one process, which is the kernel.</summary>
        public static bool IsCompositionRoot(Compilation compilation)
            => HasAttribute(compilation.Assembly, "IntoChat.Software.ComposeSoftwareCatalogAttribute");

        public static bool HasAttribute(ISymbol symbol, string attributeFullName)
        {
            foreach (var data in symbol.GetAttributes())
            {
                if (FullName(data.AttributeClass) == attributeFullName)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool InheritsFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
        {
            for (var current = type.BaseType; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current, baseType))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool HasAttribute(INamedTypeSymbol type, INamedTypeSymbol attributeType)
        {
            foreach (var attribute in type.GetAttributes())
            {
                if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType))
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal readonly struct EquatableArray<T>(ImmutableArray<T> array) : IEquatable<EquatableArray<T>>, IEnumerable<T>
        where T : IEquatable<T>
    {
        public static readonly EquatableArray<T> Empty = new(ImmutableArray<T>.Empty);

        private readonly ImmutableArray<T> _array = array;

        public int Length => _array.IsDefault ? 0 : _array.Length;

        public bool Equals(EquatableArray<T> other)
        {
            var left = _array.IsDefault ? ImmutableArray<T>.Empty : _array;
            var right = other._array.IsDefault ? ImmutableArray<T>.Empty : other._array;
            if (left.Length != right.Length)
            {
                return false;
            }

            for (var i = 0; i < left.Length; i++)
            {
                if (!left[i].Equals(right[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            if (_array.IsDefaultOrEmpty)
            {
                return 0;
            }

            unchecked
            {
                var hash = 17;
                foreach (var item in _array)
                {
                    hash = (hash * 31) + item.GetHashCode();
                }

                return hash;
            }
        }

        public IEnumerator<T> GetEnumerator()
            => ((IEnumerable<T>)(_array.IsDefault ? ImmutableArray<T>.Empty : _array)).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
