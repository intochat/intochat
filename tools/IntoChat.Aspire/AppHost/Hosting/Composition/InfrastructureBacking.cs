using IntoChat.Data;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using Postgres.Software.Postgres;
using Postgres.Software.Postgres.Contracts;
using PostgresModuleOptions = Postgres.Software.Postgres.Contracts.PostgresModuleOptions;

namespace IntoChat.Aspire.Hosting;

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

    public InfrastructureBackingBuilder ArtCraft(ResourceBacking backing = ResourceBacking.LocalContainer)
        => SetPolicy("artcraft", nameof(ArtCraft), backing, null);

    public InfrastructureBackingBuilder Playwright(ResourceBacking backing = ResourceBacking.LocalContainer)
        => SetPolicy("playwright", nameof(Playwright), backing, null);

    public InfrastructureBackingBuilder Sandbox(ResourceBacking backing = ResourceBacking.LocalContainer)
        => SetPolicy("sandbox", nameof(Sandbox), backing, null);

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
        os = ApplyPlaywrightAndSandbox(os, profile);
        os = ApplyArtCraft(os, profile);
        ApplyAzurite(os, profile);
        AspireSoftwareProjector.ProjectVaultSoftware(os);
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
        if (!_policies.TryGetValue("postgres", out var pg) || pg.Backing != ResourceBacking.LocalContainer || !ShouldProvision(profile, new("postgres", "postgres"), pg.Backing))
        {
            return os;
        }

        ProjectLocalEnablement(os, profile, new("postgres", "postgres"), pg.Backing);
        return os;
    }

    private IntoChatOSBuilder ApplyPlaywrightAndSandbox(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (_policies.TryGetValue("playwright", out var pw) && pw.Backing == ResourceBacking.LocalContainer && ShouldProvision(profile, new("microsoft", "playwright"), pw.Backing))
        {
            ProjectLocalEnablement(os, profile, new("microsoft", "playwright"), pw.Backing);
        }

        if (_policies.TryGetValue("sandbox", out var sb) && sb.Backing == ResourceBacking.LocalContainer && ShouldProvision(profile, new("intochat", "sandbox"), sb.Backing))
        {
            ProjectLocalEnablement(os, profile, new("intochat", "sandbox"), sb.Backing);
        }

        return os;
    }

    private IntoChatOSBuilder ApplyArtCraft(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (_policies.TryGetValue("artcraft", out var ac) && ShouldProvision(profile, new("artcraft", "suite"), ac.Backing))
        {
            ProjectLocalEnablement(os, profile, new("artcraft", "suite"), ac.Backing);
            if (ac.Backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart)
            {
                AspireSoftwareProjector.ProjectArtCraftSoftware(os);
            }
        }

        return os;
    }

    private void ApplyAzurite(IntoChatOSBuilder os, DeploymentProfile profile)
    {
        if (!_policies.TryGetValue("azurite", out var az)
            || az.Backing != ResourceBacking.LocalContainer
            || os.Storage is not null
            || profile.IsExplicitlyDisabled("microsoft", "orleans"))
        {
            return;
        }

        var orleansSection = SoftwareConfiguration.Section("microsoft", "orleans");
        if (string.Equals(os.ApplicationBuilder.Configuration[$"{orleansSection}:Azurite:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var configuredVolume = os.ApplicationBuilder.Configuration[$"{orleansSection}:Azurite:DataVolume"];
        AspireSoftwareProjector.ProjectOrleansSoftware(
            os,
            useAzurite: true,
            dataVolume: !string.IsNullOrWhiteSpace(configuredVolume) ? configuredVolume : az.DatabaseName ?? "intochat-azurite-data");
    }

    private static bool ShouldProvision(DeploymentProfile profile, SoftwareId id, ResourceBacking backing)
        => backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart
            ? !profile.IsExplicitlyDisabled(id)
            : backing != ResourceBacking.Off && profile.IsEnabled(id);

    private static void ProjectLocalEnablement(IntoChatOSBuilder os, DeploymentProfile profile, SoftwareId id, ResourceBacking backing)
    {
        if (backing is ResourceBacking.LocalContainer or ResourceBacking.ExplicitStart && !profile.IsEnabled(id))
        {
            os.SetSetting(SoftwareConfiguration.EnabledKey(id), "true");
        }
    }

    private static bool IsContainerOnlySandbox(string id)
        => string.Equals(id, "sandbox", StringComparison.OrdinalIgnoreCase)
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
