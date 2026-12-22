using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public sealed partial class IntoChatOSBuilder
{
    public IntoChatOSBuilder WithModule<TModule>() where TModule : IModule
        => Register(TModule.Descriptor.Id, TModule.Descriptor, null, null);

    public IntoChatOSBuilder WithHosting(IIntoChatOSModuleHosting hosting, IReadOnlyDictionary<string, string?>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(hosting);
        return Register(hosting.Module, null, hosting, settings);
    }

    public IntoChatOSBuilder WithHosting<THosting>() where THosting : IIntoChatOSModuleHosting, new()
        => WithHosting(new THosting());

    public IntoChatOSBuilder WithHosting<THosting, TOptions>(Action<TOptions>? configure = null)
        where THosting : IIntoChatOSModuleHosting, new()
        where TOptions : class, IModuleOptions, new()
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
        where TModule : IModule
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        var id = TModule.Descriptor.Id;
        var options = new TOptions();
        configure(options);
        ModuleOptionsSerialization.Validate(options, id.ToString());
        return Register(id, TModule.Descriptor, null, HostingModuleOptions.Flatten(options, id.ToString()));
    }

    public IntoChatOSBuilder WithModule<TModule, TOptions>(TOptions options)
        where TModule : IModule
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(options);
        var id = TModule.Descriptor.Id;
        ModuleOptionsSerialization.Validate(options, id.ToString());
        return Register(id, TModule.Descriptor, null, HostingModuleOptions.Flatten(options, id.ToString()));
    }

    public IntoChatOSBuilder WithSubModule<TModule, TOptions>(string subModuleId, Action<TOptions> configure)
        where TModule : IModule
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subModuleId);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new TOptions();
        configure(options);
        return WithSubModule<TModule, TOptions>(subModuleId, options);
    }

    public IntoChatOSBuilder WithSubModule<TModule, TOptions>(string subModuleId, TOptions options)
        where TModule : IModule
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subModuleId);
        ArgumentNullException.ThrowIfNull(options);
        var id = new ModuleId(subModuleId);
        ModuleOptionsSerialization.Validate(options, subModuleId);
        return Register(id, TModule.Descriptor, null, HostingModuleOptions.Flatten(options, subModuleId), subModuleId);
    }

    private IntoChatOSBuilder Register(
        ModuleId id,
        ModuleDescriptor? descriptor,
        IIntoChatOSModuleHosting? hosting,
        IReadOnlyDictionary<string, string?>? settings,
        string? subModuleFilter = null)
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

        if (descriptor is not null)
        {
            ModuleSecretProjection.Project(this, descriptor);
            ManifestHostingProjector.Project(this, descriptor, subModuleFilter);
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
