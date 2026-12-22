using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.AppHost.Hosting.Modules.Secrets;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;
using IntoChat.OS.Modules.ClickHouse;
using IntoChat.OS.Modules.Infrastructure;
using IntoChat.OS.Modules.Microsoft.Orleans;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Postgres;

namespace IntoChat.OS.Aspire.Hosting;

public enum ResourceBacking
{
    Off,
    LocalContainer,
    LocalProcess,
    Embedded,
    Cloud,
    ExplicitStart,
}

public static class InfrastructureBackingExtensions
{
    public static IResourceBuilder<IntoChatOSResource> WithInfrastructure(
        this IResourceBuilder<IntoChatOSResource> os,
        Action<InfrastructureBackingBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithInfrastructure(configure);
        return os;
    }

    public static IntoChatOSBuilder WithInfrastructure(this IntoChatOSBuilder os, Action<InfrastructureBackingBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(configure);
        var profile = os.Profile ?? throw new InvalidOperationException($"{nameof(WithInfrastructure)} needs the deployment from builder.AddIntoChatOS(name).");
        var builder = new InfrastructureBackingBuilder();
        configure(builder);
        return builder.ApplyTo(os, profile);
    }
}

public sealed class InfrastructureBackingBuilder
{
    private readonly Dictionary<string, (ResourceBacking Backing, string? DatabaseName)> _policies = new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyDictionary<string, (ResourceBacking Backing, string? DatabaseName)> Policies => _policies;

    public InfrastructureBackingBuilder Postgres(ResourceBacking backing = ResourceBacking.LocalContainer, string? databaseName = null)
        => SetPolicy("postgres", nameof(Postgres), backing, databaseName);

    public InfrastructureBackingBuilder ClickHouse(ResourceBacking backing = ResourceBacking.LocalContainer, string? databaseName = null)
        => SetPolicy("clickhouse", nameof(ClickHouse), backing, databaseName);

    public InfrastructureBackingBuilder ArtCraft(ResourceBacking backing = ResourceBacking.LocalContainer)
        => SetPolicy("artcraft", nameof(ArtCraft), backing, null);

    public InfrastructureBackingBuilder Playwright(ResourceBacking backing = ResourceBacking.LocalContainer)
        => SetPolicy("playwright", nameof(Playwright), backing, null);

    public InfrastructureBackingBuilder Sandbox(ResourceBacking backing = ResourceBacking.LocalContainer)
        => SetPolicy(SandboxModuleHosting.ModuleName, nameof(Sandbox), backing, null);

    public InfrastructureBackingBuilder Azurite(ResourceBacking backing = ResourceBacking.LocalContainer, string? dataVolume = "intochat-azurite-data")
    {
        EnsureNotLocalProcess("azurite", backing, nameof(Azurite));
        _policies["azurite"] = (backing, string.IsNullOrWhiteSpace(dataVolume) ? null : dataVolume.Trim());
        return this;
    }

    public static string DerivePostgresDatabaseName(string deploymentName)
        => PostgresModuleOptions.DeriveDatabaseName(deploymentName);

    internal IntoChatOSBuilder ApplyTo(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(profile);

        os = ApplyPostgres(os, profile);
        os = ApplyClickHouse(os, profile);
        os = ApplyPlaywrightAndSandbox(os, profile);
        os = ApplyArtCraft(os, profile);
        ApplyAzurite(os, profile);
        os.AddProjection(new SecretsVaultProjection(os));
        return os;
    }

    private InfrastructureBackingBuilder SetPolicy(string id, string label, ResourceBacking backing, string? databaseName)
    {
        EnsureNotLocalProcess(id, backing, label);
        if (databaseName is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseName);
        }

