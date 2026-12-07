using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Aspire.Hosting;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;
using IntoChat.OS.Modules.ClickHouse;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Modules.Postgres;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.Modules.Web.Aspire.Hosting;

namespace IntoChat.OS.Aspire.Hosting;

public static class DeploymentChain
{
    public static IResourceBuilder<IntoChatOSResource> WithAI(
        this IResourceBuilder<IntoChatOSResource> os,
        Action<AIDeployment> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithAI(configure);
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithInfrastructure(
        this IResourceBuilder<IntoChatOSResource> os,
        Action<InfrastructureBackingBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithInfrastructure(configure);
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithModule(
        this IResourceBuilder<IntoChatOSResource> os,
        DigitalBrain.Modules.Module module,
        IIntoChatOSModuleHosting? hosting = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithModule(module, hosting, settings);
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithModule<TModule>(this IResourceBuilder<IntoChatOSResource> os)
        where TModule : class, new()
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithModule<TModule>();
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithModule<TModule, TOptions>(
        this IResourceBuilder<IntoChatOSResource> os,
        Action<TOptions> configure)
        where TModule : class, new()
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithModule<TModule, TOptions>(configure);
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithModule<TModule, TOptions>(
        this IResourceBuilder<IntoChatOSResource> os,
        TOptions options)
        where TModule : class, new()
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithModule<TModule, TOptions>(options);
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithHosting(
        this IResourceBuilder<IntoChatOSResource> os,
        IIntoChatOSModuleHosting hosting,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithHosting(hosting, settings);
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithHosting<THosting>(this IResourceBuilder<IntoChatOSResource> os)
        where THosting : IIntoChatOSModuleHosting, new()
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithHosting<THosting>();
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithHosting<THosting, TOptions>(
        this IResourceBuilder<IntoChatOSResource> os,
        Action<TOptions>? configure = null)
        where THosting : IIntoChatOSModuleHosting, new()
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithHosting<THosting, TOptions>(configure);
        return os;
    }

    public static IResourceBuilder<IntoChatOSResource> WithHosting<THosting, TOptions>(
        this IResourceBuilder<IntoChatOSResource> os,
        TOptions options)
        where THosting : IIntoChatOSModuleHosting, new()
        where TOptions : class, IModuleOptions, new()
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithHosting<THosting, TOptions>(options);
        return os;
    }

    public static IntoChatOSBuilder WithAI(this IntoChatOSBuilder os, Action<AIDeployment> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var profile = RequireProfile(os, nameof(WithAI));
        var deployment = new AIDeployment();
        configure(deployment);

        var plan = deployment.Resolve(profile, os.ApplicationBuilder.Configuration);
        os = os.WithHosting<AIModuleHosting, AIOptions>(plan.Ai);
        if (plan.Devices is not null && profile.IsEnabled("devices"))
        {
            if (plan.Devices.Ollama.Enabled
                && string.Equals(plan.Devices.Ollama.Endpoint, IntoChat.OS.Host.Configuration.IntoChatOSNames.LocalOllamaEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                AIHostingExtensions.EnsureAutoOllamaContainer(os, plan.Devices.Ollama.Endpoint);
            }
            os = os.WithModule<DevicesModule, DevicesOptions>(plan.Devices);
        }
        else if (plan.Devices is null)
        {
            // No local device runtimes declared (e.g. local host + cloud AI): suppress auto-starting
            // Ollama, FoundryLocal, and SherpaOnnx/Silero unless explicitly overridden in configuration.
            // LlamaCppRuntime is 100% on-demand (0 background threads/processes until installed & called),
            // so keep it enabled on local topology so the owner can install local GGUF models from Settings.
            var devicesOptions = ModuleConfiguration.ModuleOptionsSection("devices");
            os.SetDefaultSetting($"{devicesOptions}:Ollama:Enabled", "false");
            os.SetDefaultSetting($"{devicesOptions}:FoundryLocal:Enabled", "false");
            os.SetDefaultSetting($"{devicesOptions}:SherpaOnnx:Enabled", "false");
            if (profile.Cloud)
            {
                os.SetDefaultSetting($"{devicesOptions}:LlamaCpp:Enabled", "false");
            }
        }

        if (plan.Web is not null && profile.IsEnabled("webtools"))
        {
            os = os.WithHosting<WebModuleHosting, WebModuleOptions>(plan.Web);
        }

        if (plan.Mcp is not null && profile.IsEnabled("mcp"))
        {
            os = os.WithModule<McpModule, McpModuleOptions>(plan.Mcp);
        }

        return os;
    }

    public static IntoChatOSBuilder WithInfrastructure(this IntoChatOSBuilder os, Action<InfrastructureBackingBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var profile = RequireProfile(os, nameof(WithInfrastructure));
        var builder = new InfrastructureBackingBuilder();
        configure(builder);
        return builder.ApplyTo(os, profile);
    }

    [Obsolete("Use WithInfrastructure(infra => infra.Postgres(...)) instead.")]
    public static IntoChatOSBuilder WithPostgres(this IntoChatOSBuilder os, string databaseName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseName);
        var profile = RequireProfile(os, nameof(WithPostgres));
        return profile.IsEnabled("postgres")
            ? os.WithModule<PostgresModule, PostgresModuleOptions>(new PostgresModuleOptions().WithPostgres(options => options.DatabaseName = databaseName))
            : os;
    }

    [Obsolete("Use WithInfrastructure(infra => infra.ClickHouse(...)) instead.")]
    public static IntoChatOSBuilder WithClickHouse(this IntoChatOSBuilder os)
    {
        var profile = RequireProfile(os, nameof(WithClickHouse));
        return profile.IsEnabled("clickhouse")
            ? os.WithModule<ClickHouseModule, ClickHouseModuleOptions>(new ClickHouseModuleOptions().WithClickHouse())
            : os;
    }

    [Obsolete("GitHub is auto-discovered by OperatingSystemModules; no AppHost composition call is required.")]
    public static IntoChatOSBuilder WithGitHub(this IntoChatOSBuilder os)
    {
        var profile = RequireProfile(os, nameof(WithGitHub));
        return profile.IsEnabled("github")
            ? os.WithModule<GitHubModule>()
            : os;
    }

    [Obsolete("Use WithInfrastructure(infra => infra.Playwright(...)) instead.")]
    public static IntoChatOSBuilder WithPlaywright(this IntoChatOSBuilder os)
    {
        var profile = RequireProfile(os, nameof(WithPlaywright));
        return profile.IsEnabled("playwright")
            ? os.WithModule<PlaywrightModule, PlaywrightModuleOptions>(playwright => playwright.AppOrigins = ArtCraftModuleOptions.HostedOrigins)
            : os;
    }

    [Obsolete("Use WithInfrastructure(infra => infra.ArtCraft(...)) instead.")]
    public static IntoChatOSBuilder WithArtCraft(this IntoChatOSBuilder os)
    {
        var profile = RequireProfile(os, nameof(WithArtCraft));
        return profile.IsEnabled("artcraft")
            ? os.WithHosting<ArtCraftModuleHosting, ArtCraftModuleOptions>(artcraft => artcraft.WithHostedApps())
            : os;
    }

    [Obsolete("Use WithInfrastructure(infra => infra.Sandbox(...)) instead.")]
    public static IntoChatOSBuilder WithSandbox(this IntoChatOSBuilder os)
    {
        var profile = RequireProfile(os, nameof(WithSandbox));
        return profile.IsEnabled(SandboxModuleHosting.ModuleName)
            ? os.WithHosting<SandboxModuleHosting>()
            : os;
    }

    private static DeploymentProfile RequireProfile(IntoChatOSBuilder os, string member)
    {
        ArgumentNullException.ThrowIfNull(os);
        return os.Profile ?? throw new InvalidOperationException($"{member} needs the deployment from builder.AddIntoChatOS(name).");
    }
}
