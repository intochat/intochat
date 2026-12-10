using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Roslyn semantic walker enforcing <see cref="ScriptSafetyPolicy"/> and extracting <c>Brain.Get&lt;T&gt;</c> / <c>Brain.On&lt;T&gt;</c> metadata.</summary>
internal sealed class BehaviorScriptSemanticInspector(
    SemanticModel semanticModel,
    HashSet<string> errors,
    SortedSet<string> scopedContracts,
    SortedSet<string> subscribedSignals,
    SortedSet<string> personOnlyCalls) : CSharpSyntaxWalker
{
    private static readonly string NeuronAttrFullName = typeof(NeuronAttribute).FullName!;
    private static readonly string NeuronBaseFullName = typeof(Neuron).FullName!;
    private static readonly string IBrainFullName = typeof(DigitalBrain.IBrain).FullName!;
    private static readonly string PersonOnlyAttrFullName = typeof(PersonOnlyAttribute).FullName!;
    private static readonly string SignalAttrFullName = typeof(SignalAttribute).FullName!;

        public override void VisitUsingDirective(UsingDirectiveSyntax node)
        {
            if (node.NamespaceOrType is { } target)
            {
                var symbol = semanticModel.GetSymbolInfo(target).Symbol;
                if (symbol is INamespaceSymbol ns)
                {
                    var nsName = ns.ToDisplayString();
                    if (MatchesPrefix(nsName, ScriptSafetyPolicy.BannedNamespacePrefixes))
                    {
                        errors.Add($"Forbidden namespace import '{nsName}' in behavior scripts.");
                    }
                    else if (NeuronContractDiscovery.IsAuthorityContract(nsName))
                    {
                        errors.Add($"Authority or internal namespace '{nsName}' cannot be imported in behavior scripts.");
                    }
                }
                else if (symbol is INamedTypeSymbol named)
                {
                    CheckTypeSymbol(named);
                }
            }

            base.VisitUsingDirective(node);
        }

        public override void VisitClassDeclaration(ClassDeclarationSyntax node)
        {
            CheckDeclaredType(node);
            CheckModifiers(node.Modifiers);
            base.VisitClassDeclaration(node);
        }

        public override void VisitRecordDeclaration(RecordDeclarationSyntax node)
        {
            CheckDeclaredType(node);
            CheckModifiers(node.Modifiers);
            base.VisitRecordDeclaration(node);
        }

        public override void VisitStructDeclaration(StructDeclarationSyntax node)
        {
            CheckDeclaredType(node);
            CheckModifiers(node.Modifiers);
            base.VisitStructDeclaration(node);
        }

        public override void VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            CheckModifiers(node.Modifiers);
            base.VisitMethodDeclaration(node);
        }

        public override void VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
        {
            CheckModifiers(node.Modifiers);
            base.VisitLocalFunctionStatement(node);
        }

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
            if (node.Identifier.Text == "dynamic"
                && semanticModel.GetTypeInfo(node).Type?.TypeKind == TypeKind.Dynamic)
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

                foreach (var typeArg in method.TypeArguments)
                {
                    if (typeArg.TypeKind != TypeKind.TypeParameter)
                    {
                        CheckTypeSymbol(typeArg);
                    }
                }

                if (method.ContainingType is { } owner
                    && string.Equals(AppPackageCompiler.FullTypeName(owner), IBrainFullName, StringComparison.Ordinal))
                {
                    if (method.Name == nameof(DigitalBrain.IBrain.Get) && method.TypeArguments.Length == 1)
                    {
                        if (method.TypeArguments[0] is INamedTypeSymbol contractSym
                            && contractSym.TypeKind != TypeKind.TypeParameter)
                        {
                            RecordScopedContract(contractSym);
                        }
                    }
                    else if (method.Name == nameof(DigitalBrain.IBrain.On))
                    {
                        if (method.TypeArguments.Length > 0)
                        {
                            foreach (var typeArg in method.TypeArguments)
                            {
                                if (typeArg is INamedTypeSymbol sigSym
                                    && sigSym.TypeKind != TypeKind.TypeParameter)
                                {
                                    RecordSignalAlias(sigSym);
                                }
                            }
                        }
                        else if (method.TypeArguments.Length == 0 && node.ArgumentList.Arguments.Count > 0)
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

                CheckContractAuthorityAndPersonOnly(method);
            }

            base.VisitInvocationExpression(node);
        }

        private void CheckDeclaredType(TypeDeclarationSyntax node)
        {
            if (semanticModel.GetDeclaredSymbol(node) is not INamedTypeSymbol symbol)
            {
                return;
            }

            foreach (var attr in symbol.GetAttributes())
            {
                if (attr.AttributeClass is { } cls
                    && string.Equals(AppPackageCompiler.FullTypeName(cls), NeuronAttrFullName, StringComparison.Ordinal))
                {
                    errors.Add($"Behavior scripts cannot declare [Neuron] class '{symbol.Name}'.");
                }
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

            if (fullType == "System.Environment" && ScriptSafetyPolicy.BannedEnvironmentMembers.Contains(memberName))
            {
                errors.Add($"'System.Environment.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Reflection.Assembly" && memberName.StartsWith("Load", StringComparison.Ordinal))
            {
                errors.Add($"'System.Reflection.Assembly.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Type" && ScriptSafetyPolicy.BannedTypeMembers.Contains(memberName))
            {
                errors.Add($"'System.Type.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Delegate" && ScriptSafetyPolicy.BannedDelegateMembers.Contains(memberName))
            {
                errors.Add($"'System.Delegate.{memberName}' is restricted in behavior scripts.");
            }
            else if (fullType == "System.Runtime.CompilerServices.RuntimeHelpers" && ScriptSafetyPolicy.BannedRuntimeHelpersMembers.Contains(memberName))
            {
                errors.Add($"'System.Runtime.CompilerServices.RuntimeHelpers.{memberName}' is restricted in behavior scripts.");
            }
        }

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

            if (type is not INamedTypeSymbol named)
            {
                return;
            }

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

            if (fullName.StartsWith("System.IO.", StringComparison.Ordinal))
            {
                if (!ScriptSafetyPolicy.AllowedSystemIoTypes.Contains(fullName))
                {
                    errors.Add($"'{fullName}' is restricted in behavior scripts. Use scoped IBrain neuron contracts instead.");
                }

                return;
            }

            if (MatchesPrefix(fullName, ScriptSafetyPolicy.BannedTypePrefixes))
            {
                errors.Add($"'{fullName}' is restricted in behavior scripts. Use scoped IBrain neuron contracts instead.");
                return;
            }

            if (named.TypeKind == TypeKind.Interface)
            {
                var clrName = AppPackageCompiler.ClrTypeName(named);
                var resolved = AppPackageCompiler.ResolveLoadedType(clrName);
                if (NeuronContractDiscovery.IsAuthorityContract(fullName)
                    || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
                {
                    errors.Add($"Authority or internal contract '{fullName}' cannot be referenced by behavior scripts.");
                }
            }
        }

        private void RecordScopedContract(INamedTypeSymbol contractSym)
        {
            var fullName = AppPackageCompiler.FullTypeName(contractSym);
            var clrName = AppPackageCompiler.ClrTypeName(contractSym);
            var resolved = AppPackageCompiler.ResolveLoadedType(clrName);

            if (NeuronContractDiscovery.IsAuthorityContract(fullName)
                || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
            {
                errors.Add($"Authority or internal contract '{fullName}' cannot be acquired by behavior scripts.");
                return;
            }

            scopedContracts.Add(resolved is not null
                ? NeuronContractDiscovery.CanonicalAliasOf(resolved)
                : fullName);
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
            if (NeuronContractDiscovery.IsAuthorityContract(fullName)
                || (resolved is not null && NeuronContractDiscovery.IsAuthorityOrInternal(resolved)))
            {
                errors.Add($"Authority or internal contract '{fullName}' cannot be referenced by behavior scripts.");
                return;
            }

            var hasPersonOnly = method.GetAttributes()
                .Concat(method.OriginalDefinition.GetAttributes())
                .Any(static a => a.AttributeClass is { } cls
                    && string.Equals(AppPackageCompiler.FullTypeName(cls), PersonOnlyAttrFullName, StringComparison.Ordinal));

            if (!hasPersonOnly && resolved is not null)
            {
                var described = NeuronContractDiscovery.Describe(resolved);
                hasPersonOnly = described.Methods
                    .FirstOrDefault(m => string.Equals(m.Name, method.Name, StringComparison.Ordinal))
                    ?.RequiresPersonApproval == true;
            }

            if (hasPersonOnly)
            {
                personOnlyCalls.Add($"{iface.Name}.{method.Name}");
            }
        }

        private static bool MatchesPrefix(string value, string[] prefixes)
        {
            foreach (var prefix in prefixes)
            {
                var normalizedPrefix = prefix.TrimEnd('.');
                if (string.Equals(value, normalizedPrefix, StringComparison.Ordinal)
                    || value.StartsWith(normalizedPrefix + ".", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
}
