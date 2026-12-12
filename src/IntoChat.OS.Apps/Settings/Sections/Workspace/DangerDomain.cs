using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;


/// <summary>How Ino was stopped, read from the security posture.</summary>
public sealed record InoStopStatus(DateTimeOffset At, string Reason, bool CancelledFlows)
{
    public const string Text = SecurityPosture.StopText;

    public static InoStopStatus? Of(ContextSnapshot? posture)
        => posture?.Entries.FirstOrDefault(static entry => entry.Name == SecurityPosture.StopEntry) is { } entry
            && entry.EffectiveTags.Contains(ContextTags.Interrupt)
            && entry.Provenance is { Trust: ContextTrust.User or ContextTrust.Platform } provenance
            ? new InoStopStatus(provenance.At, entry.Text, entry.EffectiveTags.Contains(SecurityPosture.CancelFlowsTag))
            : null;
}

/// <summary>The archive and kill-switch commands. The only place that exports, restores or stops the brain.</summary>
public sealed class DangerDomain
{
    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ExportBrainAsync(SettingsTurn turn, SettingsAppState state)
    {
        var brainId = turn.BrainId?.Value ?? string.Empty;
        var snapshot = await PortableBrainArchive.ExportAsync(
            brainId, turn.UserSettings, RequireProfile(turn), turn.OptionalNeuron<IBehaviorHost>(IBehaviorHost.DefaultKey), turn.OptionalSingleton<IPosts>());
        var json = PortableBrainArchive.ToJson(snapshot);
        return (
            state with { General = state.General with { ExportedArchiveJson = json } },
            new SettingsActionResult($"Exported portable brain archive ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger", NavigateSheet: "export-archive"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ImportBrainAsync(
        SettingsTurn turn, SettingsAppState state, SettingsImportBrain request)
    {
        if (Decision.Check("import-brain", SettingsRules.HasPortableArchiveRule(request.ArchiveJson, state.General.ExportedArchiveJson)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var archiveJson = string.IsNullOrWhiteSpace(request.ArchiveJson) ? state.General.ExportedArchiveJson! : request.ArchiveJson;
        var snapshot = PortableBrainArchive.FromJson(archiveJson);
        await PortableBrainArchive.ImportAsync(
            snapshot, turn.UserSettings, RequireProfile(turn), turn.OptionalNeuron<IBehaviorHost>(IBehaviorHost.DefaultKey), turn.OptionalSingleton<IPosts>());
        var user = await turn.UserSettings.Read();
        return (
            state with { General = state.General.HydrateFrom(user, archiveJson: archiveJson) },
            new SettingsActionResult($"Restored portable brain archive from {snapshot.BrainId} ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StopInoAsync(
        SettingsTurn turn, SettingsAppState state, SettingsStopIno request)
    {
        if (!request.Confirmed)
        {
            var armed = state with { General = state.General with { ConfirmingInoStop = true, CancelInoFlows = request.CancelFlows } };
            return (armed, new SettingsActionResult("Confirm to stop Ino.", NavigateSection: "danger"));
        }

        var posture = RequirePosture(turn);
        string[] tags = request.CancelFlows ? [ContextTags.Interrupt, SecurityPosture.CancelFlowsTag] : [ContextTags.Interrupt];
        try { await posture.Set(new ContextEntry(SecurityPosture.StopEntry, InoStopStatus.Text, [], tags)); }
        catch (RuleViolationException refused)
        {
            return (state with { General = state.General with { ConfirmingInoStop = false } }, SettingsActionResult.Refused(refused.Rejected));
        }

        var stopped = InoStopStatus.Of(await posture.Read());
        var next = state with { General = state.General with { InoStopped = stopped, ConfirmingInoStop = false, CancelInoFlows = false } };
        return (next, new SettingsActionResult(
            request.CancelFlows ? "Ino is stopped, and its running flows were cancelled." : "Ino is stopped.", NavigateSection: "danger"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ResumeInoAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key) is not { } posture)
        {
            return (state, new SettingsActionResult("Ino is not stopped.", NavigateSection: "danger"));
        }

        try { await posture.Remove(SecurityPosture.StopEntry); }
        catch (RuleViolationException refused) { return (state, SettingsActionResult.Refused(refused.Rejected)); }

        var stopped = InoStopStatus.Of(await posture.Read());
        return (
            state with { General = state.General with { InoStopped = stopped } },
            new SettingsActionResult("Ino is running again. Flows cancelled by the stop stay cancelled.", NavigateSection: "danger"));
    }

    public SettingsAppState HandleToggled(SettingsAppState state, string key, bool isOn)
        => key == DangerSection.CancelInoFlowsKey
            ? state with { General = state.General with { CancelInoFlows = isOn } }
            : state;

    internal static async Task<ContextSnapshot?> TryReadPostureAsync(SettingsTurn turn)
    {
        if (turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key) is not { } posture) { return null; }
        try { return await posture.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "The security posture is unavailable during detached preview."); return null; }
    }

    private static IProfile RequireProfile(SettingsTurn turn)
        => turn.OptionalNeuron<IProfile>("profile")
            ?? throw new InvalidOperationException("The profile is unavailable, so the brain archive cannot be exported or restored.");

    private static IAgentContext RequirePosture(SettingsTurn turn)
        => turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key)
            ?? throw new InvalidOperationException("The security posture is unavailable, so Ino cannot be stopped or resumed here.");
}
