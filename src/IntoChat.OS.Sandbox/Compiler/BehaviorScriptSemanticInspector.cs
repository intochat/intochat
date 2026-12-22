using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Surface;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class BehaviorScriptSemanticInspector(
    SemanticModel semanticModel,
    HashSet<string> errors,
    SortedSet<string> scopedContracts,
    SortedSet<string> subscribedSignals,
    SortedSet<string> personOnlyCalls) : CSharpSyntaxWalker
{
    private static readonly string NeuronAttrFullName = typeof(NeuronAttribute).FullName!;
    private static readonly string NeuronBaseFullName = typeof(Neuron).FullName!;
    private static readonly string IBrainFullName = typeof(IBrain).FullName!;
    private static readonly string IBrainContractBridgeFullName = typeof(IBrainContractBridge).FullName!;
    private static readonly string BrainExtensionsFullName = typeof(BrainExtensions).FullName!;
    private static readonly string LegacyIBrainFullName = typeof(DigitalBrain.Brains.IBrain).FullName!;
    private static readonly string PersonOnlyAttrFullName = typeof(PersonOnlyAttribute).FullName!;
    private static readonly string InternalAttrFullName = typeof(InternalAttribute).FullName!;
    private static readonly string PerAccountAttrFullName = typeof(PerAccountAttribute).FullName!;
    private static readonly string SignalAttrFullName = typeof(SignalAttribute).FullName!;

    public override void VisitUsingDirective(UsingDirectiveSyntax node)
    {
        if (node.NamespaceOrType is { } target) { InspectUsingTarget(semanticModel.GetSymbolInfo(target).Symbol); }
        base.VisitUsingDirective(node);
    }

    public override void VisitClassDeclaration(ClassDeclarationSyntax node) { CheckDeclaredType(node); CheckModifiers(node.Modifiers); base.VisitClassDeclaration(node); }
    public override void VisitRecordDeclaration(RecordDeclarationSyntax node) { CheckDeclaredType(node); CheckModifiers(node.Modifiers); base.VisitRecordDeclaration(node); }
    public override void VisitStructDeclaration(StructDeclarationSyntax node) { CheckDeclaredType(node); CheckModifiers(node.Modifiers); base.VisitStructDeclaration(node); }
    public override void VisitMethodDeclaration(MethodDeclarationSyntax node) { CheckModifiers(node.Modifiers); base.VisitMethodDeclaration(node); }
    public override void VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) { CheckModifiers(node.Modifiers); base.VisitLocalFunctionStatement(node); }

    public override void VisitAttribute(AttributeSyntax node)
    {
        if (semanticModel.GetSymbolInfo(node).Symbol is IMethodSymbol ctor)
        {
            CheckTypeSymbol(ctor.ContainingType);
        }

        base.VisitAttribute(node);
    }

    public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        if (semanticModel.GetTypeInfo(node).Type is { } createdType)
        {
            CheckTypeSymbol(createdType);
        }

        base.VisitObjectCreationExpression(node);
    }

    public override void VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
    {
        if (semanticModel.GetTypeInfo(node).Type is { } createdType)
        {
            CheckTypeSymbol(createdType);
        }

        base.VisitImplicitObjectCreationExpression(node);
    }

    public override void VisitTypeOfExpression(TypeOfExpressionSyntax node)
    {
        if (semanticModel.GetTypeInfo(node.Type).Type is { } typeofType)
        {
            CheckTypeSymbol(typeofType);
            if (typeofType is INamedTypeSymbol { TypeKind: TypeKind.Interface } iface)
            {
                var resolved = AppPackageCompiler.ResolveLoadedType(AppPackageCompiler.ClrTypeName(iface));
                if (resolved is not null && NeuronContractDiscovery.IsDiscoverableContract(resolved))
                {
                    RecordScopedContract(iface);
                }
            }
        }

        base.VisitTypeOfExpression(node);
    }

    public override void VisitIdentifierName(IdentifierNameSyntax node)
    {
        if (node.Identifier.Text == "dynamic" && semanticModel.GetTypeInfo(node).Type?.TypeKind == TypeKind.Dynamic)
        {
            errors.Add("'dynamic' binding is restricted in behavior scripts.");
        }
        else if (semanticModel.GetSymbolInfo(node).Symbol is ITypeSymbol typeSym)
        {
            CheckTypeSymbol(typeSym);
        }

        base.VisitIdentifierName(node);
    }

    public override void VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
    {
        var symbol = semanticModel.GetSymbolInfo(node).Symbol;
        if (symbol is IPropertySymbol prop)
        {
            CheckMemberAccess(prop.ContainingType, prop.Name);
        }
        else if (symbol is IFieldSymbol field)
        {
            CheckMemberAccess(field.ContainingType, field.Name);
        }
        else if (symbol is IEventSymbol ev)
        {
            CheckMemberAccess(ev.ContainingType, ev.Name);
        }

        base.VisitMemberAccessExpression(node);
    }

    public override void VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        if (semanticModel.GetSymbolInfo(node).Symbol is IMethodSymbol method)
        {
            CheckMemberAccess(method.ContainingType, method.Name);
            CheckInvocationTypeArguments(method);
            InspectIBrainInvocation(node, method);
            CheckContractAuthorityAndPersonOnly(method);
        }

        base.VisitInvocationExpression(node);
    }

    private void InspectUsingTarget(ISymbol? symbol)
    {
        if (symbol is INamespaceSymbol ns)
        {
            var nsName = ns.ToDisplayString();
            if (MatchesPrefix(nsName, ScriptSafetyPolicy.BannedNamespacePrefixes))
            {
                errors.Add($"Forbidden namespace import '{nsName}' in behavior scripts.");
            }
            else if (NeuronContractDiscovery.IsAuthorityContract(nsName) && !HasDiscoverableContractsInNamespace(nsName))
            {
                errors.Add($"Authority or internal namespace '{nsName}' cannot be imported in behavior scripts.");
            }
        }
        else if (symbol is INamedTypeSymbol named)
        {
            CheckTypeSymbol(named);
        }
    }

    private void CheckInvocationTypeArguments(IMethodSymbol method)
    {
        foreach (var typeArg in method.TypeArguments)
        {
            if (typeArg.TypeKind != TypeKind.TypeParameter)
            {
                CheckTypeSymbol(typeArg);
            }
        }
    }

    private void InspectIBrainInvocation(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        if (method.ContainingType is not { } owner)
        {
            return;
        }

        var ownerName = AppPackageCompiler.FullTypeName(owner);
        if (!string.Equals(ownerName, IBrainFullName, StringComparison.Ordinal)
            && !string.Equals(ownerName, IBrainContractBridgeFullName, StringComparison.Ordinal)
            && !string.Equals(ownerName, BrainExtensionsFullName, StringComparison.Ordinal)
            && !ownerName.StartsWith(BrainExtensionsFullName + ".", StringComparison.Ordinal)
            && !string.Equals(ownerName, LegacyIBrainFullName, StringComparison.Ordinal))
        {
            return;
        }

        if (method.Name == nameof(IBrainContractBridge.Get) && method.TypeArguments.Length == 1)
        {
            if (method.TypeArguments[0] is INamedTypeSymbol contractSym && contractSym.TypeKind != TypeKind.TypeParameter)
            {
                RecordScopedContract(contractSym);
            }

            return;
        }

        if (method.Name == nameof(IBrain.On))
        {
            RecordSubscribedSignals(node, method);
        }
    }

    private void RecordSubscribedSignals(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        if (method.TypeArguments.Length > 0)
        {
            foreach (var typeArg in method.TypeArguments)
            {
                if (typeArg is INamedTypeSymbol sigSym && sigSym.TypeKind != TypeKind.TypeParameter)
                {
                    RecordSignalAlias(sigSym);
                }
            }

            return;
        }

        if (node.ArgumentList.Arguments.Count > 0)
        {
            foreach (var typeofExpr in node.ArgumentList.Arguments[0].Expression.DescendantNodesAndSelf().OfType<TypeOfExpressionSyntax>())
            {
                if (semanticModel.GetTypeInfo(typeofExpr.Type).Type is INamedTypeSymbol arraySigSym)
                {
                    RecordSignalAlias(arraySigSym);
                }
            }
        }
    }
}
