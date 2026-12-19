using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Capabilities.Compute;

public sealed class ModulePriceListRegistration(string moduleId, Type priceListType, ExternalOperationDescriptor[] operations)
{
    private readonly ExternalOperationDescriptor[] _operations = [.. operations];
    public string ModuleId { get; } = moduleId;
    public Type PriceListType { get; } = priceListType;
    public ExternalOperationDescriptor[] Operations => [.. _operations];
}

public sealed class ModulePriceListRegistry
{
    private readonly Dictionary<string, (ModulePriceListRegistration Owner, ExternalOperationDescriptor Operation)> _operations = new(StringComparer.Ordinal);

    public ModulePriceListRegistry(IEnumerable<ModulePriceListRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        foreach (var registration in registrations)
        {
            foreach (var operation in registration.Operations)
            {
                if (!_operations.TryAdd(operation.Name, (registration, operation)))
                { throw new InvalidOperationException($"External operation '{operation.Name}' has multiple owners."); }
            }
        }
    }

    public ModulePriceListRegistration Resolve(string operation) => Find(operation).Owner;
    public ExternalOperationDescriptor GetOperation(string operation) => Find(operation).Operation;

    private (ModulePriceListRegistration Owner, ExternalOperationDescriptor Operation) Find(string operation)
        => _operations.TryGetValue(operation, out var declaration)
            ? declaration
            : throw new InvalidOperationException($"External operation '{operation}' is not declared by a module.");
}

public static class ModulePriceLists
{
    public static IServiceCollection AddModulePriceList<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPriceList>(
        this IServiceCollection services, string moduleId, ExternalOperationDescriptor[] operations)
        where TPriceList : class, IPriceList
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(operations);
        var (names, declared) = ValidateOperations(operations);
        var registrations = services.Where(d => d.ServiceType == typeof(ModulePriceListRegistration))
            .Select(d => d.ImplementationInstance as ModulePriceListRegistration ?? throw new InvalidOperationException("Module price lists must be registered with AddModulePriceList.")).ToArray();
        if (HasMatchingRegistration<TPriceList>(registrations, moduleId, names, declared)) { return services; }
        ValidateServiceDescriptors<TPriceList>(services, registrations);
        services.TryAddSingleton<TPriceList>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPriceList, TPriceList>(sp => sp.GetRequiredService<TPriceList>()));
        _ = services.AddSingleton(new ModulePriceListRegistration(moduleId, typeof(TPriceList), declared));
        services.TryAddSingleton<ModulePriceListRegistry>();
        return services;
    }

    private static (HashSet<string> Names, ExternalOperationDescriptor[] Declared) ValidateOperations(ExternalOperationDescriptor[] operations)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var operation in operations)
        {
            ArgumentNullException.ThrowIfNull(operation);
            ValidateToken(operation.Name, nameof(operations));
            ValidateToken(operation.Integration, nameof(operations));
            ValidateToken(operation.Unit, nameof(operations));
            if (!names.Add(operation.Name)) { throw new InvalidOperationException($"External operation '{operation.Name}' is declared more than once."); }
        }
        return (names, [.. operations.OrderBy(o => o.Name, StringComparer.Ordinal)]);
    }

    private static bool HasMatchingRegistration<TPriceList>(
        ModulePriceListRegistration[] registrations, string moduleId, HashSet<string> names, ExternalOperationDescriptor[] declared)
    {
        foreach (var registration in registrations)
        {
            if (registration.ModuleId == moduleId)
            {
                if (registration.PriceListType == typeof(TPriceList) && registration.Operations.SequenceEqual(declared)) { return true; }
                throw new InvalidOperationException($"Module '{moduleId}' has conflicting price-list declarations.");
            }
            if (registration.Operations.Any(op => names.Contains(op.Name))) { throw new InvalidOperationException("External operation ownership overlaps between modules."); }
        }
        return false;
    }

    private static void ValidateServiceDescriptors<TPriceList>(IServiceCollection services, ModulePriceListRegistration[] registrations)
    {
        if (services.Any(d => !d.IsKeyedService && d.ServiceType == typeof(TPriceList) && d.Lifetime != ServiceLifetime.Singleton))
        {
            throw new InvalidOperationException($"Module price list '{typeof(TPriceList).Name}' must be registered as a singleton.");
        }
        if (!registrations.Any(r => r.PriceListType == typeof(TPriceList))
            && services.Any(d => !d.IsKeyedService && d.ServiceType == typeof(IPriceList)
                && (d.ImplementationType == typeof(TPriceList) || d.ImplementationInstance is TPriceList
                    || d.ImplementationFactory?.GetType().GenericTypeArguments.LastOrDefault() == typeof(TPriceList))))
        {
            throw new InvalidOperationException($"Register '{typeof(TPriceList).Name}' through AddModulePriceList so concrete and IPriceList resolution share one singleton.");
        }
    }

    private static void ValidateToken(string value, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128
            || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '.' and not '_' and not '-' and not '/'))
        { throw new ArgumentException("Operation names, integrations and units must be canonical tokens of at most 128 characters.", parameter); }
    }
}
