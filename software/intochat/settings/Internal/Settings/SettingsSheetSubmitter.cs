using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Sdk.AI.Connections;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Settings.Internal.Settings;

internal static class SettingsSheetSubmitter
{
    public static async Task<(SettingsAppState Next, Rejected? Rejection)> SubmitAsync(
        SettingsCommandRouter router,
        SettingsTurn turn,
        SettingsAppState state,
        SettingsSubmitSheet request)
    {
        var sheet = string.IsNullOrWhiteSpace(request.Sheet) ? (state.Sheet ?? "") : request.Sheet.Trim();
        string Val(string key) => request.Values is not null && request.Values.TryGetValue(key, out var v) ? v?.Trim() ?? "" : "";
        return sheet switch
        {
            "install-link" => await SubmitInstallLinkAsync(turn, state, Val("link")),
            "ollama-config" => await SubmitOllamaConfigAsync(router, turn, state, Val("endpoint"), Val("reasoningEffort")),
            "invite" => await SubmitInviteAsync(router, turn, state, Val("handle"), Val("role")),
            "export-archive" => await SubmitExportArchiveAsync(router, turn, state, Val("archiveJson")),
            "confirm-delete" => await SubmitConfirmDeleteAsync(router, turn, state, Val("confirmation")),
            "conflict" => await router.HandleSetConflictPolicyAsync(turn, state, new SettingsSetConflictPolicy(Val("policy"))),
            _ => await SubmitCustomSheetAsync(turn, state, sheet, Val("value")),
        };
    }

    private static async Task<(SettingsAppState, Rejected?)> SubmitInstallLinkAsync(SettingsTurn turn, SettingsAppState state, string link)
    {
        if (Decision.Check("install-link", SettingsRules.InstallLinkUrlRule(link)) is { } refused) { return (state, refused.Rejection); }
        await turn.UserSettings.SetVariable("apps.last-install-link", link);
        return (state with { Sheet = null, Status = $"Inspecting Smart App manifest from {link}." }, null);
    }

    private static async Task<(SettingsAppState, Rejected?)> SubmitOllamaConfigAsync(
        SettingsCommandRouter router,
        SettingsTurn turn,
        SettingsAppState state,
        string endpoint,
        string rawEffort)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return (state, new Rejected("ollama-config", ["invalid_endpoint"], ["Local server endpoint must be an absolute http or https URL."]));
        }

        if (turn.BrainId is { Value.Length: > 0 } nodeBrain)
        {
            try { await turn.Brain.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(nodeBrain, "local-ollama")).ConfigureNode(new InferenceNodeConfig(endpoint, "Local Ollama / OpenAI Server", InferenceNodeKind.LocalServer)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "ConfigureNode optional."); }
        }

        if (SettingsControls.TryNormalizeReasoningEffort(rawEffort) is { } effort) { await turn.UserSettings.SetVariable(SettingsControls.ReasoningEffortVariable, effort); }
        return ((await router.SyncActiveSectionAsync(turn, state, state)) with { Sheet = null, Status = $"Saved local model endpoint {endpoint}." }, null);
    }

    private static async Task<(SettingsAppState, Rejected?)> SubmitInviteAsync(
        SettingsCommandRouter router,
        SettingsTurn turn,
        SettingsAppState state,
        string handle,
        string role)
    {
        if (string.IsNullOrWhiteSpace(handle)) { return (state, new Rejected("invite-teammate", ["handle_required"], ["Enter a teammate @handle to invite."])); }
        if (!string.IsNullOrWhiteSpace(role)) { await turn.UserSettings.SetVariable("team.last-invite-role", role); }
        var (teamState, _) = await router.Workspace.LookupHandleAsync(turn, state, new SettingsLookupHandle(handle));
        return (teamState with { Section = "team", Sheet = null, Status = $"Looked up {handle} for invite." }, null);
    }

    private static async Task<(SettingsAppState, Rejected?)> SubmitExportArchiveAsync(
        SettingsCommandRouter router,
        SettingsTurn turn,
        SettingsAppState state,
        string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            var (exp, expRes) = await router.Danger.ExportBrainAsync(turn, state);
            return (exp with { Section = "danger", Sheet = null, Status = expRes.Status }, null);
        }

        var (imp, impRes) = await router.Danger.ImportBrainAsync(turn, state, new SettingsImportBrain(json));
        return impRes.Rejection is { } rej ? (imp, rej) : (imp with { Section = "danger", Sheet = null, Status = impRes.Status }, null);
    }

    private static async Task<(SettingsAppState, Rejected?)> SubmitConfirmDeleteAsync(
        SettingsCommandRouter router,
        SettingsTurn turn,
        SettingsAppState state,
        string confirmation)
    {
        if (Decision.Check("confirm-delete", SettingsRules.SheetResetConfirmationRule(confirmation)) is { } refused) { return (state, refused.Rejection); }
        var afterStop = state;
        try { (afterStop, _) = await router.Danger.StopInoAsync(turn, state, new SettingsStopIno(CancelFlows: true, Confirmed: true)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Security posture stop optional during brain reset confirmation."); }
        return (afterStop with { Sheet = null, Status = "Brain reset confirmed." }, null);
    }

    private static async Task<(SettingsAppState, Rejected?)> SubmitCustomSheetAsync(SettingsTurn turn, SettingsAppState state, string sheet, string value)
    {
        if (!string.IsNullOrWhiteSpace(sheet) && !string.IsNullOrWhiteSpace(value)) { await turn.UserSettings.SetVariable($"settings.sheet.{SettingsControls.SheetFormKey(sheet)}", value); }
        return (state with { Sheet = null, Status = $"Applied {sheet} configuration." }, null);
    }
}
