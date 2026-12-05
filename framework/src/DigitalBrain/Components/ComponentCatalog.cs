using System.Collections.Concurrent;
using DigitalBrain.Kernel;

namespace DigitalBrain.Components;

/// <summary>
/// Process-wide aggregate root for component registrations populated by generated <c>[ModuleInitializer]</c> methods.
/// </summary>
public static class ComponentCatalog
{
    private static readonly ConcurrentDictionary<ComponentId, ComponentRegistration> ById = new();
    private static readonly ConcurrentDictionary<Type, ComponentRegistration> ByType = new();

    /// <summary>Registers a module component and its provided contract types.</summary>
    public static void RegisterModule<TModule>(string id, params Type[] provides)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(provides);

        var componentId = new ComponentId("module." + id);
        var distinctProvides = provides.Distinct().ToArray();
        var registration = new ModuleRegistration(componentId, typeof(TModule), distinctProvides);

        ById.AddOrUpdate(componentId, registration, (_, existing) => existing is ModuleRegistration mod
            ? mod with { Provides = [.. mod.Provides.Concat(distinctProvides).Distinct()] }
            : registration);
        ByType[typeof(TModule)] = ById[componentId];

        ComponentRegistry.Register(typeof(TModule), componentId);
        ComponentManifests.Register(typeof(TModule), new ComponentManifest(
            componentId,
            Kind: ComponentKind.Module,
            Provides: distinctProvides));
    }

    /// <summary>Registers an application or screen component with optional face, reactions, and signal handlers.</summary>
    public static void RegisterApp<TApp>(string id, Action<AppRegistrationBuilder<TApp>>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var builder = new AppRegistrationBuilder<TApp>();
        configure?.Invoke(builder);

        var componentId = new ComponentId(id);
        var registration = builder.Build(componentId);

        ById[componentId] = registration;
        ByType[typeof(TApp)] = registration;

        ComponentRegistry.Register(typeof(TApp), componentId);
        ComponentManifests.Register(typeof(TApp), new ComponentManifest(
            componentId,
            Face: registration.Face,
            Kind: ComponentKind.App,
            Reacts: [.. registration.Reacts]));

        if (registration.Handlers.Count > 0)
        {
            var screenHandlers = new Dictionary<string, ScreenSignalHandler>(registration.Handlers.Count, StringComparer.Ordinal);
            foreach (var (alias, handler) in registration.Handlers)
            {
                screenHandlers[alias.Value] = new ScreenSignalHandler(handler.SignalType, handler.Dispatch);
            }

            ScreenSignals.Register(typeof(TApp), screenHandlers);
        }
    }

    /// <summary>Registers a synapse-driven unit component and the signal types it reacts to.</summary>
    public static void RegisterUnit(string alias, params Type[] reactsTo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(reactsTo);

        var componentId = new ComponentId("unit." + alias);
        var distinctReacts = reactsTo.Distinct().ToArray();
        var registration = new UnitRegistration(componentId, distinctReacts);

        ById.AddOrUpdate(componentId, registration, (_, existing) => existing is UnitRegistration unit
            ? unit with { Reacts = [.. unit.Reacts.Concat(distinctReacts).Distinct()] }
            : registration);

        ComponentManifests.Register(new ComponentManifest(
            componentId,
            Kind: ComponentKind.Unit,
            Reacts: distinctReacts));
    }

    /// <summary>Returns the registration for <paramref name="id"/>, or <c>null</c> if none.</summary>
    public static ComponentRegistration? Find(ComponentId id)
        => ById.TryGetValue(id, out var registration) ? registration : null;

    /// <summary>Returns the registration for <paramref name="clrType"/>, or <c>null</c> if none.</summary>
    public static ComponentRegistration? Find(Type clrType)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        return ByType.TryGetValue(clrType, out var registration) ? registration : null;
    }

    /// <summary>Returns all registered components.</summary>
    public static IReadOnlyCollection<ComponentRegistration> All => [.. ById.Values];
}
