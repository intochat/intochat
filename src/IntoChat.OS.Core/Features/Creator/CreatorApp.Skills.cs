using System.Globalization;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;

namespace IntoChat.OS.Apps.Creator;


public sealed partial class CreatorApp
{
    [DigitalBrain.Neurons.On]
    public async Task SelectBehavior(CreatorSelectBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.SelectBehaviorAsync(SkillsContext(), State, request));
    }

    [DigitalBrain.Neurons.On]
    public async Task NewBehavior(CreatorNewBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.NewBehaviorAsync(SkillsContext(), State, request));
    }

    [DigitalBrain.Neurons.On]
    public async Task EditBehaviorFeature(CreatorEditBehaviorFeature request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await CreatorSkillsDomain.EditBehaviorFeatureAsync(SkillsContext(), State, request) is { } next)
        {
            await Show(next);
        }
    }

    [DigitalBrain.Neurons.On]
    public async Task EditBehaviorScript(CreatorEditBehaviorScript request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await CreatorSkillsDomain.EditBehaviorScriptAsync(SkillsContext(), State, request) is { } next)
        {
            await Show(next);
        }
    }

    [DigitalBrain.Neurons.On]
    public Task ToggleScriptEditor(CreatorToggleScriptEditor request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { ShowScriptEditor = request.Show ?? !State.ShowScriptEditor });
    }

    [DigitalBrain.Neurons.On]
    public Task SelectSkillTab(CreatorSelectSkillTab request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State.SetSkillTab(request.Tab));
    }

    [DigitalBrain.Neurons.On]
    public async Task OnSkillEvolved(IntoChat.OS.Modules.Behaviors.SkillEvolved evolved)
    {
        ArgumentNullException.ThrowIfNull(evolved);
        await Show(await CreatorSkillsDomain.RefreshBehaviorsAsync(SkillsContext(), State));
    }

    [DigitalBrain.Neurons.On]
    public async Task ExecuteBehaviorScenarios(CreatorRunScenarios request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.ExecuteBehaviorScenariosAsync(SkillsContext(), State, request));
    }

    [DigitalBrain.Neurons.On]
    public async Task ApproveSkill(CreatorApproveSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.ApproveSkillAsync(SkillsContext(), State, request));
    }

    [DigitalBrain.Neurons.On]
    public async Task HotMountBehavior(CreatorHotMountBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.HotMountBehaviorAsync(SkillsContext(), State, request));
    }

    [DigitalBrain.Neurons.On]
    public async Task UnmountBehavior(CreatorUnmountBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await CreatorSkillsDomain.UnmountBehaviorAsync(SkillsContext(), State, request) is { } next)
        {
            await Show(next);
        }
    }

    [DigitalBrain.Neurons.On]
    public async Task OpenShareExperienceSheet(CreatorOpenShareExperienceSheet request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.OpenShareExperienceSheetAsync(SkillsContext(), State, request));
    }

    [DigitalBrain.Neurons.On]
    public Task ShareSheetStep(CreatorShareSheetStep request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(CreatorSkillsDomain.ShareSheetStep(State, request));
    }

    [DigitalBrain.Neurons.On]
    public async Task EditShareField(CreatorEditShareField request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (CreatorSkillsDomain.EditShareField(State, request) is { } next)
        {
            await Show(next);
        }
    }

    [DigitalBrain.Neurons.On]
    public async Task PublishExperienceBundle(CreatorPublishExperienceBundle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreatorSkillsDomain.PublishExperienceBundleAsync(SkillsContext(), State, request));
    }

    [DigitalBrain.Neurons.On]
    public Task SearchSkills(CreatorSearchSkills request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(CreatorSkillsDomain.SearchSkills(State, request));
    }

    private async Task RefreshAsync()
    {
        var nextApprovals = State.ProjectedApprovals;
        if (Approvals is { } approvals)
        {
            try { nextApprovals = [.. await approvals.Pending()]; }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Approvals_are_optional(_logger, error);
            }
        }

        var nextSynapses = State.ProjectedSynapses;
        var nextDeployedUnits = State.ProjectedDeployedUnits;
        if (BehaviorHost is { } behaviorHost)
        {
            try
            {
                var mounted = await behaviorHost.ListMounted();
                nextSynapses =
                [
                    .. mounted.Select(m => new CreatorSynapseDefinition(
                        $"reaction:{m.ScriptId}",
                        CreatorSynapseForm.Reaction,
                        m.ScriptId,
                        m.SubscribedSignals.Length > 0 ? $"Signals: {string.Join(", ", m.SubscribedSignals)}" : "Mounted C# behavior",
                        (int)m.ProcessedCount,
                        m.LastError is { Length: > 0 } ? "Failed" : "Succeeded")),
                ];
                nextDeployedUnits =
                [
                    .. mounted.Select(m => new DeployedSource(
                        m.ScriptId,
                        m.Sha256,
                        [m.ScriptId],
                        m.Status == BehaviorMountStatus.Faulted ? DeployStatus.Failed : DeployStatus.Deployed,
                        m.LastError,
                        m.MountedAt ?? NowUtc())),
                ];
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Behavior_host_list_is_optional(_logger, error);
            }
        }

        var nextTopology = State.ProjectedTopology;
        if (DebuggerReads is { } reads)
        {
            try { nextTopology = await reads.Topology(); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Topology_read_is_optional(_logger, error);
            }
        }

        var projected = State with
        {
            ProjectedApprovals = nextApprovals,
            ProjectedSynapses = nextSynapses,
            ProjectedDeployedUnits = nextDeployedUnits,
            ProjectedTopology = nextTopology,
        };

        await Show(await CreatorSkillsDomain.RefreshBehaviorsAsync(SkillsContext(), projected));
    }

    // Reads the selection into the stored inspection. A selection without a trace of its own keeps the last timeline.
    private async Task InspectAsync()
    {
        var inspection = await CreatorInspectionDomain.InspectSelectionAsync(InspectionContext(State), State.ActiveTimelineHops);
        await Show(State with { Inspection = inspection, ReplayStepCount = ReplayScript.Steps(inspection.Hops).Length });
    }

    public static string? UnitAlias(string id) => CreatorInspectionDomain.UnitAlias(id);

    private string? SelectedAlias() => State.Selected is { Kind: Selection.Node } node ? UnitAlias(node.Id) : null;

    private IApprovals? Approvals => OptionalService<IApprovals>(ApprovalsKey);
    private IDebuggerReads? DebuggerReads => OptionalService<IDebuggerReads>(IDebuggerReads.DefaultKey);
    private ITraceReader? TraceReader => OptionalService<ITraceReader>(ITraceReader.DefaultKey);
    private IntoChat.OS.Modules.AI.Agents.Context.IUiIntrospector? UiIntrospector
        => OptionalService<IntoChat.OS.Modules.AI.Agents.Context.IUiIntrospector>(IntoChat.OS.Modules.AI.Agents.Context.IUiIntrospector.DefaultKey);
    private IntoChat.OS.Modules.Apps.Social.IPosts? Posts => OptionalSingleton<IntoChat.OS.Modules.Apps.Social.IPosts>();
    private IMarketplace? Marketplace
        => _grains?.GetGrain<IMarketplace>(IMarketplace.Key)
           ?? OptionalNeuron<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));
    private IExperienceStore? ExperienceStore => OptionalService<IExperienceStore>(IExperienceStore.DefaultKey);
    private IConfirmationInbox? ConfirmationInbox => OptionalService<IConfirmationInbox>(IConfirmations.ConfirmationsNeuronKey);
    private IBehaviorHost? BehaviorHost => OptionalSingleton<IBehaviorHost>();
    private IntoChat.OS.Modules.Behaviors.ISkill? Skill(string skillId) => OptionalService<IntoChat.OS.Modules.Behaviors.ISkill>(skillId);
    private IConfirmationRequests? ConfirmationRequests => OptionalService<IConfirmationRequests>(IConfirmations.ConfirmationsNeuronKey);

    private T? OptionalService<T>(string key) where T : class
    {
        try
        {
            return Brain.Get<T>(key);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (DigitalBrain.Invocation.BindingException)
        {
            return null;
        }
    }

    private T? OptionalNeuron<T>(NeuronId id) where T : class
    {
        try
        {
            return Context.ClassOf(id.Type) is null ? null : Brain.Get<T>(id);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (DigitalBrain.Invocation.BindingException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private T? OptionalSingleton<T>() where T : class
    {
        try
        {
            return Brain.Get<T>();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (DigitalBrain.Invocation.BindingException)
        {
            return null;
        }
    }

    private CreatorSkillsDomain.Context SkillsContext() => new(
        BehaviorHost,
        Skill,
        ConfirmationRequests,
        Marketplace,
        ExperienceStore,
        Posts,
        IsNonPersonCaller,
        TryCallerAccount,
        TryBrainIdValue,
        NowUtc,
        _logger,
        _roslynBridge);

    private CreatorInspectionDomain.Context InspectionContext(CreatorWorkspaceState state) => new(
        DebuggerReads,
        TraceReader,
        UiIntrospector,
        BehaviorHost,
        OptionalService<IApp>,
        () => Id.Brain,
        TryBrainIdValue,
        state.ProjectedTopology,
        state.ProjectedSynapses,
        state.ProjectedDeployedUnits,
        state,
        _logger);

    private DateTimeOffset NowUtc() => CurrentUtcNow(_time);

    private string TryBrainIdValue()
        => ResolveBrainId(error => _logger.LogDebug(error, "Creator brain id is unavailable outside neuron activation."))?.Value
            ?? string.Empty;

    private bool IsNonPersonCaller()
    {
        try
        {
            return Context.Caller is { } caller && caller.Actor is not (DigitalBrain.Access.Actor.Person or DigitalBrain.Access.Actor.Kernel);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private string? TryCallerAccount()
    {
        try { return Context.Caller?.For?.Account; }
        catch (InvalidOperationException) { return null; }
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [LoggerMessage(Level = LogLevel.Warning, Message = "message")]
    private static partial void Warn_message(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Approvals are optional.")]
    private static partial void Warn_Approvals_are_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Behavior host list is optional.")]
    private static partial void Warn_Behavior_host_list_is_optional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Topology read is optional.")]
    private static partial void Warn_Topology_read_is_optional(ILogger logger, Exception exception);
}
