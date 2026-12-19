using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.Modules;

namespace IntoChat.OS.Kernel.AspireServer;

public sealed class IntoChatOSServerBuilder
{
    private readonly Dictionary<string, OsModule> _modules = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action<IServiceCollection>> _serviceActions = [];
    private readonly List<Type> _neuronModules = [];
    private ILicenseCheck? _licenseCheck;

    internal bool Dashboard { get; private set; }
    internal IReadOnlyList<Type> NeuronModules => _neuronModules;

    public IntoChatOSServerBuilder AddModule<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            | DynamicallyAccessedMemberTypes.PublicMethods
            | DynamicallyAccessedMemberTypes.PublicProperties
            | DynamicallyAccessedMemberTypes.PublicFields)] TModule>()
        where TModule : class, new()
        => AddModule(OsModule.FromDigital(typeof(TModule)));

    public IntoChatOSServerBuilder AddModule(OsModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var id = module.Id.ToString();
        if (!_modules.TryAdd(id, module)) { throw new InvalidOperationException($"Module '{id}' is already registered."); }
        return this;
    }

    public IntoChatOSServerBuilder ConfigureServices(Action<IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _serviceActions.Add(configure);
        return this;
    }

    internal void ApplyServiceActions(IServiceCollection services)
    {
        foreach (var action in _serviceActions) { action(services); }
    }

    public IntoChatOSServerBuilder UseLicenseCheck(ILicenseCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        _licenseCheck = check;
        return this;
    }

    public IntoChatOSServerBuilder UseOrleansDashboard() { Dashboard = true; return this; }

    public IntoChatOSServerBuilder AddNeuronModule(Type moduleType)
    {
        ArgumentNullException.ThrowIfNull(moduleType);
        if (!typeof(Module).IsAssignableFrom(moduleType))
        {
            throw new ArgumentException($"{moduleType.FullName} is not a DigitalBrain module.", nameof(moduleType));
        }

        if (!_neuronModules.Contains(moduleType)) { _neuronModules.Add(moduleType); }
        return this;
    }

    public IntoChatOSServerBuilder AddNeuronModule<TModule>() where TModule : Module => AddNeuronModule(typeof(TModule));

    public ModuleSelection SelectModules(IConfiguration configuration)
    {
        var sections = configuration.GetSection(ModuleConfiguration.ModulesSectionName).GetChildren().ToArray();
        EnsureSelectedModulesRegistered(sections);
        var disabled = sections.Where(section => section.GetValue<bool?>("Enabled") == false)
            .Select(section => section.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return EvaluateModules(configuration, disabled);
    }

    private void EnsureSelectedModulesRegistered(IConfigurationSection[] sections)
    {
        var registered = _modules.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sections)
        {
            if (section.GetValue<bool?>("Enabled") == true && !registered.Contains(section.Key))
            {
                throw new InvalidOperationException($"Selected module '{section.Key}' is not registered in this server.");
            }
        }
    }

    private ModuleSelection EvaluateModules(IConfiguration configuration, HashSet<string> disabled)
    {
        var modules = new List<OsModule>();
        var statuses = new List<ModuleStatus>();
        foreach (var (key, module) in _modules)
        {
            if (disabled.Contains(key)) { statuses.Add(new ModuleStatus(module.Id, ModuleState.Disabled, null)); continue; }
            if (module.LicenseProduct is { } product && Unlicensed(module, product, configuration) is { } reason)
            {
                if (configuration.GetValue<bool?>(ModuleConfiguration.ModuleSection(key) + ":Required") == true)
                {
                    throw new InvalidOperationException($"Module '{key}' is required but unlicensed: {reason}");
                }

                statuses.Add(new ModuleStatus(module.Id, ModuleState.Unlicensed, reason));
                continue;
            }

            modules.Add(module);
            statuses.Add(new ModuleStatus(module.Id, ModuleState.Active, null));
        }

        return new ModuleSelection([.. modules], [.. statuses]);
    }

    private string? Unlicensed(OsModule module, string product, IConfiguration configuration)
    {
        var result = _licenseCheck?.Check(module.Id, new LicenseContext(configuration, product))
            ?? new LicenseResult(false, null, null, "missing");
        if (result.Valid) { return null; }
        return "license: " + (result.Reason is "missing" or "invalid" or "expired" ? result.Reason : "invalid");
    }
}

public readonly record struct ModuleSelection(OsModule[] Modules, ModuleStatus[] Statuses);