        _policies[id] = (backing, databaseName?.Trim());
        return this;
    }

    private IntoChatOSBuilder ApplyPostgres(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (!_policies.TryGetValue("postgres", out var pg) || pg.Backing != ResourceBacking.LocalContainer || !ShouldProvision(profile, "postgres", pg.Backing))
        {
            return os;
        }

        ProjectLocalEnablement(os, profile, "postgres", pg.Backing);
        var options = new PostgresModuleOptions();
        options.WithPostgres(o => o.DatabaseName = pg.DatabaseName ?? DerivePostgresDatabaseName(os.ServiceId));
        return os.WithSubModule<InfrastructureModule, PostgresModuleOptions>("postgres", options);
    }

    private IntoChatOSBuilder ApplyClickHouse(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (!_policies.TryGetValue("clickhouse", out var ch) || !ShouldProvision(profile, "clickhouse", ch.Backing))
        {
            return os;
        }

        ProjectLocalEnablement(os, profile, "clickhouse", ch.Backing);
        var options = new ClickHouseModuleOptions();
        if (!string.IsNullOrWhiteSpace(ch.DatabaseName))
        {
            options.DatabaseName = ch.DatabaseName;
        }

        if (ch.Backing == ResourceBacking.LocalContainer)
        {
            options.WithClickHouse();
        }
        else
        {
            options.Hosting.Enabled = false;
        }

        return os.WithSubModule<InfrastructureModule, ClickHouseModuleOptions>("clickhouse", options);
    }

    private IntoChatOSBuilder ApplyPlaywrightAndSandbox(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (_policies.TryGetValue("playwright", out var pw) && pw.Backing == ResourceBacking.LocalContainer && ShouldProvision(profile, "playwright", pw.Backing))
        {
            ProjectLocalEnablement(os, profile, "playwright", pw.Backing);
            os = os.WithSubModule<PluginsModule, PlaywrightModuleOptions>("playwright", playwright => playwright.AppOrigins = ArtCraftModuleOptions.HostedOrigins);
        }

        if (_policies.TryGetValue(SandboxModuleHosting.ModuleName, out var sb) && sb.Backing == ResourceBacking.LocalContainer && ShouldProvision(profile, SandboxModuleHosting.ModuleName, sb.Backing))
        {
            ProjectLocalEnablement(os, profile, SandboxModuleHosting.ModuleName, sb.Backing);
            os = os.WithHosting<SandboxModuleHosting>();
        }

        return os;
    }

    private IntoChatOSBuilder ApplyArtCraft(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (!_policies.TryGetValue("artcraft", out var ac) || !ShouldProvision(profile, "artcraft", ac.Backing))
        {
            return os;
        }

        if (ac.Backing == ResourceBacking.Embedded)
        {
            ProjectLocalEnablement(os, profile, "artcraft", ac.Backing);
            return os;
        }

        if (ac.Backing is not (ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart))
        {
            return os;
        }

        ProjectLocalEnablement(os, profile, "artcraft", ac.Backing);
        var explicitStart = ac.Backing == ResourceBacking.ExplicitStart;
        return os.WithHosting<ArtCraftModuleHosting, ArtCraftModuleOptions>(artcraft =>
        {
            artcraft.WithHostedApps();
            artcraft.ImageRegistry ??= ArtCraftModuleHosting.PrebuiltRegistry;
            artcraft.ExplicitStartAll = explicitStart;
        });
    }

    private void ApplyAzurite(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (!_policies.TryGetValue("azurite", out var az)
            || az.Backing != ResourceBacking.LocalContainer
            || os.Storage is not null
            || profile.IsExplicitlyDisabled("orleans"))
        {
            return;
        }

        var orleansSection = ModuleConfiguration.ModuleOptionsSection("orleans");
        if (string.Equals(os.ApplicationBuilder.Configuration[$"{orleansSection}:Azurite:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var configuredVolume = os.GetModuleConfiguration("orleans")["Azurite:DataVolume"]
            ?? os.ApplicationBuilder.Configuration[$"{orleansSection}:Azurite:DataVolume"];
        OrleansModuleHosting.ProvisionAzurite(os, new AzuriteOptions
        {
            Enabled = true,
            PersistentStorage = true,
            DataVolume = !string.IsNullOrWhiteSpace(configuredVolume) ? configuredVolume : az.DatabaseName ?? "intochat-azurite-data",
        });
    }

    private static bool ShouldProvision(DeploymentProfile profile, string moduleId, ResourceBacking backing)
        => backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart
            ? !profile.IsExplicitlyDisabled(moduleId)
            : backing != ResourceBacking.Off && profile.IsEnabled(moduleId);

    private static void ProjectLocalEnablement(IntoChatOSBuilder os, DeploymentProfile profile, string moduleId, ResourceBacking backing)
    {
        if (backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart && !profile.IsEnabled(moduleId))
        {
            os.SetSetting(LocalRunDefaults.EnabledKey(moduleId), "true");
        }
    }

    private static bool IsContainerOnlySandbox(string id)
        => string.Equals(id, SandboxModuleHosting.ModuleName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "playwright", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "azurite", StringComparison.OrdinalIgnoreCase);

    private static void EnsureNotLocalProcess(string id, ResourceBacking backing, string resource)
    {
        if (backing == ResourceBacking.LocalProcess && IsContainerOnlySandbox(id))
        {
            throw new ArgumentException(
                $"{resource} does not support {nameof(ResourceBacking)}.{nameof(ResourceBacking.LocalProcess)}; use {nameof(ResourceBacking.LocalContainer)}, {nameof(ResourceBacking.Cloud)}, or {nameof(ResourceBacking.Off)}.",
                nameof(backing));
        }
    }
}
