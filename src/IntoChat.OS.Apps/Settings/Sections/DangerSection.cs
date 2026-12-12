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

/// <summary>The kill switch and the portable archive: what can stop Ino or start this brain over.</summary>
internal sealed class DangerSection : ISettingsSection
{
    // The Danger zone's controlled check box: also cancel Ino's running flows when it is stopped.
    public const string CancelInoFlowsKey = "danger-stop-ino-cancel-flows";

    public IReadOnlyList<string> Pages => ["danger"];

    public Node Render(string pageId, SettingsContext context) =>
        SettingsPageRenderer.Render(Page(context), context);

    private static SettingsPageModel Page(SettingsContext context)
    {
        var state = context.General;
        var archiveRows = new List<SettingsRowModel>
        {
            new("danger:archive-actions", "Backup", "Export or restore a portable archive, or permanently reset this workspace.",
                Below: _ => HStack(Space.Sm)[
                    PrimaryButton("Export brain archive", "download")
                        .Key("danger:export-brain")
                        .Small()
                        .Sends(new SettingsExportBrain()),
                    SoftButton("Restore brain archive", "upload")
                        .Key("danger:import-brain")
                        .Small()
                        .Sends(new SettingsImportBrain()),
                    DangerButton("Delete account / reset brain", Icons.Trash2)
                        .Key("danger:reset-brain")
                        .Small()
                        .Sends(new SettingsNavigate("danger", "", "confirm-delete"))
                ]),
        };
        if (!string.IsNullOrWhiteSpace(state.ExportedArchiveJson))
        {
            archiveRows.Add(new SettingsRowModel(
                "danger:exported-archive",
                "Exported brain archive",
                Custom: new SettingsCustomField(ctx => CodeBlock("Exported brain archive", ctx.General.ExportedArchiveJson ?? "", "json"))));
        }

        return new SettingsPageModel(
            "danger",
            "Danger zone",
            "Back up this workspace, stop Ino, or start over.",
            [InoStopGroup(context, state), new SettingsGroupModel("archive", "Backup and reset", archiveRows)],
            Danger: true);
    }

    // The cancel-flows choice is mounted in every state of the card (a child that comes and goes is read after it is gone), so
    // it can still be changed in the confirmation, and while stopped it shows, read-only, what the stop did.
    private static Node CancelFlowsCheckBox(SettingsContext context, GeneralAppearanceState state)
        => context.Children.CheckBox(CancelInoFlowsKey, new CheckBoxProps(
            "Also cancel Ino's running flows (cannot be undone)",
            AutomationName: "Also cancel Ino's running flows",
            IsOn: state.CancelInoFlows));

    // Stop Ino: the brain owner's kill switch. Stopped, it says since when and offers Resume; running, it offers Stop, which a
    // second click confirms. Flows the stop cancelled stay cancelled after Resume, and the copy says so.
    private static SettingsGroupModel InoStopGroup(SettingsContext context, GeneralAppearanceState state)
    {
        if (state.InoStopped is { } stopped)
        {
            var since = $"Stopped since {stopped.At.ToUniversalTime().ToString("d MMM, HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture)}";
            return new SettingsGroupModel("ino-stop", "Ino",
            [
                new SettingsRowModel("danger:ino-stopped", "Ino is stopped",
                    stopped.CancelledFlows
                        ? "Resume lets Ino start flows and answer again. The flows this stop cancelled stay cancelled; start them again if you need them."
                        : "Resume lets Ino start flows and answer again. Flows that were waiting carry on.",
                    Control: _ => PrimaryButton("Resume Ino", Icons.Play)
                        .Key("danger:resume-ino")
                        .Small()
                        .Sends(new SettingsResumeIno()),
                    Below: _ => VStack(Space.Xs)[
                        StatusPill(StatusKind.Error, since),
                        // Read-only while stopped: it records what this stop did to the flows that were running.
                        context.Children.CheckBox(CancelInoFlowsKey, new CheckBoxProps(
                            stopped.CancelledFlows ? "Ino's running flows were cancelled" : "Ino's running flows were kept",
                            IsEnabled: false,
                            AutomationName: "Also cancel Ino's running flows",
                            IsOn: stopped.CancelledFlows))
                    ]),
            ], Description: "Ino is stopped: it starts no flows, takes no turns and does nothing on its own.");
        }

        if (state.ConfirmingInoStop)
        {
            return new SettingsGroupModel("ino-stop", "Stop Ino?",
            [
                new SettingsRowModel("danger:ino-confirm", "Confirm stop",
                    "Ino stops starting flows, taking turns and acting on its own until you resume it.",
                    Below: _ => VStack(Space.Sm)[
                        CancelFlowsCheckBox(context, state),
                        state.CancelInoFlows
                            ? StatusPill(StatusKind.Error, "Ino's running flows will be cancelled. This cannot be undone: Resume does not restart them.")
                            : StatusPill(StatusKind.Idle, "Running flows are kept and wait at their next step."),
                        HStack(Space.Sm)[
                            DangerPrimaryButton(state.CancelInoFlows ? "Stop Ino and cancel flows" : "Stop Ino now", "power-off")
                                .Key("danger:stop-ino-confirm")
                                .Small()
                                .Sends(new SettingsStopIno(state.CancelInoFlows, Confirmed: true)),
                            Button("Keep Ino running", "x")
                                .Key("danger:stop-ino-dismiss")
                                .Small()
                                .Sends(new SettingsDismissStopIno())
                        ]
                    ]),
            ]);
        }

        return new SettingsGroupModel("ino-stop", "Ino",
        [
            new SettingsRowModel("danger:ino-running", "Stop Ino",
                "Stop Ino from starting flows, taking turns and acting on its own. Only you, the brain's owner, can stop or resume it.",
                Control: _ => DangerButton("Stop Ino", "power-off")
                    .Key("danger:stop-ino")
                    .Small()
                    .Sends(new SettingsStopIno(state.CancelInoFlows)),
                Below: _ => CancelFlowsCheckBox(context, state)),
        ]);
    }
}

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
