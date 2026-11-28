using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.AgentApp;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Ino;

public sealed record SpecialistProfile(
    string AppId,
    string? Title,
    string? Description,
    string? Handle,
    string[] Starters);

public sealed record SpecialistAuthoringOutcome(
    bool Succeeded,
    string? ConversationId = null,
    string? Title = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record SquadCreateOutcome(
    bool Succeeded,
    string? ConversationId = null,
    string? Title = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record SquadTasksProjection(
    InoTaskSummary[] Tasks,
    InoEngineerRunSummary[] EngineerRuns,
    bool HasTasksService);

[Neuron("ino.specialists")]
internal sealed partial class InoSpecialistsSquads : Neuron, IInoSpecialistsSquads
{
    public const string DefaultKey = "ino/specialists";

    [Slot(Required = false)] private partial SlotCollection<IApp> Apps { get; }
    [Slot(Key = IInstalledApps.DefaultKey, Required = false)] private partial IInstalledApps? InstalledApps { get; }
    [Slot(Key = ITasks.DefaultKey, Required = false)] private partial ITasks? Tasks { get; }
    [Slot(Key = IEngineerRuns.DefaultKey, Required = false)] private partial IEngineerRuns? EngineerRuns { get; }
    [Slot] private partial SlotCollection<IConversation> Conversations { get; }

    private ILogger<InoSpecialistsSquads>? Logger { get; }

    public InoSpecialistsSquads() : this(null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public InoSpecialistsSquads(ILogger<InoSpecialistsSquads>? logger = null) => Logger = logger;

    public async Task<SpecialistAuthoringOutcome> CreateSpecialistAsync(InoCreateSpecialist request)
    {
        var existing = await ReadExistingSpecialistsAsync();
        var draft = new SpecialistDraft(
            Title: request.Title,
            Handle: request.Handle,
            Instructions: request.Instructions,
            Description: request.Description,
            AllowedContracts: request.AllowedContracts,
            ToolSources: request.ToolSources,
            MemoryScope: request.MemoryScope,
            Starters: request.Starters,
            Settings: request.Settings,
            Connections: request.Connections);
        var prepared = SpecialistAuthoring.PrepareCreate(draft, existing, brainId: Id.Brain.Value);
        return await CompleteAuthoringAsync(prepared, request.Settings, request.Connections);
    }

    public async Task<SpecialistAuthoringOutcome> ImportSkillAsync(InoImportSkill request)
    {
        var existing = await ReadExistingSpecialistsAsync();
        var prepared = SpecialistAuthoring.PrepareSkillImport(
            fileName: request.FileName,
            markdown: request.Content,
            existingSpecialists: existing,
            handleOverride: request.Handle,
            allowedContractsOverride: request.AllowedContracts,
            toolSourcesOverride: request.ToolSources,
            memoryScopeOverride: request.MemoryScope,
            includeTregSlot: false,
            brainId: Id.Brain.Value);
        return await CompleteAuthoringAsync(prepared, settings: null, connections: null);
    }

    public async Task<SpecialistProfile?> ReadSpecialistProfileAsync(string conversationId)
    {
        if (!AgentAppPolicy.TryAppIdOf(conversationId, out var appId) || Id.Brain.Value is not { Length: > 0 })
        {
            return null;
        }

        AppSnapshot? snapshot = null;
        await TryOptionalAsync("specialist-app-read", async () => snapshot = await Apps[AppNeuronIdOf(appId)].Read());
        if (snapshot?.Manifest is not { Agent: not null } manifest)
        {
            return new SpecialistProfile(appId, null, null, null, []);
        }

        return new SpecialistProfile(
            AppId: appId,
            Title: string.IsNullOrWhiteSpace(manifest.Title) ? appId : manifest.Title.Trim(),
            Description: manifest.Description,
            Handle: manifest.Agent.Handle,
            Starters: manifest.Agent.Starters ?? []);
    }

    public async Task EnsureSpecialistSeatedAsync(string conversationId, string? effectiveModel)
    {
        if (!AgentAppPolicy.TryAppIdOf(conversationId, out var specialistAppId) || Id.Brain.Value is not { Length: > 0 })
        {
            return;
        }

        AppSnapshot? snapshot = null;
        await TryOptionalAsync("specialist-app-read", async () => snapshot = await Apps[AppNeuronIdOf(specialistAppId)].Read());
        if (snapshot?.Manifest is not { Agent: not null } manifest)
        {
            return;
        }

        var definition = AgentAppPolicy.Definition(manifest, snapshot.Connections, specialistAppId, Id.Brain.Value);
        if (definition.Model is null && !string.IsNullOrWhiteSpace(effectiveModel))
        {
            definition = definition with { Model = new ModelSelection(effectiveModel.Trim()) };
        }

        var conversation = Conversations[InoModel.ConversationKeyOf(conversationId)];
        var agentId = AgentAppPolicy.AgentIdOf(specialistAppId);
        await TryOptionalAsync("specialist-conversation-configure", () =>
            conversation.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, manifest.Title, agentId));
        await TryOptionalAsync("specialist-conversation-seat", () =>
            conversation.Seat(agentId, definition));
    }

    public async Task<Dictionary<string, AppManifest?>> ReadAppManifestsAsync(string[] appNames)
    {
        var result = new Dictionary<string, AppManifest?>(StringComparer.Ordinal);
        if (appNames.Length == 0 || Id.Brain.Value is not { Length: > 0 })
        {
            return result;
        }

        foreach (var appName in appNames)
        {
            if (result.ContainsKey(appName)) { continue; }
            AppManifest? manifest = null;
            await TryOptionalAsync("app-manifest", async () => manifest = (await Apps[AppNeuronIdOf(appName)].Read()).Manifest);
            result[appName] = manifest;
        }

        return result;
    }

    public async Task<SquadCreateOutcome> CreateAndSeatSquadAsync(SquadCreationPlan plan, UserSettingsState settings, string? effectiveModel)
    {
        var seatedDefinitions = new List<(string AgentId, AgentDefinition Definition)>(plan.SeatedAgentIds.Length);
        var seenResolvedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? resolvedLeadId = null;

        foreach (var token in plan.SeatedAgentIds)
        {
            var resolved = await ResolveSquadAgentAsync(token, settings, effectiveModel);
            if (resolved is null)
            {
                return new SquadCreateOutcome(
                    Succeeded: false,
                    ErrorCode: "unknown_specialist",
                    ErrorMessage: $"Could not resolve seated specialist '{token}'. Create the specialist first or use '@ino'.");
            }

            if (seenResolvedIds.Add(resolved.Value.AgentId))
            {
                seatedDefinitions.Add(resolved.Value);
            }

            if (string.Equals(token, plan.LeadAgentId, StringComparison.OrdinalIgnoreCase))
            {
                resolvedLeadId = resolved.Value.AgentId;
            }
        }

        if (seatedDefinitions.Count < 2)
        {
            return new SquadCreateOutcome(
                Succeeded: false,
                ErrorCode: "invalid_squad",
                ErrorMessage: "A Squad Room requires at least 2 distinct seated agents (duplicate aliases resolved to the same agent).");
        }

        resolvedLeadId ??= seatedDefinitions[0].AgentId;
        var conversationId = "squad-" + Guid.NewGuid().ToString("N")[..12];
        var conversation = Conversations[InoModel.ConversationKeyOf(conversationId)];

        await conversation.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, plan.Title, resolvedLeadId);
        foreach (var (agentId, definition) in seatedDefinitions)
        {
            await conversation.Seat(agentId, definition);
        }

        return new SquadCreateOutcome(Succeeded: true, ConversationId: conversationId, Title: plan.Title);
    }

    public async Task<SquadTasksProjection> ReadTasksAndRunsAsync(string conversationId, bool isSquad, InoEngineerRunSummary[] fallbackRuns)
    {
        if (Tasks is not { } tasks)
        {
            return new SquadTasksProjection([], fallbackRuns, HasTasksService: false);
        }

        var records = await ReadOptionalAsync<TaskRecord[]>("tasks-list", [], () => tasks.List());
        var filtered = isSquad
            ? records.Where(r => string.IsNullOrWhiteSpace(r.ConversationId)
                || string.Equals(r.ConversationId, conversationId, StringComparison.Ordinal))
            : records;
        var projected = filtered
            .Where(static r => r.Status is TaskStatus.Queued or TaskStatus.InProgress or TaskStatus.NeedsYou or TaskStatus.Waiting or TaskStatus.Failed or TaskStatus.Completed)
            .OrderByDescending(static r => r.Status == TaskStatus.NeedsYou)
            .ThenByDescending(static r => r.UpdatedAt)
            .Take(16)
            .Select(static r =>
            {
                var artifact = r.Artifacts.LastOrDefault();
                var statusSlug = r.Status switch
                {
                    TaskStatus.NeedsYou => "needs-you",
                    TaskStatus.InProgress => "in-progress",
                    TaskStatus.Waiting => "waiting",
                    TaskStatus.Completed => "completed",
                    TaskStatus.Failed => "failed",
                    _ => "queued",
                };
                return new InoTaskSummary(
                    TaskId: r.TaskId,
                    Title: r.Title,
                    Status: statusSlug,
                    Summary: r.Summary,
                    FlowId: r.FlowId,
                    ArtifactUri: artifact?.Uri,
                    ArtifactLabel: artifact?.Label,
                    AskQuestion: r.PendingAsk?.Question,
                    AskOptions: r.PendingAsk?.Options ?? [],
                    AskRecommendedIndex: r.PendingAsk?.RecommendedIndex,
                    ConfirmationPlanId: r.ConfirmationPlanId);
            })
            .ToArray();

        var engineerRuns = await ReadSquadEngineerRunsAsync(projected, fallbackRuns);
        return new SquadTasksProjection(projected, engineerRuns, HasTasksService: true);
    }

    public async Task<string?> CreateSquadTaskAsync(string conversationId, string title, string description, string tag)
    {
        if (Tasks is not { } tasks) { return null; }
        var created = await tasks.Create(title: title, description: description, tag: tag, conversationId: conversationId);
        return created.TaskId;
    }

    public Task TransitionTaskAsync(string taskId, TaskStatus status)
        => Tasks is { } tasks
            ? TryOptionalAsync("squad-kanban-transition", () => tasks.Transition(taskId, status))
            : Task.CompletedTask;

    public async Task ToggleTaskCheckAsync(string taskId, bool isOn)
    {
        if (Tasks is not { } tasks) { return; }
        var existing = await ReadOptionalAsync<TaskRecord?>("squad-check-read", null, () => tasks.Read(taskId));
        if (existing is null) { return; }
        TaskStatus? desired = isOn
            ? (existing.Status != TaskStatus.Completed ? TaskStatus.Completed : null)
            : (existing.Status == TaskStatus.Completed ? TaskStatus.InProgress : null);
        if (desired is { } nextStatus)
        {
            await TryOptionalAsync("squad-check-transition", () => tasks.Transition(taskId, nextStatus));
        }
    }

    public async Task<bool> AnswerTaskAskAsync(string taskId, string option)
    {
        if (Tasks is not { } tasks) { return false; }
        await tasks.AnswerAsk(taskId, option);
        return true;
    }

    private async Task<SpecialistAuthoringOutcome> CompleteAuthoringAsync(
        SpecialistAuthoringResult prepared,
        Dictionary<string, string>? settings,
        Dictionary<string, string>? connections)
    {
        if (!prepared.Succeeded || string.IsNullOrWhiteSpace(prepared.AppId) || prepared.Manifest is null)
        {
            return new SpecialistAuthoringOutcome(
                Succeeded: false,
                ErrorCode: "invalid_specialist",
                ErrorMessage: prepared.Error ?? "Could not validate specialist configuration.");
        }

        try
        {
            await SpecialistAuthoring.CreateAndConfigureAsync(
                prepared.AppId,
                prepared.Manifest,
                appId => Apps[AppNeuronIdOf(appId)],
                settings,
                connections);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, "specialist-create"); }
            return new SpecialistAuthoringOutcome(
                Succeeded: false,
                ErrorCode: "specialist_create_failed",
                ErrorMessage: error.Message);
        }

        return new SpecialistAuthoringOutcome(
            Succeeded: true,
            ConversationId: AgentAppPolicy.ConversationOf(prepared.AppId).Value,
            Title: prepared.Title);
    }

    private async Task<List<(string AppId, string? Handle)>> ReadExistingSpecialistsAsync()
    {
        var result = new List<(string AppId, string? Handle)>();
        if (InstalledApps is null || Id.Brain.Value is not { Length: > 0 }) { return result; }
        var tiles = await ReadOptionalAsync<AppTile[]>("installed-apps", [], InstalledApps.List);
        foreach (var tile in tiles)
        {
            if (!string.Equals(tile.Kind, "agent", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(tile.Id)) { continue; }
            AppSnapshot? snapshot = null;
            await TryOptionalAsync("specialist-read", async () => snapshot = await Apps[AppNeuronIdOf(tile.Id)].Read());
            if (snapshot?.Manifest?.Agent is { } agent) { result.Add((tile.Id, agent.Handle)); }
        }
        return result;
    }

    private async Task<(string AgentId, AgentDefinition Definition)?> ResolveSquadAgentAsync(
        string token, UserSettingsState settings, string? effectiveModel)
    {
        if (string.Equals(token, InoSquads.DefaultLeadAgentId, StringComparison.OrdinalIgnoreCase))
        {
            var effectiveSettings = string.IsNullOrWhiteSpace(effectiveModel) ? settings : settings with { DefaultModel = effectiveModel.Trim() };
            return (InoSquads.DefaultLeadAgentId, InoAgentDefinition.For(effectiveSettings) with { Handle = "@ino" });
        }

        var candidateAppId = token.StartsWith(AgentAppPolicy.ConversationPrefix, StringComparison.OrdinalIgnoreCase)
            ? token[AgentAppPolicy.ConversationPrefix.Length..]
            : token;
        AppSnapshot? matchedSnapshot = null;
        string? matchedAppId = null;

        if (Id.Brain.Value is { Length: > 0 })
        {
            await TryOptionalAsync("squad-specialist-read", async () => matchedSnapshot = await Apps[AppNeuronIdOf(candidateAppId)].Read());
            if (matchedSnapshot?.Manifest?.Agent is not null) { matchedAppId = candidateAppId; }
            else { matchedSnapshot = null; }
        }

        if (matchedSnapshot is null && InstalledApps is not null && Id.Brain.Value is { Length: > 0 })
        {
            var tiles = await ReadOptionalAsync<AppTile[]>("installed-apps", [], InstalledApps.List);
            foreach (var tile in tiles)
            {
                if (!string.Equals(tile.Kind, "agent", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(tile.Id)) { continue; }
                AppSnapshot? appSnap = null;
                await TryOptionalAsync("squad-specialist-scan", async () => appSnap = await Apps[AppNeuronIdOf(tile.Id)].Read());
                if (appSnap?.Manifest?.Agent is { } agent
                    && (string.Equals(tile.Id, candidateAppId, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrWhiteSpace(agent.Handle) && string.Equals(agent.Handle.TrimStart('@'), candidateAppId, StringComparison.OrdinalIgnoreCase))))
                {
                    matchedSnapshot = appSnap;
                    matchedAppId = tile.Id;
                    break;
                }
            }
        }

        if (matchedSnapshot?.Manifest is not { Agent: not null } manifest || string.IsNullOrWhiteSpace(matchedAppId))
        {
            return null;
        }

        var definition = AgentAppPolicy.Definition(manifest, matchedSnapshot.Connections, matchedAppId, Id.Brain.Value);
        if (definition.Model is null && !string.IsNullOrWhiteSpace(effectiveModel))
        {
            definition = definition with { Model = new ModelSelection(effectiveModel.Trim()) };
        }
        return (AgentAppPolicy.AgentIdOf(matchedAppId), definition);
    }

    private async Task<InoEngineerRunSummary[]> ReadSquadEngineerRunsAsync(InoTaskSummary[] tasks, InoEngineerRunSummary[] fallback)
    {
        if (EngineerRuns is not { } engineerRuns) { return fallback; }
        var flowIds = tasks.Where(static t => !string.IsNullOrWhiteSpace(t.FlowId)).Select(static t => t.FlowId!.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        var results = new List<InoEngineerRunSummary>(Math.Max(1, flowIds.Length));
        if (flowIds.Length == 0)
        {
            var latest = await ReadOptionalAsync<EngineerRunSummary?>("engineer-run-inspect", null, async () => await engineerRuns.InspectEngineerRun(null));
            if (latest is { Ok: true, FlowId.Length: > 0 }) { results.Add(InoSquads.FromEngineerRun(latest)); }
            return [.. results];
        }
        foreach (var flowId in flowIds)
        {
            var summary = await ReadOptionalAsync<EngineerRunSummary?>("engineer-run-inspect", null, async () => await engineerRuns.InspectEngineerRun(flowId));
            if (summary is { Ok: true, FlowId.Length: > 0 }) { results.Add(InoSquads.FromEngineerRun(summary)); }
        }
        return [.. results];
    }

    private NeuronId AppNeuronIdOf(string appId)
    {
        var fullKey = IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, appId).Key;
        return new NeuronId(Id.Brain, AppGrainType.Name, fullKey[(Id.Brain.Value.Length + 1)..]);
    }

    private async Task TryOptionalAsync(string target, Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
        }
    }

    private async Task<T> ReadOptionalAsync<T>(string target, T fallback, Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
            return fallback;
        }
    }
}
