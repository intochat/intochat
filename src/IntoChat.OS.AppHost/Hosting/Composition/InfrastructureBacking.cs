using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.AppHost.Hosting.Modules.Secrets;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;
using IntoChat.OS.Modules.ClickHouse;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Modules.Postgres;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Declarative backing placement for an infrastructure resource need declared by a module manifest.
/// </summary>
public enum ResourceBacking
{
    /// <summary>Do not provision or bind this backing resource.</summary>
    Off,

    /// <summary>Provision a local container resource (e.g. Postgres, ClickHouse, ArtCraft, Sandbox) via Aspire.</summary>
    LocalContainer,

    /// <summary>Provision a local host/process-managed backing resource.</summary>
    LocalProcess,

    /// <summary>Bind to an external/cloud-managed backing resource via configuration/parameters.</summary>
    Cloud,

    /// <summary>Register local container resources in Aspire with <c>.WithExplicitStart()</c> so they start on demand from the dashboard.</summary>
    ExplicitStart,
}

/// <summary>
/// Fluent builder for <see cref="DeploymentChain.WithInfrastructure"/> that binds backing policies
/// to infrastructure needs without fake in-process module composition calls.
/// </summary>
public sealed class InfrastructureBackingBuilder
{
    private readonly Dictionary<string, (ResourceBacking Backing, string? DatabaseName)> _policies = new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyDictionary<string, (ResourceBacking Backing, string? DatabaseName)> Policies => _policies;

