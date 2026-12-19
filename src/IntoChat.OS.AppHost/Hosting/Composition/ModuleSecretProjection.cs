using System.Reflection;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.Modules;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

internal sealed class ModuleSecretProjection : IntoChatOSModuleProjection
{
    private readonly List<(string Variable, IResourceBuilder<ParameterResource> Parameter)> _secrets = [];
    private readonly HashSet<string> _variables = new(StringComparer.OrdinalIgnoreCase);

    public static void Project(IntoChatOSBuilder brain, Type module)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(module);

        var schemas = OsModule.ReadSchemas(module);
        var manifest = module.GetProperty("Manifest", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as ModuleManifest;
        var moduleId = module.GetCustomAttribute<ModuleAttribute>()?.Id;
        if (schemas.Count == 0 && (manifest is null || manifest.Secrets.Count == 0 || string.IsNullOrEmpty(moduleId)))
        {
            return;
        }

        var state = brain.GetOrAddState(_ => new ModuleSecretProjection(), out var added);
        if (added)
        {
            brain.AddProjection(state);
        }

        ProjectSchemasAndManifest(state, brain, brain.ApplicationBuilder.Configuration, schemas, manifest, moduleId);
    }

    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var (variable, parameter) in _secrets)
        {
            builder.WithEnvironment(variable, parameter);
        }
    }

    private static void ProjectSchemasAndManifest(
        ModuleSecretProjection state,
        IntoChatOSBuilder brain,
        IConfiguration configuration,
        IReadOnlyList<DigitalBrain.Capabilities.Connections.Connectors.IntegrationSchema> schemas,
        ModuleManifest? manifest,
        string? moduleId)
    {
        foreach (var schema in schemas)
        {
            foreach (var field in schema.SecretFields.Concat(schema.OptionalSecretFields))
            {
                state.AddSecret(brain, configuration, $"{schema.Id}-{field}".ToLowerInvariant(), schema.Key(field));
            }
        }

        if (manifest is null || string.IsNullOrEmpty(moduleId))
        {
            return;
        }

        foreach (var secret in manifest.Secrets)
        {
            state.AddSecret(brain, configuration, $"{moduleId}-{secret.Name}".ToLowerInvariant(), $"{ModuleConfiguration.ModuleSection(moduleId)}:Secrets:{secret.Name}");
        }
    }

    private void AddSecret(IntoChatOSBuilder brain, IConfiguration configuration, string parameterName, string configurationKey)
    {
        var variable = ModuleConfiguration.EnvironmentName(configurationKey);
        if (!_variables.Add(variable))
        {
            return;
        }

        if (string.IsNullOrEmpty(HostConfiguration.Parameter(configuration, parameterName) ?? configuration[configurationKey]))
        {
            return;
        }

        var parameter = brain.ApplicationBuilder.AddParameter(
            brain.ResourceName(parameterName),
            () => HostConfiguration.Parameter(configuration, parameterName) ?? configuration[configurationKey] ?? "",
            secret: true);
        _secrets.Add((variable, parameter));
    }
}
