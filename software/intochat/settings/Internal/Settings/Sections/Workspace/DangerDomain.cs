using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Sdk.AI.Agents.Context;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

internal sealed record InoStopStatus(DateTimeOffset At, string Reason, bool CancelledFlows)
{
    public const string Text = SecurityPosture.StopText;

    public static InoStopStatus? Of(ContextSnapshot? posture)
        => posture?.Entries.FirstOrDefault(static entry => entry.Name == SecurityPosture.StopEntry) is { } entry
            && entry.EffectiveTags.Contains(ContextTags.Interrupt)
            && entry.Provenance is { Trust: ContextTrust.User or ContextTrust.Platform } provenance
            ? new InoStopStatus(provenance.At, entry.Text, entry.EffectiveTags.Contains(SecurityPosture.CancelFlowsTag))
            : null;
}

internal sealed class DangerDomain
{
    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ExportBrainAsync(SettingsTurn turn, SettingsAppState state)
    {
        var snapshot = await PortableBrainArchive.ExportAsync(
            turn.BrainId?.Value ?? string.Empty, turn.UserSettings, RequireProfile(turn),
            turn.OptionalNeuron<IntoChat.Sdk.Sandbox.ISoftwareHost>(IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey));
        var json = PortableBrainArchive.ToJson(snapshot);
        return (state with { General = state.General with { ExportedArchiveJson = json } },
            new SettingsActionResult($"Exported portable brain archive ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger", NavigateSheet: "export-archive"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ImportBrainAsync(SettingsTurn turn, SettingsAppState state, SettingsImportBrain request)
    {
        if (Decision.Check("import-brain", SettingsRules.HasPortableArchiveRule(request.ArchiveJson, state.General.ExportedArchiveJson)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var archiveJson = string.IsNullOrWhiteSpace(request.ArchiveJson) ? state.General.ExportedArchiveJson! : request.ArchiveJson;
        var snapshot = PortableBrainArchive.FromJson(archiveJson);
        await PortableBrainArchive.ImportAsync(snapshot, turn.UserSettings, RequireProfile(turn), turn.OptionalNeuron<IntoChat.Sdk.Sandbox.ISoftwareHost>(IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey));
        var user = await turn.UserSettings.Read();
        return (state with { General = state.General.HydrateFrom(user, archiveJson: archiveJson) },
            new SettingsActionResult($"Restored portable brain archive from {snapshot.BrainId} ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StopInoAsync(SettingsTurn turn, SettingsAppState state, SettingsStopIno request)
    {
        if (!request.Confirmed)
        {
            return (state with { General = state.General with { ConfirmingInoStop = true, CancelInoFlows = request.CancelFlows } },
                new SettingsActionResult("Confirm to stop Ino.", NavigateSection: "danger"));
        }

        var posture = RequirePosture(turn);
        string[] tags = request.CancelFlows ? [ContextTags.Interrupt, SecurityPosture.CancelFlowsTag] : [ContextTags.Interrupt];
        try { await posture.Set(new ContextEntry(SecurityPosture.StopEntry, InoStopStatus.Text, [], tags)); }
        catch (RuleViolationException refused) { return (state with { General = state.General with { ConfirmingInoStop = false } }, SettingsActionResult.Refused(refused.Rejected)); }

        var stopped = InoStopStatus.Of(await posture.Read());
        var next = state with { General = state.General with { InoStopped = stopped, ConfirmingInoStop = false, CancelInoFlows = false } };
        return (next, new SettingsActionResult(request.CancelFlows ? "Ino is stopped, and its running flows were cancelled." : "Ino is stopped.", NavigateSection: "danger"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ResumeInoAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key) is not { } posture)
        {
            return (state, new SettingsActionResult("Ino is not stopped.", NavigateSection: "danger"));
        }

        try { await posture.Remove(SecurityPosture.StopEntry); }
        catch (RuleViolationException refused) { return (state, SettingsActionResult.Refused(refused.Rejected)); }
        return (state with { General = state.General with { InoStopped = InoStopStatus.Of(await posture.Read()) } },
            new SettingsActionResult("Ino is running again. Flows cancelled by the stop stay cancelled.", NavigateSection: "danger"));
    }

    public SettingsAppState HandleToggled(SettingsAppState state, string key, bool isOn)
        => key == DangerSection.CancelInoFlowsKey ? state with { General = state.General with { CancelInoFlows = isOn } } : state;

    internal static async Task<ContextSnapshot?> TryReadPostureAsync(SettingsTurn turn)
        => await turn.ReadOptionalAsync<IAgentContext, ContextSnapshot?>(SecurityPosture.Key, static async p => await p.Read(), "SecurityPosture");

    private static IProfile RequireProfile(SettingsTurn turn)
        => turn.OptionalNeuron<IProfile>("profile") ?? throw new InvalidOperationException("The profile is unavailable, so the brain archive cannot be exported or restored.");

    private static IAgentContext RequirePosture(SettingsTurn turn)
        => turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key) ?? throw new InvalidOperationException("The security posture is unavailable, so Ino cannot be stopped or resumed here.");
}