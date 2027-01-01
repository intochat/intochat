using System.Globalization;
using Aspire.Hosting.Azure;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Host.Configuration;
using IntoChat.Software.Assistant;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Browser.Contracts;
using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

public static class AspireSoftwareProjector
{
    public const string SearxngResourceName = "searxng";
    public const string VaultwardenName = "vaultwarden";
    public const string OnePasswordName = "onepassword-connect";
    public const string HttpEndpointName = "http";
    public const string VaultwardenTokenParameter = "vaultwarden-api-token";
    public const string OnePasswordTokenParameter = "onepassword-connect-token";
    public const int DefaultMeshPort = 7443;
    internal const string VaultwardenLocalContainerKey = "IntoChatOS:Secrets:Vaultwarden:LocalContainer";
    internal const string OnePasswordLocalContainerKey = "IntoChatOS:Secrets:OnePassword:LocalContainer";
    internal const string OnePasswordCredentialsFileKey = "IntoChatOS:Secrets:OnePassword:CredentialsFile";

    public static string SearxngImage => "docker.io/searxng/searxng";
    public static string SearxngImageTag => "latest";

    private static readonly string WebProviderEnvironmentKey =
        SoftwareConfiguration.EnvironmentName($"{SoftwareConfiguration.Section("intochat", "browser")}:Provider");

    private static readonly string SearxngUrlEnvironmentKey =
        SoftwareConfiguration.EnvironmentName($"{SoftwareConfiguration.Section("intochat", "browser")}:SearxngUrl");

    private static readonly string OrleansGrainStateContainerKey =
        $"{SoftwareConfiguration.Section("microsoft", "orleans")}:GrainStateContainer";

    private static readonly string InoSensitiveTelemetryEnvKey =
        SoftwareConfiguration.EnvironmentName($"{SoftwareConfiguration.Section("intochat", "assistant")}:{nameof(AssistantOptions.EnableSensitiveTelemetry)}");

    public static IResourceBuilder<ContainerResource> AddSoftwareContainer(
        this IDistributedApplicationBuilder builder,
        SoftwareDescriptor software,
        string? resourceName = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(software);
        ArgumentException.ThrowIfNullOrWhiteSpace(software.OciImage);

        var (image, tag) = SplitImageAndTag(software.OciImage);
        var hosting = software.Hosting ?? new SoftwareHosting();
        var name = string.IsNullOrWhiteSpace(resourceName)
            ? (string.IsNullOrWhiteSpace(hosting.ResourceName) ? software.Id.Name : hosting.ResourceName)
            : resourceName;

        var container = builder.AddContainer(name, image, tag)
            .WithImagePullPolicy(ImagePullPolicy.Missing);

        ApplyHosting(container, hosting, extraEnvironment);
        return container;
    }

