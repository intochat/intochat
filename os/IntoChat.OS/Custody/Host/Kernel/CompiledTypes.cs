using IntoChat.Sdk.Sandbox.Hosting;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Host.Modules;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Neurons;

namespace IntoChat.Host.Kernel;

public sealed class CompiledTypes : ICompiledTypes
{
    private readonly Dictionary<string, Type> _neurons;
    private readonly HashSet<string> _screenTypes;
    private BrainType[]? _addressed;

    public CompiledTypes(ModuleInventory modules, IEnumerable<IModuleTypeSource> sources, IEnumerable<Assembly>? screenAssemblies = null)
        : this(
            modules.ContractAssemblies(),
            (screenAssemblies ?? []).Concat(modules.ModuleAssemblies()),
            type => modules.DeclaringType(type)?.Id.FullName ?? type.Assembly.GetName().Name!,
            modules.Modules,
            sources)
    {
    }

    public CompiledTypes(IEnumerable<Assembly> assemblies, IEnumerable<Assembly>? screenAssemblies = null)
        : this(assemblies, screenAssemblies ?? [], type => type.Assembly.GetName().Name!, [], []) { }

    private CompiledTypes(
        IEnumerable<Assembly> assemblies,
        IEnumerable<Assembly> screenAssemblies,
        Func<Type, string> provider,
        IReadOnlyList<IntoChat.Software.SoftwareDescriptor> modules,
        IEnumerable<IModuleTypeSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var contractAssemblies = assemblies.Distinct().ToArray();
        var visible = CollectVisibleTypes(contractAssemblies);
        _neurons = visible.Where(IsNeuron).ToDictionary(static type => type.FullName!, StringComparer.Ordinal);
        var aliases = BuildNeuronAliasMap(_neurons.Values);
        var screens = CollectScreens(contractAssemblies.Concat(screenAssemblies).Distinct(), aliases, provider);
        _screenTypes = new HashSet<string>(screens.Keys, StringComparer.Ordinal);

        Entries = BuildEntries(aliases, screens, visible, modules, [.. sources], provider);
        Assemblies = [.. new[] { typeof(Signal).Assembly, typeof(IntoChat.Software.ISoftware).Assembly }.Concat(_neurons.Values.Select(static type => type.Assembly)).Distinct()];
    }

    public BrainType[] Entries { get; }

    public Assembly[] Assemblies { get; }

    public Type Contract(string name) => _neurons.TryGetValue(name, out var contract)
        ? contract
        : throw new ArgumentException($"{name} is not a neuron contract of this brain.");

    public BrainType[] Addressed(Func<Type, string?> stillGrainType)
    {
        ArgumentNullException.ThrowIfNull(stillGrainType);
        return _addressed ??= [.. Entries.Select(entry =>
            entry.Kind == TypeKind.Neuron
            && !_screenTypes.Contains(entry.Name)
            && TypeOf(stillGrainType, _neurons[entry.Name]) is { } type
                ? entry with { Alias = type }
                : entry)];
    }

    private static Type[] CollectVisibleTypes(Assembly[] contractAssemblies)
        => [.. contractAssemblies.SelectMany(static assembly =>
            {
                var registered = AssemblyTypeRegistry.GetTypes(assembly);
                var result = new List<Type>(registered.Length);
                for (var i = 0; i < registered.Length; i++)
                {
                    if (registered[i].Type.IsPublic || registered[i].Type.IsNestedPublic) { result.Add(registered[i].Type); }
                }
                return result;
            })
            .Concat([
                typeof(IntoChat.ViewChanged),
                typeof(IntoChat.Sdk.Tools.Confirmation.ConfirmationRequested),
                typeof(IntoChat.Sdk.Tools.Confirmation.ConfirmationAnswered),
                typeof(IntoChat.Sdk.Settings.NotificationSent),
            ])
            .Distinct()];

