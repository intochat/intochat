using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using IntoChat.Aspire.Hosting;
using IntoChat.Software.SearXng.SearXng;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.Web.Aspire.Hosting;

public sealed class WebModuleHosting : ModuleHosting<IntoChat.Provisioning.ProvisioningModule>
{
    public override ModuleId Module { get; } = new("webtools");
    public const string SearxngResourceName = "searxng";
    public static string SearxngImage => SearXngPackage.Descriptor.OciImage!.Split(':')[0];
    public static string SearxngImageTag => SearXngPackage.Descriptor.OciImage!.Split(':')[1];

    private static readonly string ProviderEnvironmentKey =
        ModuleConfiguration.EnvironmentName(ModuleConfiguration.ModuleOptionsSection("webtools") + ":Provider");

    private static readonly string SearxngUrlEnvironmentKey =
        ModuleConfiguration.EnvironmentName(ModuleConfiguration.ModuleOptionsSection("webtools") + ":SearxngUrl");

    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ProjectSecrets(brain);

        var options = new WebModuleOptions();
        brain.GetModuleConfiguration("webtools").GetSection(ModuleConfiguration.ModuleOptionsSection("webtools")).Bind(options);
        var module = new IntoChatOSModuleBuilder<WebModuleHosting>(brain);
        var state = module.GetOrAddProjection(b => new WebHostingState(b, module.Resource));
        state.Configure(options);
    }

    public static string ResolveSearxngConfigDirectory()
    {
        var outputDir = Path.Combine(AppContext.BaseDirectory, "Hosting", "Modules", "Web", "searxng");
        if (File.Exists(Path.Combine(outputDir, "settings.yml")))
        {
            return outputDir;
        }

        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "tools", "IntoChat.Aspire", "AppHost", "Hosting", "Modules", "Web", "searxng");
            if (File.Exists(Path.Combine(candidate, "settings.yml")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the SearXNG settings.yml directory.");
    }

    private sealed class WebHostingState(
        IntoChatOSBuilder brain,
        IResourceBuilder<IntoChatOSModuleResource> module) : IntoChatOSModuleProjection
    {
        private SearchProvider _provider = SearchProvider.Off;
        private IResourceBuilder<ContainerResource>? _searxng;

        internal void Configure(WebModuleOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            _provider = options.Provider;

            if (_provider == SearchProvider.Searxng && _searxng is null)
            {
                var secretName = brain.ResourceName("searxng-secret");
                var secret = brain.ApplicationBuilder.ExecutionContext.IsRunMode
                    ? brain.ApplicationBuilder.AddParameter(
                        secretName,
                        new GenerateParameterDefault { MinLength = 32, Special = false },
                        secret: true,
                        persist: true)
                    : brain.ApplicationBuilder.AddParameter(secretName, secret: true);

                _searxng = brain.ApplicationBuilder
                    .AddContainer(brain.ChildName("webtools", SearxngResourceName, brain.ResourceName(SearxngResourceName)), SearxngImage, SearxngImageTag)
                    .WithHttpEndpoint(targetPort: 8080, name: "http")
                    .WithBindMount(ResolveSearxngConfigDirectory(), "/etc/searxng", isReadOnly: true)
                    .WithEnvironment("SEARXNG_SECRET", secret)
                    .WithLifetime(ContainerLifetime.Persistent)
                    .WithLegacyContainerCleanup(brain.ApplicationBuilder)
                    .WithParentRelationship(module);
            }
        }

        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.WithEnvironment(ProviderEnvironmentKey, _provider.ToString());
            if (_searxng is not null)
            {
                builder.WithEnvironment(SearxngUrlEnvironmentKey, _searxng.GetEndpoint("http"));
            }
        }
    }
}