    public InfrastructureBackingBuilder Postgres(ResourceBacking backing = ResourceBacking.LocalContainer, string? databaseName = null)
    {
        EnsureNotLocalProcess(backing, nameof(Postgres));
        if (databaseName is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseName);
        }
        _policies["postgres"] = (backing, databaseName?.Trim());
        return this;
    }

    public InfrastructureBackingBuilder ClickHouse(ResourceBacking backing = ResourceBacking.LocalContainer, string? databaseName = null)
    {
        EnsureNotLocalProcess(backing, nameof(ClickHouse));
        if (databaseName is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseName);
        }
        _policies["clickhouse"] = (backing, databaseName?.Trim());
        return this;
    }

    public InfrastructureBackingBuilder ArtCraft(ResourceBacking backing = ResourceBacking.LocalContainer)
    {
        EnsureNotLocalProcess(backing, nameof(ArtCraft));
        _policies["artcraft"] = (backing, null);
        return this;
    }

    public InfrastructureBackingBuilder Playwright(ResourceBacking backing = ResourceBacking.LocalContainer)
    {
        EnsureNotLocalProcess(backing, nameof(Playwright));
        _policies["playwright"] = (backing, null);
        return this;
    }

    public InfrastructureBackingBuilder Sandbox(ResourceBacking backing = ResourceBacking.LocalContainer)
    {
        EnsureNotLocalProcess(backing, nameof(Sandbox));
        _policies[SandboxModuleHosting.ModuleName] = (backing, null);
        return this;
    }

    /// <summary>
    /// Provisions the Azurite Azure Storage emulator container with a persistent Docker data volume
    /// (<c>.WithDataVolume()</c>) for Orleans grain state and reminders.
    /// </summary>
    public InfrastructureBackingBuilder Azurite(ResourceBacking backing = ResourceBacking.LocalContainer, string? dataVolume = "intochat-azurite-data")
    {
        EnsureNotLocalProcess(backing, nameof(Azurite));
        _policies["azurite"] = (backing, string.IsNullOrWhiteSpace(dataVolume) ? null : dataVolume.Trim());
        return this;
    }

    /// <summary>
    /// Derives a deterministic PostgreSQL database name (<c>brain_&lt;sha256-16&gt;</c>) from the deployment/brain name,
    /// delegating to <see cref="PostgresModuleOptions.DeriveDatabaseName"/> so AppHost and runtime share one canonical rule.
    /// </summary>
    public static string DerivePostgresDatabaseName(string deploymentName)
        => PostgresModuleOptions.DeriveDatabaseName(deploymentName);

    internal IntoChatOSBuilder ApplyTo(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(profile);

        static bool ShouldProvision(DeploymentProfile profile, string moduleId, ResourceBacking backing)
            => backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart
                ? !profile.IsExplicitlyDisabled(moduleId)
                : backing != ResourceBacking.Off && profile.IsEnabled(moduleId);

        static void ProjectLocalEnablement(IntoChatOSBuilder os, DeploymentProfile profile, string moduleId, ResourceBacking backing)
        {
            if (backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart && !profile.IsEnabled(moduleId))
            {
                os.SetSetting(LocalRunDefaults.EnabledKey(moduleId), "true");
            }
        }

        if (_policies.TryGetValue("postgres", out var pg) && pg.Backing == ResourceBacking.LocalContainer && ShouldProvision(profile, "postgres", pg.Backing))
        {
            ProjectLocalEnablement(os, profile, "postgres", pg.Backing);
            var dbName = pg.DatabaseName ?? DerivePostgresDatabaseName(os.ServiceId);
            var options = new PostgresModuleOptions();
            options.WithPostgres(o => o.DatabaseName = dbName);
            os = os.WithModule<PostgresModule, PostgresModuleOptions>(options);
        }

        if (_policies.TryGetValue("clickhouse", out var ch) && ShouldProvision(profile, "clickhouse", ch.Backing))
        {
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
            os = os.WithModule<ClickHouseModule, ClickHouseModuleOptions>(options);
        }

        // Local Docker container hosting is strictly gated on ResourceBacking.LocalContainer.
        // ResourceBacking.Cloud and ResourceBacking.Off never provision local containers or localhost container origins.
        if (_policies.TryGetValue("playwright", out var pw) && pw.Backing == ResourceBacking.LocalContainer && ShouldProvision(profile, "playwright", pw.Backing))
        {
            ProjectLocalEnablement(os, profile, "playwright", pw.Backing);
            os = os.WithModule<PlaywrightModule, PlaywrightModuleOptions>(playwright => playwright.AppOrigins = ArtCraftModuleOptions.HostedOrigins);
        }

        if (_policies.TryGetValue("artcraft", out var ac)
            && ac.Backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart
            && ShouldProvision(profile, "artcraft", ac.Backing))
        {
            ProjectLocalEnablement(os, profile, "artcraft", ac.Backing);
            var explicitStart = ac.Backing == ResourceBacking.ExplicitStart;
            os = os.WithHosting<ArtCraftModuleHosting, ArtCraftModuleOptions>(artcraft =>
            {
                artcraft.WithHostedApps();
                artcraft.ImageRegistry ??= ArtCraftModuleHosting.PrebuiltRegistry;
                artcraft.ExplicitStartAll = explicitStart;
            });
        }

        if (_policies.TryGetValue(SandboxModuleHosting.ModuleName, out var sb) && sb.Backing == ResourceBacking.LocalContainer && ShouldProvision(profile, SandboxModuleHosting.ModuleName, sb.Backing))
        {
            ProjectLocalEnablement(os, profile, SandboxModuleHosting.ModuleName, sb.Backing);
            os = os.WithHosting<SandboxModuleHosting>();
        }

        if (_policies.TryGetValue("azurite", out var az)
            && az.Backing == ResourceBacking.LocalContainer
            && os.Storage is null
            && !profile.IsExplicitlyDisabled("orleans"))
        {
            var orleansConfig = os.GetModuleConfiguration("orleans");
            var explicitEnabled = os.ApplicationBuilder.Configuration[$"{DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection("orleans")}:Azurite:Enabled"];
            if (!string.Equals(explicitEnabled, "false", StringComparison.OrdinalIgnoreCase))
            {
                var configuredVolume = orleansConfig["Azurite:DataVolume"]
                    ?? os.ApplicationBuilder.Configuration[$"{DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection("orleans")}:Azurite:DataVolume"];
                IntoChat.OS.Modules.Microsoft.Orleans.OrleansModuleHosting.ProvisionAzurite(
                    os,
                    new IntoChat.OS.Host.Cluster.AzuriteOptions
                    {
                        Enabled = true,
                        PersistentStorage = true,
                        DataVolume = !string.IsNullOrWhiteSpace(configuredVolume)
                            ? configuredVolume
                            : (!string.IsNullOrWhiteSpace(az.DatabaseName) ? az.DatabaseName : "intochat-azurite-data"),
                    });
            }
        }

        // A local run may back the credential vault with a container; the projection launches it on request and hands the
        // OS the keys its secrets backend binds (IntoChatOS:Secrets:{Vaultwarden,OnePassword}:LocalContainer).
        os.AddProjection(new SecretsVaultProjection(os));

        return os;
    }

    private static void EnsureNotLocalProcess(ResourceBacking backing, string resource)
    {
        if (backing == ResourceBacking.LocalProcess)
        {
            throw new ArgumentException(
                $"{resource} does not support {nameof(ResourceBacking)}.{nameof(ResourceBacking.LocalProcess)}; use {nameof(ResourceBacking.LocalContainer)}, {nameof(ResourceBacking.Cloud)}, or {nameof(ResourceBacking.Off)}.",
                nameof(backing));
        }
    }
}
