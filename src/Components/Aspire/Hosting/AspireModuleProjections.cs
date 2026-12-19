using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Yarp;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;

namespace IntoChat.Aspire.Hosting;

internal sealed class WorkdirProjection(string path) : IntoChatOSModuleProjection
{
    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        => _ = ResourceBuilderExtensions.WithEnvironment(builder, ModuleConfiguration.EnvironmentName(AspireModule.Integration.Key("Workdir")), path);
}

internal sealed class FrontsProjection(IDistributedApplicationBuilder app) : IntoChatOSModuleProjection
{
    private static readonly string[] FrontSuffixes =
        [ResourceNames.OsGateway[ResourceNames.Os.Length..], ResourceNames.LegacyOsGateway[ResourceNames.LegacyOs.Length..]];

    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        => _ = ResourceBuilderExtensions.WithEnvironment(builder, context =>
        {
            var fronts = app.Resources.OfType<YarpResource>()
                .Select(front => (Front: front, Suffix: FrontSuffixes.FirstOrDefault(suffix => front.Name.EndsWith(suffix, StringComparison.Ordinal))))
                .Where(pair => pair.Suffix is not null)
                .ToDictionary(pair => pair.Front.Name[..^pair.Suffix!.Length], pair => $"http://localhost:{pair.Front.Annotations.OfType<EndpointAnnotation>().Single(endpoint => endpoint.Name == "http").Port}", StringComparer.Ordinal);
            if (fronts.Count > 0)
            {
                context.EnvironmentVariables[AspireModuleHosting.FrontsVariable] = JsonSerializer.Serialize(fronts);
            }
        });
}

internal sealed class CandidateSecretsProjection : IntoChatOSModuleProjection
{
    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        => _ = ResourceBuilderExtensions.WithEnvironment(builder, context =>
        {
            if (!context.ExecutionContext.IsRunMode)
            {
                return;
            }

            var prefixes = AspireModuleHosting.ModelIntegrations.Select(id => ModuleConfiguration.EnvironmentName(IntegrationSchema.SectionName, id) + "__").ToArray();
            var model = context.EnvironmentVariables.Where(v => prefixes.Any(p => v.Key.StartsWith(p, StringComparison.Ordinal))).ToArray();
            context.EnvironmentVariables[AspireModuleHosting.CandidateModelVariable] = new ModelJson(model);
        });

    private sealed class ModelJson(KeyValuePair<string, object>[] variables) : IValueProvider
    {
        public async ValueTask<string?> GetValueAsync(CancellationToken cancellationToken = default)
        {
            var model = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in variables)
            {
                if (await Resolve(value, cancellationToken).ConfigureAwait(false) is { Length: > 0 } resolved)
                {
                    model[name] = resolved;
                }
            }

            return JsonSerializer.Serialize(model);
        }

        private static async Task<string?> Resolve(object value, CancellationToken ct) => value switch
        {
            string text => text,
            IValueProvider provider => await provider.GetValueAsync(ct).ConfigureAwait(false),
            _ => value.ToString(),
        };
    }
}

internal sealed class VariableProjection(string name, string value) : IntoChatOSModuleProjection
{
    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        => _ = ResourceBuilderExtensions.WithEnvironment(builder, name, value);
}

internal sealed class BridgeSocketProjection(string path) : IntoChatOSModuleProjection
{
    public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        => _ = ResourceBuilderExtensions.WithEnvironment(builder, AspireBridgeProtocol.SocketPathVariable, path);
}
