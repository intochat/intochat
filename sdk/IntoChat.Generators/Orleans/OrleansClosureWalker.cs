using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace IntoChat.Generators.Orleans;

/// <summary>
/// Follows the lookup rules of Orleans' <c>CodecProvider</c> (10.4) over the referenced assemblies. It starts at the
/// result of every grain call and at every registered codec, and visits whatever those ask for.
/// </summary>
internal sealed class OrleansClosureWalker
{
    private const string Activators = "Orleans.Serialization.Activators.";
    private const string Cloning = "Orleans.Serialization.Cloning.";
    private const string Codecs = "Orleans.Serialization.Codecs.";
    private const string Holders = "Orleans.Serialization.ServiceCollectionExtensions+";
    private const string Serializers = "Orleans.Serialization.Serializers.";

    private static readonly string[] RegistrationAttributes =
    [
        "Orleans.RegisterSerializerAttribute",
        "Orleans.RegisterCopierAttribute",
        "Orleans.RegisterActivatorAttribute",
        "Orleans.RegisterConverterAttribute",
    ];

    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol _fieldCodec;
    private readonly INamedTypeSymbol _baseCodec;
    private readonly INamedTypeSymbol _valueSerializer;
    private readonly INamedTypeSymbol _deepCopier;
    private readonly INamedTypeSymbol _baseCopier;
    private readonly INamedTypeSymbol _activator;
    private readonly INamedTypeSymbol _converter;
    private readonly INamedTypeSymbol _addressable;

    /// <summary>The services Orleans registers as open generics, with the type it registers for them.</summary>
    private readonly Dictionary<ISymbol, INamedTypeSymbol> _openServices = new(SymbolEqualityComparer.Default);

    /// <summary>Per service, the types registered for a field type.</summary>
    private readonly Dictionary<ISymbol, Dictionary<ISymbol, List<INamedTypeSymbol>>> _manifest = new(SymbolEqualityComparer.Default);

    private readonly HashSet<ISymbol> _visited = new(SymbolEqualityComparer.Default);
    private readonly Queue<INamedTypeSymbol> _pending = new();
    private readonly Dictionary<string, string> _implementations = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, string> _services = new(StringComparer.Ordinal);

    private OrleansClosureWalker(Compilation compilation)
    {
        _compilation = compilation;
        _fieldCodec = Require(Codecs + "IFieldCodec`1");
        _baseCodec = Require(Serializers + "IBaseCodec`1");
        _valueSerializer = Require(Serializers + "IValueSerializer`1");
        _deepCopier = Require(Cloning + "IDeepCopier`1");
        _baseCopier = Require(Cloning + "IBaseCopier`1");
        _activator = Require(Activators + "IActivator`1");
        _converter = Require("Orleans.IConverter`2");
        _addressable = Require("Orleans.Runtime.IAddressable");

        _openServices[_fieldCodec] = Require(Holders + "FieldCodecHolder`1");
        _openServices[_baseCodec] = Require(Holders + "BaseCodecHolder`1");
        _openServices[_valueSerializer] = Require(Holders + "ValueSerializerHolder`1");
        _openServices[_deepCopier] = Require(Holders + "CopierHolder`1");
        _openServices[_baseCopier] = Require(Holders + "BaseCopierHolder`1");
        _openServices[_activator] = Require(Holders + "ActivatorHolder`1");
        foreach (var name in new[] { "Serializer`1", "ValueSerializer`1", "DeepCopier`1" })
        {
            var self = Require("Orleans.Serialization." + name);
            _openServices[self] = self;
        }
    }

    public static OrleansClosures Walk(Compilation compilation, CancellationToken ct)
    {
        // Codecs keep what they ask for in private fields, which a compilation does not import by default.
        var walker = new OrleansClosureWalker(compilation.WithOptions(
            compilation.Options.WithMetadataImportOptions(MetadataImportOptions.All)));
        walker.WalkAssemblies(ct);
        return new OrleansClosures(
            new EquatableArray<ClosedService>([.. walker._services.Select(static pair => new ClosedService(pair.Key, pair.Value))]),
            new EquatableArray<string>([.. walker._implementations.Values.OrderBy(static name => name, StringComparer.Ordinal)]));
    }

