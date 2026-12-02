using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.experience-store-state")]
internal sealed record ExperienceStoreState
{
    [Id(0)] public InstalledExperienceRecord[] Installed { get; init; } = [];
}

[DigitalBrain.Signal("apps.experiences-changed")]
internal sealed record ExperiencesChanged(int InstalledCount) : DigitalBrain.Signal;

/// <summary>
/// Per-brain durable Experience installation ledger backing <see cref="IExperienceStore"/>.
/// Delegates SHA-256 verification, behavior script mounting, screen activation, and memory rule seeding to <see cref="AppInstaller"/>.
/// </summary>
[Neuron("apps.experiences")]
internal sealed class ExperienceStoreNeuron(AppInstaller? installer = null, MarketplaceView? marketplace = null)
    : Neuron<ExperienceStoreState>, IExperienceStore
{
    static ExperienceStoreNeuron()
    {
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
    }

    public Task<InstalledExperienceRecord[]> ListInstalled()
    {
        RequireSameBrain();
        return Task.FromResult(State.Installed ?? []);
    }

    public Task<InstalledExperienceRecord?> ReadInstalled(string experienceId)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(experienceId))
        {
            return Task.FromResult<InstalledExperienceRecord?>(null);
        }

        var normalized = experienceId.Trim();
        var match = (State.Installed ?? []).FirstOrDefault(item =>
            string.Equals(item.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match);
    }

    public async Task<ExperienceInstallOutcome> InstallExperience(string experienceId, string approvedSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        RequirePersonCaller();
        if (installer is null)
        {
            return ExperienceInstallOutcome.Refused(experienceId, "Experience installer is unavailable in this host.");
        }

        var normalizedId = experienceId.Trim();
        var bundle = marketplace is not null
            ? await marketplace.ReadExperience(normalizedId, CancellationToken.None).ConfigureAwait(true)
            : null;
        if (bundle is null)
        {
            return ExperienceInstallOutcome.Refused(normalizedId, $"Experience '{normalizedId}' is not in the Marketplace.");
        }

        return await InstallBundleCoreAsync(bundle, approvedSha256).ConfigureAwait(true);
    }

    public async Task<ExperienceInstallOutcome> InstallBundle(ExperienceBundle bundle, string approvedSha256)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        RequirePersonCaller();
        if (installer is null)
        {
            return ExperienceInstallOutcome.Refused(bundle.Manifest.ExperienceId, "Experience installer is unavailable in this host.");
        }

        return await InstallBundleCoreAsync(bundle, approvedSha256).ConfigureAwait(true);
    }

    public async Task<bool> UninstallExperience(string experienceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        RequirePersonCaller();
        var normalized = experienceId.Trim();
        var existing = (State.Installed ?? []).FirstOrDefault(item =>
            string.Equals(item.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase));

        var uninstalled = installer is not null
            ? await installer.UninstallExperience(normalized, existing, CancellationToken.None).ConfigureAwait(true)
            : existing is not null;

        if (existing is null && !uninstalled)
        {
            return false;
        }

        var next = (State.Installed ?? [])
            .Where(item => !string.Equals(item.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await Save(State with { Installed = next }, new ExperiencesChanged(next.Length)).ConfigureAwait(true);
        return true;
    }

    private async Task<ExperienceInstallOutcome> InstallBundleCoreAsync(ExperienceBundle bundle, string approvedSha256)
    {
        var outcome = await installer!.InstallExperience(bundle, approvedSha256, CancellationToken.None).ConfigureAwait(true);
        if (!outcome.Ok || string.IsNullOrWhiteSpace(outcome.InstalledSha256))
        {
            return outcome;
        }

        var record = new InstalledExperienceRecord(
            ExperienceId: bundle.Manifest.ExperienceId,
            Publisher: bundle.Manifest.Publisher,
            Version: bundle.Manifest.Version,
            Title: bundle.Manifest.Title,
            Sha256: outcome.InstalledSha256,
            MountedScripts: outcome.MountedScripts ?? [],
            ActivatedScreens: outcome.ActivatedScreens ?? [],
            SeededRuleIds: outcome.SeededRuleIds ?? [],
            InstalledAt: Context.Time.GetUtcNow());

        var remaining = (State.Installed ?? [])
            .Where(item => !string.Equals(item.ExperienceId, record.ExperienceId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        remaining.Add(record);
        InstalledExperienceRecord[] next = [.. remaining.OrderBy(static r => r.Title, StringComparer.OrdinalIgnoreCase)];
        await Save(State with { Installed = next }, new ExperiencesChanged(next.Length)).ConfigureAwait(true);
        return outcome;
    }

    private void RequirePersonCaller()
    {
        if (Context.Caller is not { Actor: Actor.Person } caller || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Installing or uninstalling an Experience requires the brain's owner acting as a person.");
        }
    }
}
