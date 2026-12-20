using System.Globalization;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Apps.Creator;

public sealed partial class CreatorApp
{
    [On]
    public async Task SelectBehavior(CreatorSelectBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.SelectBehaviorAsync(Services, State, request));
    }

    [On]
    public async Task NewBehavior(CreatorNewBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.NewBehaviorAsync(Services, State, request));
    }

    [On]
    public async Task EditBehaviorFeature(CreatorEditBehaviorFeature request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await CreatorSkillsDomain.EditBehaviorFeatureAsync(Services, State, request) is { } next) { await Show(next); }
    }

    [On]
    public async Task EditBehaviorScript(CreatorEditBehaviorScript request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await CreatorSkillsDomain.EditBehaviorScriptAsync(Services, State, request) is { } next) { await Show(next); }
    }

    [On]
    public Task ToggleScriptEditor(CreatorToggleScriptEditor request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { ShowScriptEditor = request.Show ?? !State.ShowScriptEditor });
    }

    [On]
    public Task ToggleTelemetryDrawer(CreatorToggleTelemetryDrawer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { ShowTelemetryDrawer = request.Show ?? !State.ShowTelemetryDrawer });
    }

    [On]
    public Task SelectSkillTab(CreatorSelectSkillTab request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State.SetSkillTab(request.Tab));
    }

    [On]
    public async Task OnSkillEvolved(SkillEvolved evolved)
    {
        ArgumentNullException.ThrowIfNull(evolved);
        await Show(await CreatorSkillsDomain.RefreshBehaviorsAsync(Services, State));
    }

    [On]
    public async Task ExecuteBehaviorScenarios(CreatorRunScenarios request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillExecutionDomain.ExecuteBehaviorScenariosAsync(Services, State, request));
    }

    [On]
    public async Task ApproveSkill(CreatorApproveSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillExecutionDomain.ApproveSkillAsync(Services, State, request));
    }

    [On]
    public async Task HotMountBehavior(CreatorHotMountBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillExecutionDomain.HotMountBehaviorAsync(Services, State, request));
    }

    [On]
    public async Task UnmountBehavior(CreatorUnmountBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await CreatorSkillExecutionDomain.UnmountBehaviorAsync(Services, State, request) is { } next) { await Show(next); }
    }

    [On]
    public async Task OpenShareExperienceSheet(CreatorOpenShareExperienceSheet request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorExperienceShareDomain.OpenShareExperienceSheetAsync(Services, State, request));
    }

    [On]
    public Task ShareSheetStep(CreatorShareSheetStep request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(CreatorExperienceShareDomain.ShareSheetStep(State, request));
    }

    [On]
    public async Task EditShareField(CreatorEditShareField request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (CreatorExperienceShareDomain.EditShareField(State, request) is { } next) { await Show(next); }
    }

    [On]
    public async Task PublishExperienceBundle(CreatorPublishExperienceBundle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorExperienceShareDomain.PublishExperienceBundleAsync(Services, State, request));
    }

    [On]
    public Task SearchSkills(CreatorSearchSkills request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(CreatorSkillsDomain.SearchSkills(State, request));
    }

    [On]
    public async Task RefreshObservatory(CreatorRefreshObservatory request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nextObservatory = await ReadObservatorySummaryAsync(State.Observatory, State.ProjectedTopology);
        await Show(State with { Observatory = nextObservatory });
    }

    [On]
    public async Task PackSkill(CreatorPackSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = Blank(request.SkillId) ?? Blank(State.ActiveBehavior?.ExperienceId) ?? Blank(State.ActiveBehavior?.ScriptId) ?? "intochat/studio-skill";
        var version = Blank(request.Version) ?? "1.0.0";
        if (SkillPackager is not { } packager)
        {
            await Show(State with { Observatory = State.Observatory with { ExportedBundleStatus = $"Packager unavailable for {targetId}" }, Status = "Skill packager is unavailable in this brain." });
            return;
        }
        await RunPackSkillAsync(packager, targetId, version, request.PublishToMarketplace);
    }

    private async Task RunPackSkillAsync(ISkillPackager packager, string targetId, string version, bool publish)
    {
        try
        {
            var result = await packager.PackAsync(targetId, version);
            if (!result.Succeeded || result.Bundle is not { } bundle)
            {
                var err = result.Error ?? "Verification failed.";
                await Show(State with { Observatory = State.Observatory with { ExportedBundleStatus = $"Blocked: {err}" }, Status = $"Could not export {targetId}: {err}" });
                return;
            }
            var publishNote = string.Empty;
            if (publish && Marketplace is { } marketplace) { await marketplace.UpsertSkill(bundle); publishNote = " · published"; }
            await ShowPackedOutcomeAsync(bundle, publishNote);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Observatory_pack_failed(_logger, error, targetId);
            await Show(State with { Observatory = State.Observatory with { ExportedBundleStatus = $"Failed: {error.Message}" }, Status = $"Could not pack {targetId}: {error.Message}" });
        }
    }

    private Task ShowPackedOutcomeAsync(SkillBundle bundle, string publishNote)
    {
        var eval = bundle.EvalCertificate;
        var nextObs = State.Observatory with
        {
            LatestEvalSkillId = bundle.Manifest.SkillId,
            LatestEvalPassAt1 = eval.HeldOutPassAt1,
            LatestEvalBaselinePassAt1 = eval.BaselinePassAt1,
            LatestEvalEce = eval.ExpectedCalibrationError,
            LatestEvalOffloadRatio = eval.OffloadRatio,
            LatestEvalPassed = eval.BddTotalCount > 0 && eval.BddPassedCount >= eval.BddTotalCount && eval.FoilFalsePositives == 0,
            ExportedBundleStatus = string.Create(CultureInfo.InvariantCulture,
                $"Packed {bundle.Manifest.SkillId} ({eval.HeldOutPassAt1:P0} Pass@1, ECE {eval.ExpectedCalibrationError:0.000}){publishNote}"),
        };
        return Show(State with { Observatory = nextObs, ShowTelemetryDrawer = true, Status = nextObs.ExportedBundleStatus! });
    }
}
