using DigitalBrain;
using DigitalBrain.Runtime.Synapses;
using IntoChat.OS.Host.Surface;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class BehaviorScriptSemanticInspector
{
    private static bool HasDiscoverableContractsInNamespace(string nsName)
        => NeuronContractDiscovery.Discover().Any(c =>
            string.Equals(c.Namespace, nsName, StringComparison.OrdinalIgnoreCase)
            || (c.Namespace?.StartsWith(nsName + ".", StringComparison.OrdinalIgnoreCase) == true));

    private void CheckDeclaredType(TypeDeclarationSyntax node)
    {
        if (semanticModel.GetDeclaredSymbol(node) is not INamedTypeSymbol symbol)
        {
            return;
        }

        if (symbol.GetAttributes().Any(static a => a.AttributeClass is { } cls && string.Equals(AppPackageCompiler.FullTypeName(cls), NeuronAttrFullName, StringComparison.Ordinal)))
        {
            errors.Add($"Behavior scripts cannot declare [Neuron] class '{symbol.Name}'.");
        }

        for (var baseType = symbol.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (string.Equals(AppPackageCompiler.FullTypeName(baseType), NeuronBaseFullName, StringComparison.Ordinal))
            {
                errors.Add($"Behavior scripts cannot inherit from DigitalBrain.Neurons.Neuron ('{symbol.Name}').");
                break;
            }
        }
    }

    private void CheckModifiers(SyntaxTokenList modifiers)
    {
        foreach (var modifier in modifiers)
        {
            if (modifier.IsKind(SyntaxKind.ExternKeyword))
            {
                errors.Add("Extern / P/Invoke declarations are restricted in behavior scripts.");
            }
            else if (modifier.IsKind(SyntaxKind.UnsafeKeyword))
            {
                errors.Add("Unsafe code is restricted in behavior scripts.");
            }
        }
    }

    private void CheckMemberAccess(INamedTypeSymbol? containingType, string memberName)
    {
        if (containingType is null)
        {
            return;
        }

        CheckTypeSymbol(containingType);
        var fullType = AppPackageCompiler.FullTypeName(containingType);
        if (IsBannedMember(fullType, memberName))
        {
            errors.Add($"'{fullType}.{memberName}' is restricted in behavior scripts.");
        }
    }

    private static bool IsBannedMember(string fullType, string memberName) => fullType switch
    {
        "System.Environment" => ScriptSafetyPolicy.BannedEnvironmentMembers.Contains(memberName),
        "System.Reflection.Assembly" => memberName.StartsWith("Load", StringComparison.Ordinal),
        "System.Type" => ScriptSafetyPolicy.BannedTypeMembers.Contains(memberName),
        "System.Delegate" => ScriptSafetyPolicy.BannedDelegateMembers.Contains(memberName),
        "System.Runtime.CompilerServices.RuntimeHelpers" => ScriptSafetyPolicy.BannedRuntimeHelpersMembers.Contains(memberName),
        _ => false,
    };

    private void CheckTypeSymbol(ITypeSymbol type)
    {
        if (type.TypeKind is TypeKind.Error or TypeKind.TypeParameter)
        {
            return;
        }

        if (type is IArrayTypeSymbol array)
        {
            CheckTypeSymbol(array.ElementType);
            return;
        }

        if (type is IPointerTypeSymbol)
        {
            errors.Add("Pointer types are restricted in behavior scripts.");
            return;
        }

        if (type is INamedTypeSymbol named)
        {
            CheckNamedTypeSymbol(named);
        }
    }

    private void CheckNamedTypeSymbol(INamedTypeSymbol named)
    {
        foreach (var arg in named.TypeArguments)
        {
            CheckTypeSymbol(arg);
        }

        var fullName = AppPackageCompiler.FullTypeName(named);
        if (ScriptSafetyPolicy.ForbiddenOrleansShortNames.Contains(named.Name))
        {
            errors.Add($"Direct Orleans reference '{fullName}' is restricted in behavior scripts.");
            return;
        }

        if (IsBannedSystemOrPrefixType(fullName))
        {
            return;
        }

        if (named.TypeKind == TypeKind.Interface)
        {
            var resolved = AppPackageCompiler.ResolveLoadedType(AppPackageCompiler.ClrTypeName(named));
            if (NeuronContractDiscovery.IsAuthorityContract(fullName) || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
            {
                errors.Add($"Authority or internal contract '{fullName}' cannot be referenced by behavior scripts.");
            }
        }
    }

    private bool IsBannedSystemOrPrefixType(string fullName)
    {
        if (fullName.StartsWith("System.IO.", StringComparison.Ordinal))
        {
            if (!ScriptSafetyPolicy.AllowedSystemIoTypes.Contains(fullName))
            {
                errors.Add($"'{fullName}' is restricted in behavior scripts. Use scoped IBrain neuron contracts instead.");
            }

            return true;
        }

        if (MatchesPrefix(fullName, ScriptSafetyPolicy.BannedTypePrefixes))
        {
            errors.Add($"'{fullName}' is restricted in behavior scripts. Use scoped IBrain neuron contracts instead.");
            return true;
        }

        return false;
    }

    private void RecordScopedContract(INamedTypeSymbol contractSym)
    {
        var fullName = AppPackageCompiler.FullTypeName(contractSym);
        var resolved = AppPackageCompiler.ResolveLoadedType(AppPackageCompiler.ClrTypeName(contractSym));
        if (NeuronContractDiscovery.IsAuthorityContract(fullName) || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
        {
            errors.Add($"Authority or internal contract '{fullName}' cannot be acquired by behavior scripts.");
            return;
        }

        scopedContracts.Add(resolved is not null ? NeuronContractDiscovery.CanonicalAliasOf(resolved) : fullName);
    }

    private void RecordSignalAlias(INamedTypeSymbol sigSym)
    {
        foreach (var attr in sigSym.GetAttributes())
        {
            if (attr.AttributeClass is { } cls
                && string.Equals(AppPackageCompiler.FullTypeName(cls), SignalAttrFullName, StringComparison.Ordinal)
                && attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string alias
                && !string.IsNullOrWhiteSpace(alias))
            {
                subscribedSignals.Add(alias);
                return;
            }
        }

        var resolved = AppPackageCompiler.ResolveLoadedType(AppPackageCompiler.ClrTypeName(sigSym));
        if (resolved is not null && typeof(Signal).IsAssignableFrom(resolved))
        {
            subscribedSignals.Add(AppPackageCompiler.SignalAliasOf(resolved));
            return;
        }

        subscribedSignals.Add(sigSym.Name);
    }

    private void CheckContractAuthorityAndPersonOnly(IMethodSymbol method)
    {
        if (method.ContainingType is not { TypeKind: TypeKind.Interface } iface)
        {
            return;
        }

        var fullName = AppPackageCompiler.FullTypeName(iface);
        var resolved = AppPackageCompiler.ResolveLoadedType(AppPackageCompiler.ClrTypeName(iface));
        if (NeuronContractDiscovery.IsAuthorityContract(fullName) || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
        {
            errors.Add($"Authority or internal contract '{fullName}' cannot be referenced by behavior scripts.");
            return;
        }

        if (HasMethodAttribute(method, InternalAttrFullName) || HasMethodAttribute(method, PerAccountAttrFullName))
        {
            errors.Add($"Internal operation '{iface.Name}.{method.Name}' cannot be called by behavior scripts.");
            return;
        }

        var hasPersonOnly = HasMethodAttribute(method, PersonOnlyAttrFullName)
            || (resolved is not null && NeuronContractDiscovery.Describe(resolved).Methods.FirstOrDefault(m => string.Equals(m.Name, method.Name, StringComparison.Ordinal))?.RequiresPersonApproval == true);
        if (hasPersonOnly)
        {
            personOnlyCalls.Add($"{iface.Name}.{method.Name}");
        }
    }

    private static bool HasMethodAttribute(IMethodSymbol method, string attrFullName)
        => method.GetAttributes().Concat(method.OriginalDefinition.GetAttributes())
            .Any(a => a.AttributeClass is { } cls && string.Equals(AppPackageCompiler.FullTypeName(cls), attrFullName, StringComparison.Ordinal));

    private static bool MatchesPrefix(string value, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            var normalized = prefix.TrimEnd('.');
            if (string.Equals(value, normalized, StringComparison.Ordinal) || value.StartsWith(normalized + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
