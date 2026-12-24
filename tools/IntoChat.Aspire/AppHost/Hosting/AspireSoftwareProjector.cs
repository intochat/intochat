using IntoChat.Modules.Configuration;
using IntoChat.Modules.Web;
using IntoChat.Provisioning.Software;
using IntoChat.Software;
using IntoChat.Software.SearXng.SearXng;
using IntoChat.Software.Vaultwarden.Server;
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
    internal const string VaultwardenLocalContainerKey = "IntoChatOS:Secrets:Vaultwarden:LocalContainer";
    internal const string OnePasswordLocalContainerKey = "IntoChatOS:Secrets:OnePassword:LocalContainer";
    internal const string OnePasswordCredentialsFileKey = "IntoChatOS:Secrets:OnePassword:CredentialsFile";

    public static string SearxngImage => SplitImageAndTag(SearXngPackage.Descriptor.OciImage!).Image;
    public static string SearxngImageTag => SplitImageAndTag(SearXngPackage.Descriptor.OciImage!).Tag;

    private static readonly string WebProviderEnvironmentKey =
        ModuleConfiguration.EnvironmentName(ModuleConfiguration.ModuleOptionsSection("webtools") + ":Provider");

    private static readonly string SearxngUrlEnvironmentKey =
        ModuleConfiguration.EnvironmentName(ModuleConfiguration.ModuleOptionsSection("webtools") + ":SearxngUrl");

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

            var enabled = configuration[$"IntoChatOS:Software:{descriptor.Id.FullName}:Enabled"]
                ?? configuration[$"IntoChatOS:Modules:{descriptor.Id.Name}:Enabled"];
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

    public static void ProjectWebSearchSoftware(IntoChatOSBuilder brain, WebModuleOptions options)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(options);
        var moduleNode = brain.GetOrAddModuleNode("webtools");
        var state = brain.GetOrAddState(b => new WebSearchSoftwareProjection(b, moduleNode), out var created);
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
        var moduleConfig = brain.GetModuleConfiguration("artcraft");
        if (string.Equals(moduleConfig["UseContainer"], "false", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(moduleConfig["BaseUrl"]))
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

        var registry = moduleConfig["ImageRegistry"];
        var tag = moduleConfig["ImageTag"];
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
                ExplicitStart: string.Equals(moduleConfig["ExplicitStartAll"], "true", StringComparison.OrdinalIgnoreCase)),
        };

        var mcp = brain.ApplicationBuilder.AddSoftwareContainer(descriptor, name)
            .WithLifetime(ContainerLifetime.Persistent)
            .WithParentRelationship(brain.GetOrAddModuleNode("artcraft"));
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

    private static void ApplyHosting(
        IResourceBuilder<ContainerResource> container,
        SoftwareHosting hosting,
        IReadOnlyDictionary<string, string>? extraEnvironment)
    {
        if (hosting.ExplicitStart) { _ = container.WithExplicitStart(); }
        if (!string.IsNullOrWhiteSpace(hosting.IconName)) { _ = container.WithIconName(hosting.IconName); }
        if (hosting.Arguments is { Count: > 0 } args) { _ = container.WithArgs([.. args]); }

        foreach (var ep in hosting.Endpoints ?? [])
        {
            _ = container.WithHttpEndpoint(port: ep.HostPort, targetPort: ep.TargetPort, name: ep.Name);
        }

        foreach (var vol in hosting.Volumes ?? [])
        {
            _ = container.WithVolume(vol.Name, vol.TargetPath, vol.ReadOnly);
        }

        foreach (var mount in hosting.BindMounts ?? [])
        {
            _ = container.WithBindMount(mount.SourcePath, mount.TargetPath, mount.ReadOnly);
        }

        if (hosting.MountLinuxCgroup && OperatingSystem.IsLinux())
        {
            _ = container.WithVolume("/sys/fs/cgroup", "/sys/fs/cgroup");
        }

        ApplyEnvironment(container, hosting.Environment, extraEnvironment);
        if (hosting.ContainerRuntimeArgs is { Count: > 0 } rtArgs)
        {
            _ = container.WithContainerRuntimeArgs([.. rtArgs]);
        }
    }

    private static void ApplyEnvironment(
        IResourceBuilder<ContainerResource> container,
        IReadOnlyDictionary<string, string>? baseEnv,
        IReadOnlyDictionary<string, string>? extraEnv)
    {
        if (baseEnv is not null)
        {
            foreach (var (key, value) in baseEnv) { _ = container.WithEnvironment(key, value); }
        }

        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv) { _ = container.WithEnvironment(key, value); }
        }
    }

    private static (string Image, string Tag) SplitImageAndTag(string ociImage)
    {
        var trimmed = ociImage.Trim();
        var lastSlash = trimmed.LastIndexOf('/');
        var lastColon = trimmed.LastIndexOf(':');
        return lastColon > lastSlash
            ? (trimmed[..lastColon], trimmed[(lastColon + 1)..])
            : (trimmed, "latest");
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

    private sealed class WebSearchSoftwareProjection(
        IntoChatOSBuilder brain,
        IResourceBuilder<IntoChatOSModuleResource> module) : IntoChatOSModuleProjection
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
                var descriptor = SearXngPackage.Descriptor with
                {
                    Hosting = (SearXngPackage.Descriptor.Hosting ?? new SoftwareHosting()) with
                    {
                        ResourceName = name,
                        ExplicitStart = false,
                        BindMounts = [new(ResolveSearxngConfigDirectory(), "/etc/searxng", ReadOnly: true)],
                    },
                };

                _searxng = brain.ApplicationBuilder.AddSoftwareContainer(descriptor, name)
                    .WithEnvironment("SEARXNG_SECRET", secret)
                    .WithLifetime(ContainerLifetime.Persistent)
                    .WithLegacyContainerCleanup(brain.ApplicationBuilder)
                    .WithParentRelationship(module);
            }
        }

        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.WithEnvironment(WebProviderEnvironmentKey, _provider.ToString());
            if (_searxng is not null)
            {
                builder.WithEnvironment(SearxngUrlEnvironmentKey, _searxng.GetEndpoint("http"));
            }
        }
    }

    private sealed class VaultSoftwareProjection(IntoChatOSBuilder brain) : IntoChatOSModuleProjection
    {
        private const string ConnectCredentialsContainerPath = "/home/opuser/.op/1password-credentials.json";

        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            if (brain.ApplicationBuilder.ExecutionContext.IsPublishMode) { return; }

            var configuration = brain.ApplicationBuilder.Configuration;
            if (configuration.GetValue<bool>(VaultwardenLocalContainerKey))
            {
                var vaultwarden = brain.HasResource(VaultwardenName)
                    ? ExistingContainer(VaultwardenName)
                    : brain.ApplicationBuilder.AddSoftwareContainer(
                        VaultwardenPackage.Descriptor with
                        {
                            Hosting = (VaultwardenPackage.Descriptor.Hosting ?? new SoftwareHosting()) with { ExplicitStart = false },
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

    private sealed class ArtCraftKernelProjection(IResourceBuilder<ContainerResource> mcp) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            var optionsPrefix = ModuleConfiguration.ModuleOptionsSection("artcraft");
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(optionsPrefix + ":BaseUrl"), mcp.GetEndpoint("mcp"));
        }
    }
}
