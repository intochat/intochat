using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Microsoft.CodeAnalysis;

namespace IntoChat.Generators.Orleans;

/// <summary>
/// Reads from compiled assemblies with which types they call generic methods. Symbols do not show that: only the
/// method specifications in the metadata do. A call that passes on a type parameter of its caller is left out.
/// </summary>
internal static class GenericCallReader
{
    public static IEnumerable<(INamedTypeSymbol Type, string Method, ImmutableArray<ITypeSymbol> Arguments)> Read(Compilation compilation, IAssemblySymbol assembly)
    {
        if (compilation.GetMetadataReference(assembly) is not PortableExecutableReference reference
            || reference.GetMetadata() is not AssemblyMetadata metadata)
        {
            yield break;
        }

        var provider = new SymbolProvider(compilation, assembly);
        foreach (var module in metadata.GetModules())
        {
            var reader = module.GetMetadataReader();
            for (var row = 1; row <= reader.GetTableRowCount(TableIndex.MethodSpec); row++)
            {
                var call = reader.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(row));
                var arguments = call.DecodeSignature(provider, null);
                if (arguments.Any(static argument => argument is null) || Target(reader, provider, call.Method) is not { } target)
                {
                    continue;
                }

                yield return (target.Type, target.Method, [.. arguments.Select(static argument => argument!)]);
            }
        }
    }

    private static (INamedTypeSymbol Type, string Method)? Target(MetadataReader reader, SymbolProvider provider, EntityHandle method)
    {
        EntityHandle owner;
        StringHandle name;
        if (method.Kind == HandleKind.MemberReference)
        {
            var member = reader.GetMemberReference((MemberReferenceHandle)method);
            (owner, name) = (member.Parent, member.Name);
        }
        else
        {
            var definition = reader.GetMethodDefinition((MethodDefinitionHandle)method);
            (owner, name) = (definition.GetDeclaringType(), definition.Name);
        }

        return provider.GetType(reader, owner) is INamedTypeSymbol type ? (type, reader.GetString(name)) : null;
    }

    /// <summary>Turns metadata signatures into symbols. What has no closed symbol becomes null.</summary>
    private sealed class SymbolProvider(Compilation compilation, IAssemblySymbol assembly) : ISignatureTypeProvider<ITypeSymbol?, object?>
    {
        public ITypeSymbol? GetType(MetadataReader reader, EntityHandle handle) => handle.Kind switch
        {
            HandleKind.TypeDefinition => GetTypeFromDefinition(reader, (TypeDefinitionHandle)handle, 0),
            HandleKind.TypeReference => GetTypeFromReference(reader, (TypeReferenceHandle)handle, 0),
            HandleKind.TypeSpecification => GetTypeFromSpecification(reader, null, (TypeSpecificationHandle)handle, 0),
            _ => null,
        };

        public ITypeSymbol? GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var definition = reader.GetTypeDefinition(handle);
            var name = reader.GetString(definition.Name);
            return definition.GetDeclaringType() is { IsNil: false } outer
                ? Nested(GetTypeFromDefinition(reader, outer, 0), name)
                : assembly.GetTypeByMetadataName(FullName(reader.GetString(definition.Namespace), name));
        }

        public ITypeSymbol? GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var reference = reader.GetTypeReference(handle);
            var name = reader.GetString(reference.Name);
            if (reference.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                return Nested(GetTypeFromReference(reader, (TypeReferenceHandle)reference.ResolutionScope, 0), name);
            }

            var fullName = FullName(reader.GetString(reference.Namespace), name);
            if (reference.ResolutionScope.Kind != HandleKind.AssemblyReference)
            {
                return assembly.GetTypeByMetadataName(fullName);
            }

            var scope = reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope).Name);
            var declaring = compilation.SourceModule.ReferencedAssemblySymbols.FirstOrDefault(candidate => candidate.Identity.Name == scope);
            return declaring?.GetTypeByMetadataName(fullName) ?? declaring?.ResolveForwardedType(fullName);
        }

        public ITypeSymbol? GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public ITypeSymbol? GetGenericInstantiation(ITypeSymbol? genericType, ImmutableArray<ITypeSymbol?> typeArguments)
        {
            // The arguments of a nested type start with those of the types around it.
            if (genericType is not INamedTypeSymbol { ContainingType: null } definition
                || definition.Arity != typeArguments.Length
                || typeArguments.Any(static argument => argument is null))
            {
                return null;
            }

            return definition.Construct([.. typeArguments.Select(static argument => argument!)]);
        }

        public ITypeSymbol? GetSZArrayType(ITypeSymbol? elementType) => elementType is null ? null : compilation.CreateArrayTypeSymbol(elementType);

        public ITypeSymbol? GetArrayType(ITypeSymbol? elementType, ArrayShape shape)
            => elementType is null ? null : compilation.CreateArrayTypeSymbol(elementType, shape.Rank);

        public ITypeSymbol? GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode == PrimitiveTypeCode.TypedReference
            ? null
            : compilation.GetTypeByMetadataName("System." + typeCode);

        public ITypeSymbol? GetModifiedType(ITypeSymbol? modifier, ITypeSymbol? unmodifiedType, bool isRequired) => unmodifiedType;

        public ITypeSymbol? GetPinnedType(ITypeSymbol? elementType) => elementType;

        public ITypeSymbol? GetGenericMethodParameter(object? genericContext, int index) => null;

        public ITypeSymbol? GetGenericTypeParameter(object? genericContext, int index) => null;

        public ITypeSymbol? GetByReferenceType(ITypeSymbol? elementType) => null;

        public ITypeSymbol? GetPointerType(ITypeSymbol? elementType) => null;

        public ITypeSymbol? GetFunctionPointerType(MethodSignature<ITypeSymbol?> signature) => null;

        private static string FullName(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

        private static INamedTypeSymbol? Nested(ITypeSymbol? outer, string name)
            => outer?.GetTypeMembers().FirstOrDefault(member => member.MetadataName == name);
    }
}
