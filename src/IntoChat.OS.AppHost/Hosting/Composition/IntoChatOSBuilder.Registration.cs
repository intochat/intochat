using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public sealed partial class IntoChatOSBuilder
{
    public IntoChatOSBuilder WithModule(
        DigitalBrain.Modules.Module module,
        IIntoChatOSModuleHosting? hosting = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        return Register(HostedModuleId.Of(module.GetType()), module.GetType(), hosting, settings);
    }

    public IntoChatOSBuilder WithModule<TModule>() where TModule : class, new()
        => Register(HostedModuleId.Of(typeof(TModule)), typeof(TModule), null, null);

    public IntoChatOSBuilder WithHosting(IIntoChatOSModuleHosting hosting, IReadOnlyDictionary<string, string?>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(hosting);
        return Register(hosting.Module, null, hosting, settings);
    }

    public IntoChatOSBuilder WithHosting<THosting>() where THosting : IIntoChatOSModuleHosting, new()
        => WithHosting(new THosting());

    public IntoChatOSBuilder WithHosting<THosting, TOptions>(Action<TOptions>? configure = null)
        where THosting : IIntoChatOSModuleHosting, new() where TOptions : class, IModuleOptions, new()
    {
        var hosting = new THosting();
        var options = new TOptions();
        configure?.Invoke(options);
        ModuleOptionsSerialization.Validate(options, hosting.Module.ToString());
        return WithHosting(hosting, HostingModuleOptions.Flatten(options, hosting.Module.ToString()));
    }

    public IntoChatOSBuilder WithHosting<THosting, TOptions>(TOptions options)
        where THosting : IIntoChatOSModuleHosting, new()
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(options);
        var hosting = new THosting();
        ModuleOptionsSerialization.Validate(options, hosting.Module.ToString());
        return WithHosting(hosting, HostingModuleOptions.Flatten(options, hosting.Module.ToString()));
    }

    public IntoChatOSBuilder WithModule<TModule, TOptions>(Action<TOptions> configure)
        where TModule : class, new() where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        var id = HostedModuleId.Of(typeof(TModule));
        var options = new TOptions();
        configure(options);
        ModuleOptionsSerialization.Validate(options, id.ToString());
        return Register(id, typeof(TModule), null, HostingModuleOptions.Flatten(options, id.ToString()));
    }

    public IntoChatOSBuilder WithModule<TModule, TOptions>(TOptions options)
        where TModule : class, new() where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(options);
        var id = HostedModuleId.Of(typeof(TModule));
        ModuleOptionsSerialization.Validate(options, id.ToString());
        return Register(id, typeof(TModule), null, HostingModuleOptions.Flatten(options, id.ToString()));
    }

    private IntoChatOSBuilder Register(ModuleId id, Type? moduleType, IIntoChatOSModuleHosting? hosting, IReadOnlyDictionary<string, string?>? settings)
    {
        var moduleId = id.ToString();
        if (_modules.Contains(moduleId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"Module '{moduleId}' is already selected.");
        }

        var values = CollectModuleValues(id, settings);
        _compiledConfiguration[moduleId] = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        _modules.Add(moduleId);
        Resource.WithAnnotation(new BrainModuleAnnotation(moduleId));
        GetOrAddModuleNode(moduleId);
        foreach (var pair in values)
        {
            _settings[pair.Key] = pair.Value;
        }

        if (moduleType is not null)
        {
            ModuleSecretProjection.Project(this, moduleType);
            ManifestHostingProjector.Project(this, moduleType);
        }

        hosting?.Configure(this);
        return this;
    }

    private Dictionary<string, string?> CollectModuleValues(ModuleId id, IReadOnlyDictionary<string, string?>? settings)
    {
        var replaceOptions = ApplicationBuilder.Configuration.GetValue<bool>(ModuleConfiguration.ModuleSection(id) + ":ReplaceOptions");
        var values = new Dictionary<string, string?>(replaceOptions ? [] : settings ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
        foreach (var pair in ApplicationBuilder.Configuration.GetSection(ModuleConfiguration.ModuleOptionsSection(id)).AsEnumerable())
        {
            if (pair.Value is not null)
            {
                values[pair.Key] = pair.Value;
            }
        }

        var scopedPrefix = ModuleConfiguration.CompositionModuleOptionsSection(Name, id);
        foreach (var pair in ApplicationBuilder.Configuration.GetSection(scopedPrefix).AsEnumerable())
        {
            if (pair.Value is not null)
            {
                values[ModuleConfiguration.ModuleOptionsSection(id) + pair.Key[scopedPrefix.Length..]] = pair.Value;
            }
        }

        return values;
    }
}