    private static Dictionary<string, Type> BuildNeuronAliasMap(IEnumerable<Type> contracts)
    {
        var aliases = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var contract in contracts)
        {
            var alias = NeuronAliasOf(contract);
            if (string.IsNullOrWhiteSpace(alias))
            {
                throw new InvalidOperationException($"Public neuron contract {contract.FullName} requires a [NeuronAlias] or [Alias].");
            }

            if (!aliases.TryAdd(alias, contract))
            {
                throw new InvalidOperationException($"Duplicate neuron alias '{alias}'.");
            }
        }

        return aliases;
    }

    private Dictionary<string, (Type ScreenClass, string Provider)> CollectScreens(
        IEnumerable<Assembly> assemblies,
        Dictionary<string, Type> aliases,
        Func<Type, string> provider)
    {
        var screens = new Dictionary<string, (Type ScreenClass, string Provider)>(StringComparer.Ordinal);
        foreach (var assembly in assemblies)
        {
            foreach (var preserved in AssemblyTypeRegistry.GetTypes(assembly))
            {
                var type = preserved.Type;
                if ((!type.IsPublic && !type.IsNestedPublic) || !IsScreenNeuron(preserved, out var screenType, out var screenContract) || aliases.ContainsKey(screenType))
                {
                    continue;
                }

                if (screens.TryAdd(screenType, (type, provider(type))))
                {
                    _ = _neurons.TryAdd(screenType, screenContract);
                }
            }
        }

        return screens;
    }

    private static BrainType[] BuildEntries(
        Dictionary<string, Type> aliases,
        Dictionary<string, (Type ScreenClass, string Provider)> screens,
        Type[] visible,
        IReadOnlyList<IntoChat.Software.SoftwareDescriptor> modules,
        IModuleTypeSource[] typeSources,
        Func<Type, string> provider)
        =>
        [
            .. aliases.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(pair => Neuron(pair.Value, pair.Key, provider(pair.Value))),
            .. screens.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(pair => ScreenNeuron(pair.Value.ScreenClass, pair.Key, pair.Value.Provider)),
            .. visible.Where(IsSignal).OrderBy(static type => type.FullName, StringComparer.Ordinal).Select(signal => Signal(signal, provider(signal))),
            .. modules.SelectMany(module => typeSources.SelectMany(source => source.TypesOf(module))),
        ];

    private static string? TypeOf(Func<Type, string?> stillGrainType, Type contract)
        => PlainNeuronContracts.Is(contract) ? PlainNeuronContracts.TypeOf(contract) : stillGrainType(contract);

    private static bool IsNeuron(Type type)
        => PlainNeuronContracts.Is(type) && !type.IsDefined(typeof(IntoChat.Access.InternalAttribute), inherit: false);

    private static bool IsScreenNeuron(PreservedType preserved, out string screenType, out Type screenContract)
    {
        var type = preserved.Type;
        if (type.IsClass && !type.IsAbstract
            && !type.IsDefined(typeof(IntoChat.Access.InternalAttribute), inherit: false))
        {
            var resolvedType = type.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type;
            if (string.IsNullOrWhiteSpace(resolvedType))
            {
                resolvedType = ScreenAliasOf(type);
            }

            if (!string.IsNullOrWhiteSpace(resolvedType))
            {
                var iface = preserved.Type.GetInterfaces().FirstOrDefault(static i =>
                    string.Equals(i.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias, "screen", StringComparison.Ordinal));
                if (iface is not null)
                {
                    screenType = resolvedType!;
                    screenContract = iface;
                    return true;
                }
            }
        }

        screenType = string.Empty;
        screenContract = typeof(object);
        return false;
    }

    private static string? ScreenAliasOf(Type screenClass)
    {
        foreach (var attribute in screenClass.GetCustomAttributes(inherit: false))
        {
            var attributeType = attribute.GetType();
            if (!string.Equals(attributeType.Name, "ScreenAttribute", StringComparison.Ordinal)) { continue; }
            if (AssemblyTypeRegistry.TryGetPreserved(attributeType, out var pa)
                && pa.Type.GetProperty("Alias", BindingFlags.Public | BindingFlags.Instance)?.GetValue(attribute) is string alias
                && !string.IsNullOrWhiteSpace(alias))
            {
                return alias;
            }
        }
        return null;
    }

    private static bool IsSignal(Type type)
        => !type.IsAbstract && typeof(Signal).IsAssignableFrom(type) && type != typeof(Signal)
            && type.IsDefined(typeof(SignalAttribute), inherit: false);

    private static string[] MethodsOf(Type contract)
    {
        if (!AssemblyTypeRegistry.TryGetPreserved(contract, out var preserved)) { return []; }
        return [.. new[] { preserved.Type }.Concat(preserved.Type.GetInterfaces())
            .SelectMany(static type => AssemblyTypeRegistry.TryGetPreserved(type, out var pt)
                ? pt.Type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                : [])
            .Where(static method => !method.IsSpecialName)
            .Select(static method => method + (method.GetCustomAttribute<DescriptionAttribute>() is { } description ? " — " + description.Description : ""))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static BrainType Neuron(Type contract, string alias, string provider)
    {
        var name = contract.Name.StartsWith('I') ? contract.Name[1..] : contract.Name;
        var bases = AssemblyTypeRegistry.TryGetPreserved(contract, out var preserved)
            ? preserved.Type.GetInterfaces().Where(IsNeuron).Select(static type => type.FullName!).Order(StringComparer.Ordinal).ToArray()
            : [];
        return new(contract.FullName!, alias, TypeKind.Neuron, provider,
            contract.GetCustomAttribute<DescriptionAttribute>()?.Description ?? name, MethodsOf(contract), bases);
    }

    private static BrainType ScreenNeuron(Type screenClass, string alias, string provider)
    {
        var description = screenClass.GetCustomAttribute<DescriptionAttribute>()?.Description
            ?? ScreenTitleOf(screenClass)
            ?? screenClass.Name;
        var screenContract = AssemblyTypeRegistry.TryGetPreserved(screenClass, out var preserved)
            ? preserved.Type.GetInterfaces().FirstOrDefault(static i =>
                string.Equals(i.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias, "screen", StringComparison.Ordinal))
            : null;
        var methods = screenContract is not null ? MethodsOf(screenContract) : [];
        return new(alias, alias, TypeKind.Neuron, provider, description, methods, screenContract?.FullName is { } fullName ? [fullName] : []);
    }

    private static string? ScreenTitleOf(Type screenClass)
    {
        foreach (var attribute in screenClass.GetCustomAttributes(inherit: false))
        {
            var attributeType = attribute.GetType();
            if (!string.Equals(attributeType.Name, "ScreenAttribute", StringComparison.Ordinal)) { continue; }
            if (AssemblyTypeRegistry.TryGetPreserved(attributeType, out var pa)
                && pa.Type.GetProperty("Title", BindingFlags.Public | BindingFlags.Instance)?.GetValue(attribute) is string title
                && !string.IsNullOrWhiteSpace(title))
            {
                return title;
            }
        }
        return null;
    }

    private static BrainType Signal(Type signal, string provider)
        => new(signal.FullName!, NeuronAliasOf(signal) ?? signal.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signal.FullName!, TypeKind.Signal, provider,
            signal.GetCustomAttribute<DescriptionAttribute>()?.Description ?? signal.Name,
            AssemblyTypeRegistry.TryGetPreserved(signal, out var preserved)
                ? [.. preserved.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(static property => property.DeclaringType != typeof(Signal))
                    .Select(static property => TypeName(property.PropertyType) + " " + property.Name)]
                : [], []);

    private static string TypeName(Type type) => type.IsGenericType
        ? type.Name.Split('`')[0] + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">"
        : type.Name;

    private static string? NeuronAliasOf(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var alias = current.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias;
            if (alias is not null)
            {
                return alias;
            }
        }

        return null;
    }
}