    private void WalkAssemblies(CancellationToken ct)
    {
        var orleans = _fieldCodec.ContainingAssembly.Identity.Name;
        var types = new List<INamedTypeSymbol>();
        var assemblies = new List<IAssemblySymbol>();
        foreach (var assembly in _compilation.SourceModule.ReferencedAssemblySymbols.Append(_compilation.Assembly))
        {
            ct.ThrowIfCancellationRequested();
            if (assembly.Identity.Name == orleans
                || assembly.Modules.Any(module => module.ReferencedAssemblies.Any(reference => reference.Name == orleans)))
            {
                assemblies.Add(assembly);
                Collect(assembly.GlobalNamespace, types);
            }
        }

        foreach (var type in types)
        {
            Register(type);
        }

        foreach (var type in types)
        {
            ct.ThrowIfCancellationRequested();
            AddRoots(type);
        }

        var requests = types.Where(static type => type.Arity > 0 && IsRequest(type)).ToArray();
        foreach (var assembly in assemblies)
        {
            ct.ThrowIfCancellationRequested();
            AddGenericCalls(assembly, requests);
        }

        while (_pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            RequestDependencies(_pending.Dequeue());
        }
    }

    private static void Collect(INamespaceOrTypeSymbol container, List<INamedTypeSymbol> types)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamedTypeSymbol type)
            {
                types.Add(type);
                Collect(type, types);
            }
            else if (member is INamespaceSymbol child)
            {
                Collect(child, types);
            }
        }
    }

    /// <summary>Mirrors <c>ConsumeMetadata</c>: what a type is registered for follows from its interfaces.</summary>
    private void Register(INamedTypeSymbol type)
    {
        if (!IsRegisteredWithOrleans(type))
        {
            return;
        }

        foreach (var face in type.AllInterfaces)
        {
            if (!IsManifestService(face.OriginalDefinition) || face.TypeArguments[0].SpecialType == SpecialType.System_Object)
            {
                continue;
            }

            if (!_manifest.TryGetValue(face.OriginalDefinition, out var byField))
            {
                _manifest[face.OriginalDefinition] = byField = new(SymbolEqualityComparer.Default);
            }

            var field = SearchKey(face.TypeArguments[0]);
            if (!byField.TryGetValue(field, out var registered))
            {
                byField[field] = registered = [];
            }

            registered.Add(type);
        }
    }

    private static bool IsRegisteredWithOrleans(INamedTypeSymbol type)
        => type is { TypeKind: TypeKind.Class, IsAbstract: false }
            && (type.ContainingNamespace.ToDisplayString().StartsWith("OrleansCodeGen", StringComparison.Ordinal)
                || RegistrationAttributes.Any(attribute => OsSymbolHelpers.HasAttribute(type, attribute)));

    private bool IsManifestService(INamedTypeSymbol definition)
        => Is(definition, _fieldCodec) || Is(definition, _baseCodec) || Is(definition, _valueSerializer)
            || Is(definition, _deepCopier) || Is(definition, _baseCopier) || Is(definition, _activator) || Is(definition, _converter);

    private void AddRoots(INamedTypeSymbol type)
    {
        // A grain call answers with Response<T>. The request class Orleans generates for it names T in its base type.
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.BaseType is { } parent && OsSymbolHelpers.FullName(parent) == "Orleans.Runtime.RequestBase")
            {
                foreach (var result in current.TypeArguments)
                {
                    RequestResult(result);
                }
            }
        }

        // For a grain interface of this compilation that class is generated next to us, so it is not visible yet.
        if (type.TypeKind == TypeKind.Interface && Is(type.ContainingAssembly, _compilation.Assembly) && IsAddressable(type))
        {
            foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.ReturnType is INamedTypeSymbol { Arity: 1 } task)
                {
                    RequestResult(task.TypeArguments[0]);
                }

                foreach (var parameter in method.Parameters)
                {
                    RequestValue(parameter.Type);
                }
            }
        }

        if (type.TypeKind != TypeKind.Class || HasTypeParameter(type))
        {
            return;
        }

        if (IsRegisteredWithOrleans(type))
        {
            Visit(type);
            foreach (var face in type.AllInterfaces.Where(face => IsManifestService(face.OriginalDefinition)))
            {
                RequestValue(face.TypeArguments[0]);
            }
        }
        else
        {
            RequestDependencies(type);
        }
    }

    /// <summary>A generic grain method carries the types its callers close it over, such as the bytes of memory storage.</summary>
    private void AddGenericCalls(IAssemblySymbol assembly, INamedTypeSymbol[] requests)
    {
        foreach (var (contract, name, arguments) in GenericCallReader.Read(_compilation, assembly))
        {
            if (contract.TypeKind != TypeKind.Interface || !IsAddressable(contract))
            {
                continue;
            }

            foreach (var method in contract.GetMembers(name).OfType<IMethodSymbol>().Where(method => method.Arity == arguments.Length))
            {
                var call = method.Construct([.. arguments]);
                foreach (var parameter in call.Parameters)
                {
                    RequestValue(parameter.Type);
                }

                if (call.ReturnType is INamedTypeSymbol { Arity: 1 } task)
                {
                    RequestResult(task.TypeArguments[0]);
                }
            }

            foreach (var request in requests.Where(request => request.Arity == arguments.Length && IsRequestOf(request, contract)))
            {
                var closed = request.Construct([.. arguments]);
                if (IsValid(closed))
                {
                    RequestValue(closed);
                }
            }
        }
    }

    private static bool IsRequest(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (OsSymbolHelpers.FullName(current) == "Orleans.Runtime.RequestBase")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Orleans names the grain interface in the alias of the request class it generates.</summary>
    private static bool IsRequestOf(INamedTypeSymbol request, INamedTypeSymbol contract)
        => request.GetAttributes()
            .Where(static attribute => attribute.AttributeClass?.Name == "CompoundTypeAliasAttribute")
            .SelectMany(static attribute => attribute.ConstructorArguments)
            .Where(static argument => argument.Kind == TypedConstantKind.Array)
            .SelectMany(static argument => argument.Values)
            .Any(value => value.Value is INamedTypeSymbol named && Is(named, contract));

    private void RequestResult(ITypeSymbol result)
    {
        if (!HasTypeParameter(result))
        {
            RequestValue(Require("Orleans.Serialization.Invocation.Response`1").Construct(result));
            RequestValue(result);
        }
    }

    /// <summary>A value is copied and serialized by its run-time type, whatever the member that holds it is typed as.</summary>
    private void RequestValue(ITypeSymbol type)
    {
        Resolve(_fieldCodec, type);
        Resolve(_deepCopier, type);
        Resolve(_activator, type);
    }

    /// <summary>A codec asks the container for what it takes in its constructor or keeps in a field.</summary>
    private void RequestDependencies(INamedTypeSymbol type)
    {
        foreach (var parameter in type.InstanceConstructors.SelectMany(static constructor => constructor.Parameters))
        {
            Request(parameter.Type);
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var field in current.GetMembers().OfType<IFieldSymbol>().Where(static field => !field.IsStatic))
            {
                Request(field.Type);
            }
        }
    }

    private void Request(ITypeSymbol requested)
    {
        if (requested is not INamedTypeSymbol { Arity: > 0 } type || HasTypeParameter(type))
        {
            return;
        }

        if (!_openServices.TryGetValue(type.OriginalDefinition, out var registered))
        {
            // Generated code may hold a closed codec directly instead of its interface.
            if (type.TypeKind == TypeKind.Class && type.AllInterfaces.Any(face => IsManifestService(face.OriginalDefinition)))
            {
                Visit(type);
            }

            return;
        }

        var field = type.TypeArguments[0];
        var implementation = registered.Construct(field);
        if (field.IsValueType)
        {
            _services[AssemblyQualifiedName(type)] = AssemblyQualifiedName(implementation);
        }

        if (Is(implementation, type))
        {
            Visit(type);
        }
        else
        {
            Keep(implementation);
            Resolve(type.OriginalDefinition, field);
        }
    }

    /// <summary>Mirrors <c>CreateCodecInstance</c>, <c>CreateCopierInstance</c> and their siblings.</summary>
    private void Resolve(INamedTypeSymbol service, ITypeSymbol field)
    {
        if (HasTypeParameter(field)
            || field.TypeKind is TypeKind.Error or TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Dynamic
            || field.SpecialType == SpecialType.System_Object
            || field.IsRefLikeType
            || !_visited.Add(service.Construct(field)))
        {
            return;
        }

        if (field is INamedTypeSymbol { TypeKind: TypeKind.Interface, Arity: > 0 } contract)
        {
            ResolveCollectionsBehind(service, contract);
        }

        foreach (var registered in Registered(service, field))
        {
            Visit(registered);
        }

        if (Is(service, _activator))
        {
            Visit(Require(Activators + (field.IsValueType ? "DefaultValueTypeActivator`1" : "DefaultReferenceTypeActivator`1")).Construct(field));
            return;
        }

        if (Is(service, _fieldCodec))
        {
            foreach (var codec in Registered(_baseCodec, field))
            {
                Visit(codec);
                Visit(Require(Serializers + "ConcreteTypeSerializer`2").Construct(field, codec));
            }

            foreach (var serializer in Registered(_valueSerializer, field))
            {
                Visit(serializer);
                Visit(Require(Serializers + "ValueSerializer`2").Construct(field, serializer));
            }
        }

        foreach (var converter in Registered(_converter, field))
        {
            var conversion = converter.AllInterfaces.First(face => Is(face.OriginalDefinition, _converter) && Is(face.TypeArguments[0], field));
            Visit(converter);
            Visit(Require(Serializers + (field.IsValueType ? "ValueTypeSurrogateCodec`3" : "SurrogateCodec`3"))
                .Construct(field, conversion.TypeArguments[1], converter));
        }

        ResolveByKind(service, field);
    }

    private void ResolveByKind(INamedTypeSymbol service, ITypeSymbol field)
    {
        var copies = Is(service, _deepCopier);
        if (field is IArrayTypeSymbol array)
        {
            var name = (array.Rank == 1 ? "Array" : "MultiDimensionalArray") + (copies ? "Copier`1" : "Codec`1");
            Visit(Require(Codecs + name).Construct(array.ElementType));
        }
        else if (field is INamedTypeSymbol { EnumUnderlyingType: { } underlying })
        {
            Resolve(service, underlying);
        }
        else if (IsAddressable(field))
        {
            Visit(Require("Orleans.Runtime.TypedGrainReference" + (copies ? "Copier`1" : "Codec`1")).Construct(field));
        }
        else if (field is { IsReferenceType: true, BaseType: { } parent })
        {
            Resolve(service, parent);
        }
    }

    /// <summary>A member typed as a collection interface is serialized as the collection it holds.</summary>
    private void ResolveCollectionsBehind(INamedTypeSymbol service, INamedTypeSymbol contract)
    {
        if (!_manifest.TryGetValue(service, out var byField))
        {
            return;
        }

        foreach (var candidate in byField.Keys.OfType<INamedTypeSymbol>())
        {
            if (candidate.TypeKind != TypeKind.Interface && candidate.Arity == contract.Arity && candidate.IsDefinition)
            {
                var collection = candidate.Construct([.. contract.TypeArguments]);
                if (collection.AllInterfaces.Any(face => Is(face, contract)))
                {
                    Resolve(service, collection);
                }
            }
        }

        var array = _compilation.CreateArrayTypeSymbol(contract.TypeArguments[0]);
        if (array.AllInterfaces.Any(face => Is(face, contract)))
        {
            Resolve(service, array);
        }
    }

    private IEnumerable<INamedTypeSymbol> Registered(INamedTypeSymbol service, ITypeSymbol field)
    {
        if (!_manifest.TryGetValue(service, out var byField) || !byField.TryGetValue(SearchKey(field), out var registered))
        {
            yield break;
        }

        foreach (var type in registered)
        {
            if (type.Arity == 0)
            {
                yield return type;
            }
            else if (field is INamedTypeSymbol named && named.Arity == type.Arity)
            {
                yield return type.Construct([.. named.TypeArguments]);
            }
        }
    }

    private void Visit(INamedTypeSymbol implementation)
    {
        if (IsValid(implementation) && _visited.Add(implementation))
        {
            Keep(implementation);
            _pending.Enqueue(implementation);
        }
    }

    private void Keep(INamedTypeSymbol implementation)
    {
        // Forms that differ only in reference types share native code, so one of them is enough.
        var sharedCode = ReflectionName(implementation, SharedCodeName);
        if (implementation.Arity > 0 && !_implementations.ContainsKey(sharedCode))
        {
            _implementations.Add(sharedCode, AssemblyQualifiedName(implementation));
        }
    }

    /// <summary>Orleans cannot build a form that breaks a constraint either, such as an activator of a nullable.</summary>
    private bool IsValid(INamedTypeSymbol type)
        => type.TypeParameters.Zip(type.TypeArguments, (parameter, argument) =>
            (!parameter.HasValueTypeConstraint || (argument.IsValueType && argument.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T))
            && (!parameter.HasReferenceTypeConstraint || argument.IsReferenceType)
            && parameter.ConstraintTypes.All(constraint => HasTypeParameter(constraint)
                || _compilation.ClassifyCommonConversion(argument, constraint) is { Exists: true, IsImplicit: true })).All(static valid => valid);

    private bool IsAddressable(ITypeSymbol type)
        => Is(type, _addressable) || type.AllInterfaces.Any(face => Is(face, _addressable));

    private static ITypeSymbol SearchKey(ITypeSymbol type)
        => type is INamedTypeSymbol { Arity: > 0 } ? type.OriginalDefinition : type;

    private static bool HasTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => HasTypeParameter(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(HasTypeParameter)
            || (named.ContainingType is { } outer && HasTypeParameter(outer)),
        _ => false,
    };

    private static bool Is(ISymbol left, ISymbol right) => SymbolEqualityComparer.Default.Equals(left, right);

    private INamedTypeSymbol Require(string metadataName)
        => _compilation.GetTypeByMetadataName(metadataName)
            ?? throw new InvalidOperationException(
                $"Orleans type '{metadataName}' was not found. Compare OrleansClosureWalker with the CodecProvider of this Orleans version.");

    private static string SharedCodeName(ITypeSymbol type)
        => type.IsReferenceType ? "class" : ReflectionName(type, SharedCodeName);

    private static string AssemblyQualifiedName(ITypeSymbol type)
        => ReflectionName(type, static argument => "[" + AssemblyQualifiedName(argument) + "]") + ", " + DeclaringAssembly(type).Identity.Name;

    private static IAssemblySymbol DeclaringAssembly(ITypeSymbol type)
        => type is IArrayTypeSymbol array ? DeclaringAssembly(array.ElementType) : type.ContainingAssembly;

    private static string ReflectionName(ITypeSymbol type, Func<ITypeSymbol, string> argumentName)
    {
        if (type is IArrayTypeSymbol array)
        {
            return ReflectionName(array.ElementType, argumentName) + "[" + new string(',', array.Rank - 1) + "]";
        }

        var path = new Stack<string>();
        var arguments = new List<ITypeSymbol>();
        for (var current = (INamedTypeSymbol)type; current is not null; current = current.ContainingType)
        {
            path.Push(current.MetadataName);
            arguments.InsertRange(0, current.TypeArguments);
        }

        var name = string.Join("+", path);
        if (type.ContainingNamespace is { IsGlobalNamespace: false } ns)
        {
            name = ns.ToDisplayString() + "." + name;
        }

        return arguments.Count == 0 ? name : name + "[" + string.Join(",", arguments.Select(argumentName)) + "]";
    }
}
