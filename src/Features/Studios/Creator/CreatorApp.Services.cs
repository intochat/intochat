using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Creator;

public sealed partial class CreatorApp
{
    public static string? UnitAlias(string id) => CreatorInspectionDomain.UnitAlias(id);

    internal ILogger Logger => _logger;
    internal IRoslynSandboxBridge? RoslynBridge => _roslynBridge;
    internal IDebuggerReads? DebuggerReads => OptionalService<IDebuggerReads>(IDebuggerReads.DefaultKey);
    internal ITraceReader? TraceReader => OptionalService<ITraceReader>(ITraceReader.DefaultKey);
    internal IUiIntrospector? UiIntrospector => OptionalService<IUiIntrospector>(IUiIntrospector.DefaultKey);
    internal IPosts? Posts => OptionalSingleton<IPosts>();
    internal IMarketplace? Marketplace => _grains?.GetGrain<IMarketplace>(IMarketplace.Key)
        ?? OptionalNeuron<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));
    internal IExperienceStore? ExperienceStore => OptionalService<IExperienceStore>(IExperienceStore.DefaultKey);
    internal IBehaviorHost? BehaviorHost => OptionalSingleton<IBehaviorHost>();
    internal IConfirmationRequests? ConfirmationRequests => OptionalService<IConfirmationRequests>(IConfirmations.ConfirmationsNeuronKey);
    internal IRoslyn? RoslynService => OptionalSingleton<IRoslyn>();
    internal ICodeGraph? CodeGraphService => OptionalService<ICodeGraph>(ICodeGraph.DefaultKey);

    private IApprovals? Approvals => OptionalService<IApprovals>(ApprovalsKey);
    private IConfirmationInbox? ConfirmationInbox => OptionalService<IConfirmationInbox>(IConfirmations.ConfirmationsNeuronKey);
    private ISkillPackager? SkillPackager => OptionalService<ISkillPackager>(ISkillPackager.DefaultKey)
        ?? (TryBrainIdValue() is { Length: > 0 } bid ? OptionalNeuron<ISkillPackager>(new NeuronId(new BrainId(bid), "apps.skill-packager", ISkillPackager.DefaultKey)) : null);

    internal ISkill? Skill(string skillId) => OptionalService<ISkill>(skillId);
    internal IApp? AppByKey(string key) => OptionalService<IApp>(key);
    internal BrainId BrainIdOf() => Id.Brain;
    internal DateTimeOffset NowUtc() => CurrentUtcNow(_time);

    internal string TryBrainIdValue()
        => ResolveBrainId(error => _logger.LogDebug(error, "Creator brain id is unavailable outside neuron activation."))?.Value ?? string.Empty;

    internal bool IsNonPersonCaller()
    {
        try { return Context.Caller is { } caller && caller.Actor is not (DigitalBrain.Access.Actor.Person or DigitalBrain.Access.Actor.Kernel); }
        catch (InvalidOperationException) { return false; }
    }

    internal string? TryCallerAccount()
    {
        try { return Context.Caller?.For?.Account; }
        catch (InvalidOperationException) { return null; }
    }

    private string? SelectedAlias() => State.Selected is { Kind: Selection.Node } node ? UnitAlias(node.Id) : null;
    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task RefreshAsync()
    {
        var nextApprovals = await ReadApprovalsSafeAsync();
        var (nextSynapses, nextDeployedUnits) = await ReadMountedBehaviorsSafeAsync();
        var nextTopology = await ReadTopologySafeAsync();
        var projected = State with
        {
            ProjectedApprovals = nextApprovals,
            ProjectedSynapses = nextSynapses,
            ProjectedDeployedUnits = nextDeployedUnits,
            ProjectedTopology = nextTopology,
            Observatory = await ReadObservatorySummaryAsync(State.Observatory, nextTopology),
        };
        await Show(await CreatorSkillsDomain.RefreshBehaviorsAsync(Services, projected));
    }

    private async Task<Approval[]> ReadApprovalsSafeAsync()
    {
        if (Approvals is not { } approvals) { return State.ProjectedApprovals; }
        try { return [.. await approvals.Pending()]; }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_Approvals_are_optional(_logger, error); return State.ProjectedApprovals; }
    }

    private async Task<(CreatorSynapseDefinition[] Synapses, DeployedSource[] Deployed)> ReadMountedBehaviorsSafeAsync()
    {
        if (BehaviorHost is not { } behaviorHost) { return (State.ProjectedSynapses, State.ProjectedDeployedUnits); }
        try
        {
            var mounted = await behaviorHost.ListMounted();
            var synapses = mounted.Select(static m => new CreatorSynapseDefinition(
                $"reaction:{m.ScriptId}", CreatorSynapseForm.Reaction, m.ScriptId,
                m.SubscribedSignals.Length > 0 ? $"Signals: {string.Join(", ", m.SubscribedSignals)}" : "Mounted C# behavior",
                (int)m.ProcessedCount, m.LastError is { Length: > 0 } ? "Failed" : "Succeeded")).ToArray();
            var deployed = mounted.Select(m => new DeployedSource(
                m.ScriptId, m.Sha256, [m.ScriptId],
                m.Status == BehaviorMountStatus.Faulted ? DeployStatus.Failed : DeployStatus.Deployed,
                m.LastError, m.MountedAt ?? NowUtc())).ToArray();
            return (synapses, deployed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Behavior_host_list_is_optional(_logger, error);
            return (State.ProjectedSynapses, State.ProjectedDeployedUnits);
        }
    }

    private async Task<BrainTopology> ReadTopologySafeAsync()
    {
        if (DebuggerReads is not { } reads) { return State.ProjectedTopology; }
        try { return await reads.Topology(); }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_Topology_read_is_optional(_logger, error); return State.ProjectedTopology; }
    }

    private async Task InspectAsync()
    {
        var inspection = await CreatorInspectionDomain.InspectSelectionAsync(Services, State, State.ActiveTimelineHops);
        await Show(State with { Inspection = inspection, ReplayStepCount = ReplayScript.Steps(inspection.Hops).Length });
    }

    private async Task<CreatorObservatorySummary> ReadObservatorySummaryAsync(CreatorObservatorySummary current, BrainTopology topology)
    {
        var updated = current with { KnotCount = Math.Max(current.KnotCount, topology.Nodes.Count) };
        updated = await TryReadResonanceScorecardAsync(updated);
        return await TryReadMarketplaceEvalAsync(updated);
    }

    private async Task<CreatorObservatorySummary> TryReadResonanceScorecardAsync(CreatorObservatorySummary current)
    {
        if (_resonance is not { } resonance) { return current; }
        try
        {
            var brainValue = TryBrainIdValue();
            var brain = BrainId.IsValid(brainValue) ? new BrainId(brainValue) : new BrainId("owner");
            var sc = await resonance.HostFor(brain).GetReadinessScorecard(brain);
            return current with { System1OffloadPercent = sc.System1OffloadPercent, FractalDimension = sc.FractalDimension, PromotedRuleCount = sc.PromotedRuleCount, KnotCount = sc.KnotCount };
        }
        catch (Exception error) when (error is not OperationCanceledException) { Debug_Observatory_read_optional(_logger, error); return current; }
    }

    private async Task<CreatorObservatorySummary> TryReadMarketplaceEvalAsync(CreatorObservatorySummary current)
    {
        if (current.LatestEvalSkillId is not null || Marketplace is not { } marketplace) { return current; }
        try
        {
            var firstSkill = (await marketplace.ListSkills()).FirstOrDefault();
            if (firstSkill is null || await marketplace.ReadSkill(firstSkill.SkillId) is not { EvalCertificate: { } eval }) { return current; }
            return current with
            {
                LatestEvalSkillId = firstSkill.SkillId,
                LatestEvalPassAt1 = eval.HeldOutPassAt1,
                LatestEvalBaselinePassAt1 = eval.BaselinePassAt1,
                LatestEvalEce = eval.ExpectedCalibrationError,
                LatestEvalOffloadRatio = eval.OffloadRatio,
                LatestEvalPassed = eval.BddTotalCount > 0 && eval.BddPassedCount >= eval.BddTotalCount && eval.FoilFalsePositives == 0,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException) { Debug_Observatory_read_optional(_logger, error); return current; }
    }

    private T? OptionalService<T>(string key) where T : class
    {
        try { return Brain.Get<T>(key); }
        catch (InvalidOperationException) { return null; }
        catch (DigitalBrain.Invocation.BindingException) { return null; }
    }

    private T? OptionalNeuron<T>(NeuronId id) where T : class
    {
        try { return Context.ClassOf(id.Type) is null ? null : Brain.Get<T>(id); }
        catch (InvalidOperationException) { return null; }
        catch (DigitalBrain.Invocation.BindingException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private T? OptionalSingleton<T>() where T : class
    {
        try { return Brain.Get<T>(); }
        catch (InvalidOperationException) { return null; }
        catch (DigitalBrain.Invocation.BindingException) { return null; }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A scenario run that fails says why in its transcript.")]
    private static partial void Warn_A_scenario_run_that_fails_says_why_i(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sharing to profile is optional when the profile neuron is not registered.")]
    private static partial void Warn_Sharing_to_profile_is_optional_when_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Approval resolution failed.")]
    private static partial void Warn_Approval_resolution_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Reject resolution failed.")]
    private static partial void Warn_Reject_resolution_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Revoking grants for script '{name}' failed.")]
    private static partial void Warn_Revoking_grants_for_script_failed(ILogger logger, Exception exception, string name);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Approvals are optional.")]
    private static partial void Warn_Approvals_are_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Behavior host list is optional.")]
    private static partial void Warn_Behavior_host_list_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Topology read is optional.")]
    private static partial void Warn_Topology_read_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Exporting .intochatskill for '{skillId}' failed.")]
    private static partial void Warn_Observatory_pack_failed(ILogger logger, Exception exception, string skillId);
    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional Creator observatory read failed.")]
    private static partial void Debug_Observatory_read_optional(ILogger logger, Exception exception);
}