    public static IResourceBuilder<ContainerResource> AddSoftwareFromPackage<TSoftware>(
        this IDistributedApplicationBuilder builder,
        string? resourceName = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
        where TSoftware : ISoftware
    {
        var descriptor = TSoftware.Descriptor;
        return builder.TryAddSoftwareContainerFromCatalog(descriptor.Id, resourceName: resourceName, extraEnvironment: extraEnvironment)
            ?? builder.AddSoftwareContainer(descriptor, resourceName, extraEnvironment);
    }

    public static IResourceBuilder<ContainerResource>? TryAddSoftwareContainerFromCatalog(
        this IDistributedApplicationBuilder builder,
        SoftwareId id,
        string? softwareRoot = null,
        string? resourceName = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        var root = softwareRoot ?? ResolveSoftwareRoot();
        var match = SoftwareCatalog.Discover(root).FirstOrDefault(item => item.Descriptor.Id == id);
        return match?.Descriptor.OciImage is { Length: > 0 }
            ? builder.AddSoftwareContainer(match.Descriptor, resourceName, extraEnvironment)
            : null;
    }

    public static void AddEnabledSoftwareContainers(
        this IDistributedApplicationBuilder builder,
        IConfiguration configuration,
        string? softwareRoot = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        var root = softwareRoot ?? ResolveSoftwareRoot();
        foreach (var item in SoftwareCatalog.Discover(root))
        {
            var descriptor = item.Descriptor;
            if (string.IsNullOrWhiteSpace(descriptor.OciImage))
            {
                continue;
            }

            var enabled = configuration[SoftwareConfiguration.EnabledKey(descriptor.Id)];
            if (!string.Equals(enabled?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var resourceName = string.IsNullOrWhiteSpace(descriptor.Hosting?.ResourceName)
                ? descriptor.Id.Name
                : descriptor.Hosting.ResourceName;
            if (builder.Resources.Any(r => string.Equals(r.Name, resourceName, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _ = builder.AddSoftwareContainer(descriptor);
        }
    }

    public static IResourceBuilder<TResource> WithSovereignMesh<TResource>(
        this IResourceBuilder<TResource> target,
        int meshPort = DefaultMeshPort,
        string? bindAddress = "0.0.0.0",
        string? socks5ProxyUri = null,
        string? shardStorageDirectory = null,
        bool tls13Only = true)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(meshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(meshPort, 65535);
        var section = SoftwareConfiguration.Section("intochat", "mesh");
        var builder = target
            .WithEnvironment(SoftwareConfiguration.EnvironmentName($"{section}:Enabled"), "true")
            .WithEnvironment(SoftwareConfiguration.EnvironmentName($"{section}:MeshPort"), meshPort.ToString(CultureInfo.InvariantCulture))
            .WithEnvironment(SoftwareConfiguration.EnvironmentName($"{section}:Tls13Only"), tls13Only ? "true" : "false");
        if (!string.IsNullOrWhiteSpace(bindAddress)) { builder = builder.WithEnvironment(SoftwareConfiguration.EnvironmentName($"{section}:BindAddress"), bindAddress.Trim()); }
        if (!string.IsNullOrWhiteSpace(socks5ProxyUri)) { builder = builder.WithEnvironment(SoftwareConfiguration.EnvironmentName($"{section}:Socks5ProxyUri"), socks5ProxyUri.Trim()); }
        if (!string.IsNullOrWhiteSpace(shardStorageDirectory)) { builder = builder.WithEnvironment(SoftwareConfiguration.EnvironmentName($"{section}:ShardStorageDirectory"), shardStorageDirectory.Trim()); }
        return builder;
    }

    public static void ProjectOrleansSoftware(IntoChatOSBuilder brain, bool useAzurite = false, string? dataVolume = null)
    {
        ArgumentNullException.ThrowIfNull(brain);
        brain.RegisterSoftware("microsoft/orleans");
        if (!brain.ApplicationBuilder.Configuration.IsSoftwareOptionSet(new SoftwareId("microsoft", "orleans"), "GrainStateContainer"))
        {
            brain.AddProjection(new OrleansGrainStateProjection(brain.GrainStateContainer));
        }

        if (!useAzurite || brain.Storage is not null)
        {
            return;
        }

        var builder = brain.ApplicationBuilder;
        var storage = builder.AddAzureStorage(brain.ResourceName(IntoChatOSNames.Storage))
            .RunAsEmulator(emulator =>
            {
                emulator.WithArgs("--silent");
                emulator.WithLifetime(ContainerLifetime.Persistent);
                if (!string.IsNullOrWhiteSpace(dataVolume)) { emulator.WithDataVolume(dataVolume); }
            });
        var clustering = storage.AddTables(brain.ResourceName(IntoChatOSNames.Clustering));
        var reminders = storage.AddTables(brain.ResourceName(IntoChatOSNames.Reminders));
        var grainState = storage.AddBlobs(brain.ResourceName(IntoChatOSNames.GrainState));
        brain.Storage = storage;
        brain.GrainState = grainState;
        brain.Clustering = clustering;
        brain.Reminders = reminders;
        brain.ClusteringResourceName = clustering.Resource.Name;
        foreach (var resource in new IResource[] { storage.Resource, clustering.Resource, reminders.Resource, grainState.Resource })
        {
            brain.RequireHealthyBeforeStart(resource);
        }

        if (brain.Profile?.Cloud ?? true)
        {
            brain.AddProjection(new OrleansCloudTopologyProjection(
                EmulatorAccountConnectionString(storage.Resource, grainState.Resource),
                HostConfiguration.HostKey(builder.Configuration, IntoChatOSNames.CloudKeyVaultConfigurationKey)));
        }
    }

    public static void ProjectAssistantSoftware(IntoChatOSBuilder brain, AssistantOptions options)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(options);
        brain.RegisterSoftware("intochat/ino");
        var enableSensitive = options.EnableSensitiveTelemetry || brain.ApplicationBuilder.ExecutionContext.IsRunMode;
        brain.AddProjection(new InoTelemetryProjection(brain, enableSensitive));
    }

    public static void ProjectWebSearchSoftware(IntoChatOSBuilder brain, WebModuleOptions options)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(options);
        brain.RegisterSoftware("intochat/browser");
        var state = brain.GetOrAddState(b => new WebSearchSoftwareProjection(b), out var created);
        state.Configure(options);
        if (created)
        {
            brain.AddProjection(state);
        }
    }

    public static void ProjectVaultSoftware(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        brain.AddProjection(new VaultSoftwareProjection(brain));
    }

    public static void ProjectArtCraftSoftware(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var section = brain.ApplicationBuilder.Configuration.GetSection(SoftwareConfiguration.Section("artcraft", "suite"));
        if (string.Equals(section["UseContainer"], "false", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(section["BaseUrl"]))
        {
            return;
        }

        var name = brain.ShowsShortNames
            ? brain.ChildName("artcraft", "mcp", "artcraft-mcp")
            : brain.ResourceName("artcraft-mcp");
        if (brain.HasResource(name))
        {
            return;
        }

        var registry = section["ImageRegistry"];
        var tag = section["ImageTag"];
        var image = string.IsNullOrWhiteSpace(registry)
            ? $"ghcr.io/intochat/os-artcraft-mcp:{(string.IsNullOrWhiteSpace(tag) ? "v1.0.0" : tag.Trim())}"
            : $"{registry.TrimEnd('/')}/os-artcraft-mcp:{(string.IsNullOrWhiteSpace(tag) ? "v1.0.0" : tag.Trim())}";

        var descriptor = new SoftwareDescriptor(new SoftwareId("artcraft", "artcraft-mcp"), "1.0.0")
        {
            OciImage = image,
            Hosting = new SoftwareHosting(
                ResourceName: name,
                Endpoints: [new("mcp", TargetPort: 8000)],
                Volumes: [new("intochat-os-artcraft-work", "/work")],
                ExplicitStart: string.Equals(section["ExplicitStartAll"], "true", StringComparison.OrdinalIgnoreCase)),
        };

        var mcp = brain.ApplicationBuilder.AddSoftwareContainer(descriptor, name)
            .WithLifetime(ContainerLifetime.Persistent);
        brain.AddProjection(new ArtCraftKernelProjection(mcp));
    }

    public static string ResolveSearxngConfigDirectory()
    {
        var outputDir = Path.Combine(AppContext.BaseDirectory, "Hosting", "Software", "searxng");
        if (File.Exists(Path.Combine(outputDir, "settings.yml")))
        {
            return outputDir;
        }

        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "software", "searxng", "searxng");
            if (File.Exists(Path.Combine(candidate, "settings.yml")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the SearXNG settings.yml directory under software/searxng/searxng.");
    }

    private static ReferenceExpression EmulatorAccountConnectionString(
        AzureStorageResource storage,
        IResourceWithConnectionString fallbackBlobAccount)
    {
        if (!storage.IsEmulator) { return fallbackBlobAccount.ConnectionStringExpression; }
        var blob = storage.GetEndpoint("blob");
        var queue = storage.GetEndpoint("queue");
        var table = storage.GetEndpoint("table");
        return ReferenceExpression.Create(
            $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint={blob.Property(EndpointProperty.Scheme)}://127.0.0.1:{blob.Property(EndpointProperty.Port)}/devstoreaccount1;QueueEndpoint={queue.Property(EndpointProperty.Scheme)}://127.0.0.1:{queue.Property(EndpointProperty.Port)}/devstoreaccount1;TableEndpoint={table.Property(EndpointProperty.Scheme)}://127.0.0.1:{table.Property(EndpointProperty.Port)}/devstoreaccount1;");
    }

    private static void ApplyHosting(
        IResourceBuilder<ContainerResource> container,
        SoftwareHosting hosting,
        IReadOnlyDictionary<string, string>? extraEnvironment)
    {
        if (hosting.ExplicitStart) { _ = container.WithExplicitStart(); }
        if (!string.IsNullOrWhiteSpace(hosting.IconName)) { _ = container.WithIconName(hosting.IconName); }
        if (hosting.Arguments is { Count: > 0 } args) { _ = container.WithArgs([.. args]); }
        foreach (var ep in hosting.Endpoints ?? []) { _ = container.WithHttpEndpoint(port: ep.HostPort, targetPort: ep.TargetPort, name: ep.Name); }
        foreach (var vol in hosting.Volumes ?? []) { _ = container.WithVolume(vol.Name, vol.TargetPath, vol.ReadOnly); }
        foreach (var mount in hosting.BindMounts ?? []) { _ = container.WithBindMount(mount.SourcePath, mount.TargetPath, mount.ReadOnly); }
        if (hosting.MountLinuxCgroup && OperatingSystem.IsLinux()) { _ = container.WithVolume("/sys/fs/cgroup", "/sys/fs/cgroup"); }
        if (hosting.Environment is not null) { foreach (var (key, value) in hosting.Environment) { _ = container.WithEnvironment(key, value); } }
        if (extraEnvironment is not null) { foreach (var (key, value) in extraEnvironment) { _ = container.WithEnvironment(key, value); } }
        if (hosting.ContainerRuntimeArgs is { Count: > 0 } rtArgs) { _ = container.WithContainerRuntimeArgs([.. rtArgs]); }
    }

    private static (string Image, string Tag) SplitImageAndTag(string ociImage)
    {
        var trimmed = ociImage.Trim();
        var lastSlash = trimmed.LastIndexOf('/');
        var lastColon = trimmed.LastIndexOf(':');
        return lastColon > lastSlash ? (trimmed[..lastColon], trimmed[(lastColon + 1)..]) : (trimmed, "latest");
    }

    private static string ResolveSoftwareRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "software");
            if (Directory.Exists(candidate)) { return candidate; }
            dir = dir.Parent;
        }

        return Path.Combine(Environment.CurrentDirectory, "software");
    }

    private static IResourceBuilder<ParameterResource> VaultSecretParameter(IDistributedApplicationBuilder builder, string name)
        => builder.Resources.OfType<ParameterResource>()
            .FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing
            ? builder.CreateResourceBuilder(existing)
            : builder.AddParameter(name, secret: true);

    private sealed class OrleansGrainStateProjection(string container) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
            => builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(OrleansGrainStateContainerKey), container);
    }

    private sealed class OrleansCloudTopologyProjection(ReferenceExpression accountConnectionString, string? keyVault) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
        {
            builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(IntoChatOSNames.TopologyKey), IntoChatOSNames.TopologyCloud);
            builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(IntoChatOSNames.CloudStorageConfigurationKey), accountConnectionString);
            if (!string.IsNullOrWhiteSpace(keyVault))
            {
                builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(IntoChatOSNames.CloudKeyVaultConfigurationKey), keyVault);
            }
        }
    }

    private sealed class InoTelemetryProjection(IntoChatOSBuilder brain, bool enableSensitive) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
        {
            var flag = enableSensitive ? "true" : "false";
            builder.WithEnvironment(InoSensitiveTelemetryEnvKey, flag)
                .WithEnvironment("OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT", flag);

            if (!brain.ApplicationBuilder.ExecutionContext.IsPublishMode)
            {
                foreach (var providerId in new[] { "openai", "openrouter", "intochat", "huggingface" })
                {
                    var param = brain.ApplicationBuilder.AddOptionalParameter($"{providerId}-api-key", secret: true);
                    builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(IntegrationSchema.Key(providerId, "ApiKey")), param);
                    if (providerId == "openai") { builder.WithEnvironment("OpenAI__ApiKey", param); }
                    if (providerId == "huggingface") { builder.WithEnvironment("HF_TOKEN", param); }
                }
            }
        }
    }

    private sealed class WebSearchSoftwareProjection(IntoChatOSBuilder brain) : ISoftwareResourceProjection
    {
        private SearchProvider _provider = SearchProvider.Off;
        private IResourceBuilder<ContainerResource>? _searxng;

        internal void Configure(WebModuleOptions options)
        {
            _provider = options.Provider;
            if (_provider == SearchProvider.Searxng && _searxng is null)
            {
                var secretName = brain.ResourceName("searxng-secret");
                var secret = brain.ApplicationBuilder.ExecutionContext.IsRunMode
                    ? brain.ApplicationBuilder.AddParameter(secretName, new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true)
                    : brain.ApplicationBuilder.AddParameter(secretName, secret: true);

                var name = brain.ChildName("webtools", SearxngResourceName, brain.ResourceName(SearxngResourceName));
                var descriptor = new SoftwareDescriptor(new SoftwareId("searxng", "searxng"), "1.0.0")
                {
                    OciImage = $"{SearxngImage}:{SearxngImageTag}",
                    Hosting = new SoftwareHosting
                    {
                        ResourceName = name,
                        ExplicitStart = false,
                        BindMounts = [new(ResolveSearxngConfigDirectory(), "/etc/searxng", ReadOnly: true)],
                    },
                };

                _searxng = brain.ApplicationBuilder.AddSoftwareContainer(descriptor, name)
                    .WithEnvironment("SEARXNG_SECRET", secret)
                    .WithLifetime(ContainerLifetime.Persistent);
            }
        }

        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.WithEnvironment(WebProviderEnvironmentKey, _provider.ToString());
            if (_searxng is not null)
            {
                builder.WithEnvironment(SearxngUrlEnvironmentKey, _searxng.GetEndpoint("http"));
            }
        }
    }

    private sealed class VaultSoftwareProjection(IntoChatOSBuilder brain) : ISoftwareResourceProjection
    {
        private const string ConnectCredentialsContainerPath = "/home/opuser/.op/1password-credentials.json";

        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
        {
            ArgumentNullException.ThrowIfNull(builder);
            if (brain.ApplicationBuilder.ExecutionContext.IsPublishMode) { return; }

            var configuration = brain.ApplicationBuilder.Configuration;
            if (configuration.GetValue<bool>(VaultwardenLocalContainerKey))
            {
                var vaultwarden = brain.HasResource(VaultwardenName)
                    ? ExistingContainer(VaultwardenName)
                    : brain.ApplicationBuilder.AddSoftwareContainer(
                        new SoftwareDescriptor(new SoftwareId("vaultwarden", "server"), "1.0.0")
                        {
                            OciImage = "vaultwarden/server:latest",
                            Hosting = new SoftwareHosting { ExplicitStart = false },
                        },
                        VaultwardenName);
                _ = builder
                    .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__Host", vaultwarden.GetEndpoint(HttpEndpointName))
                    .WithEnvironment("IntoChatOS__Secrets__Vaultwarden__ApiToken", VaultSecretParameter(brain.ApplicationBuilder, VaultwardenTokenParameter));
            }

            if (configuration.GetValue<bool>(OnePasswordLocalContainerKey))
            {
                var credentialsFile = configuration[OnePasswordCredentialsFileKey];
                if (string.IsNullOrWhiteSpace(credentialsFile))
                {
                    throw new InvalidOperationException($"{OnePasswordLocalContainerKey} launches a 1Password Connect server, so {OnePasswordCredentialsFileKey} must name the host's 1password-credentials.json.");
                }

                var connect = brain.HasResource(OnePasswordName)
                    ? ExistingContainer(OnePasswordName)
                    : ProvisionOnePasswordConnect(brain.ApplicationBuilder, credentialsFile.Trim());
                _ = builder
                    .WithEnvironment("IntoChatOS__Secrets__OnePassword__Host", connect.GetEndpoint(HttpEndpointName))
                    .WithEnvironment("IntoChatOS__Secrets__OnePassword__Token", VaultSecretParameter(brain.ApplicationBuilder, OnePasswordTokenParameter));
            }
        }

        private static IResourceBuilder<ContainerResource> ProvisionOnePasswordConnect(IDistributedApplicationBuilder builder, string credentialsPath)
        {
            var dataVolume = $"{OnePasswordName}-data";
            var sync = builder.AddContainer($"{OnePasswordName}-sync", "1password/connect-sync", "latest")
                .WithBindMount(credentialsPath, ConnectCredentialsContainerPath, isReadOnly: true)
                .WithVolume(dataVolume, "/home/opuser/.op/data");
            return builder.AddContainer(OnePasswordName, "1password/connect-api", "latest")
                .WithHttpEndpoint(targetPort: 8080, name: HttpEndpointName)
                .WithBindMount(credentialsPath, ConnectCredentialsContainerPath, isReadOnly: true)
                .WithVolume(dataVolume, "/home/opuser/.op/data")
                .WaitFor(sync);
        }

        private IResourceBuilder<ContainerResource> ExistingContainer(string name)
            => brain.ApplicationBuilder.CreateResourceBuilder(
                brain.ApplicationBuilder.Resources.OfType<ContainerResource>()
                    .First(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class ArtCraftKernelProjection(IResourceBuilder<ContainerResource> mcp) : ISoftwareResourceProjection
    {
        public void Apply<TResource>(IResourceBuilder<TResource> builder) where TResource : IResourceWithEnvironment, IResourceWithEndpoints
        {
            ArgumentNullException.ThrowIfNull(builder);
            var section = SoftwareConfiguration.Section("artcraft", "suite");
            builder.WithEnvironment(SoftwareConfiguration.EnvironmentName(section + ":BaseUrl"), mcp.GetEndpoint("mcp"));
        }
    }
}
