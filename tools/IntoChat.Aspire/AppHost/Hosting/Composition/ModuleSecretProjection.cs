using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

internal sealed class ModuleSecretProjection : IntoChatOSModuleProjection
{
    private readonly List<(string Variable, IResourceBuilder<ParameterResource> Parameter)> _secrets = [];
    private readonly HashSet<string> _variables = new(StringComparer.OrdinalIgnoreCase);

    public static void Project(IntoChatOSBuilder brain, Type moduleType)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(moduleType);
        var descriptor = IntoChat.Kernel.RuntimeModules.All.FirstOrDefault(d => d.SoftwareType == moduleType);
        if (descriptor is not null) { Project(brain, descriptor); }
    }

    public static void Project(IntoChatOSBuilder brain, SoftwareDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(descriptor);

        var schemas = descriptor.Integrations;
        var moduleId = descriptor.RuntimeId.Value;
        if (schemas.Count == 0 && descriptor.Secrets.Count == 0 && descriptor.ScopedSecrets.Count == 0)
        {
            return;
        }

        var state = brain.GetOrAddState(_ => new ModuleSecretProjection(), out var added);
        if (added)
        {
            brain.AddProjection(state);
        }

        ProjectSchemasAndDescriptor(state, brain, brain.ApplicationBuilder.Configuration, schemas, descriptor, moduleId);
    }

    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var (variable, parameter) in _secrets)
        {
            builder.WithEnvironment(variable, parameter);
        }
    }

    private static void ProjectSchemasAndDescriptor(
        ModuleSecretProjection state,
        IntoChatOSBuilder brain,
        IConfiguration configuration,
        IReadOnlyList<IntegrationSchema> schemas,
        SoftwareDescriptor descriptor,
        string moduleId)
    {
        foreach (var schema in schemas)
        {
            foreach (var field in schema.SecretFields.Concat(schema.OptionalSecretFields))
            {
                state.AddSecret(brain, configuration, $"{schema.Id}-{field}".ToLowerInvariant(), schema.Key(field));
            }
        }

        if (!string.IsNullOrEmpty(moduleId))
        {
            foreach (var secret in descriptor.Secrets)
            {
                state.AddSecret(brain, configuration, $"{moduleId}-{secret.Name}".ToLowerInvariant(), $"{ModuleConfiguration.ModuleSection(moduleId)}:Secrets:{secret.Name}");
            }
        }

        foreach (var (scopeId, secrets) in descriptor.ScopedSecrets)
        {
            foreach (var secret in secrets)
            {
                state.AddSecret(brain, configuration, $"{scopeId}-{secret.Name}".ToLowerInvariant(), $"{ModuleConfiguration.ModuleSection(scopeId)}:Secrets:{secret.Name}");
            }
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
