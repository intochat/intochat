using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Agents.Context;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Work;
using Microsoft.Agents.AI;

namespace IntoChat.Software.Assistant.Internal.Context;

/// <summary>
/// Plane-B MAF <see cref="AIContextProvider"/> that reads live owning grains in &lt; 2 ms:
/// <see cref="IAgentDirectory"/> (identity &amp; specialist definition), <see cref="IUserSettings"/>
/// (owner display name &amp; locale), <see cref="IAgentContext"/> (security posture &amp; UI focus),
/// and a compact live pulse (active model route, active downloads, active background runs).
/// </summary>
internal sealed class LiveBrainContextProvider(
    INeuronProxies? neuronProxies,
    BrainId brain,
    string? requestedAgentHandle,
    ProviderRouterSnapshotDto? routerSnapshot = null) : AIContextProvider
{
    public const string StateKey = "intochat.context.live-brain";

    private static readonly string[] s_stateKeys = [StateKey];

    private AIContext? _cached;
    private AgentDefinition? _resolvedDefinition;

    public override IReadOnlyList<string> StateKeys => s_stateKeys;

    public AgentDefinition ResolvedDefinition => _resolvedDefinition ?? new AgentDefinition { Handle = IAgentDirectory.PrimaryAgentHandle, DisplayName = "Ino" };

    public string ResolvedAssistantName =>
        string.IsNullOrWhiteSpace(ResolvedDefinition.DisplayName)
        || string.Equals(ResolvedDefinition.DisplayName.Trim(), ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase)
            ? "Ino"
            : ResolvedDefinition.DisplayName.Trim();

    public bool IsStoppedByOwner { get; private set; }

    public async Task<AgentDefinition> ResolveDefinitionAsync(CancellationToken ct = default)
    {
        if (_resolvedDefinition is not null)
        {
            return _resolvedDefinition;
        }

        var fallback = new AgentDefinition
        {
            Handle = IAgentDirectory.PrimaryAgentHandle,
            DisplayName = "Ino",
            Tone = "warm, clear, and concise",
        };

        if (neuronProxies is null)
        {
            return _resolvedDefinition = fallback;
        }

        try
        {
            var dir = neuronProxies.Get<IAgentDirectory>(new NeuronId(brain, IAgentDirectory.TypeName, IAgentDirectory.DefaultKey));
            var handle = string.IsNullOrWhiteSpace(requestedAgentHandle)
                || string.Equals(requestedAgentHandle.Trim(), ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase)
                ? IAgentDirectory.PrimaryAgentHandle
                : requestedAgentHandle.Trim();
            var def = await dir.GetAsync(handle, ct) ?? await dir.GetPrimaryAsync(ct);
            if (def is not null && !string.IsNullOrWhiteSpace(def.DisplayName))
            {
                return _resolvedDefinition = def;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        return _resolvedDefinition = fallback;
    }

    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (_cached is not null)
        {
            return _cached;
        }

        var def = await ResolveDefinitionAsync(cancellationToken);
        string? userName = null;
        string? language = null;
        string? uiFocus = null;
        var activeTransfers = 0;
        var activeRuns = 0;

        if (neuronProxies is not null)
        {
            async Task<(string? UserName, string? Language)> ReadSettingsAsync()
            {
                try
                {
                    var snapshot = await neuronProxies.Get<IUserSettings>(new NeuronId(brain, "os.settings", IUserSettings.DefaultKey)).Read();
                    var u = !string.IsNullOrWhiteSpace(snapshot.DisplayName)
                        && !string.Equals(snapshot.DisplayName, "User", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(snapshot.DisplayName, "Owner", StringComparison.OrdinalIgnoreCase)
                        ? snapshot.DisplayName.Trim()
                        : null;
                    var l = !string.IsNullOrWhiteSpace(snapshot.Language) ? snapshot.Language.Trim() : null;
                    return (u, l);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; return (null, null); }
            }

            async Task<bool> ReadStoppedAsync()
            {
                try
                {
                    var snap = await neuronProxies.Get<IAgentContext>(new NeuronId(brain, "agent-context", SecurityPosture.Key)).Read();
                    return snap.Entries.Any(SecurityPosture.IsOwnerStop);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; return false; }
            }

            async Task<string?> ReadFocusAsync()
            {
                try
                {
                    var snap = await neuronProxies.Get<IAgentContext>(new NeuronId(brain, "agent-context", "context/ui.focus")).Read();
                    var latest = snap.Entries.LastOrDefault(static e => !string.IsNullOrWhiteSpace(e.Text));
                    return latest?.Text.Trim();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; return null; }
            }

            async Task<int> ReadTransfersAsync()
            {
                try
                {
                    var transfers = await neuronProxies.Get<IModelProvisioner>(new NeuronId(brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey)).ListTransfersAsync(cancellationToken);
                    return transfers.Count(static t => t.Phase is TransferPhase.Queued or TransferPhase.Downloading or TransferPhase.Verifying);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; return 0; }
            }

            async Task<int> ReadRunsAsync()
            {
                try
                {
                    var runs = await neuronProxies.Get<IOrchestrator>(new NeuronId(brain, "ai.orchestrator", "index")).Active(cancellationToken);
                    return runs.Length;
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; return 0; }
            }

            var settingsTask = ReadSettingsAsync();
            var stoppedTask = ReadStoppedAsync();
            var focusTask = ReadFocusAsync();
            var transfersTask = ReadTransfersAsync();
            var runsTask = ReadRunsAsync();
            await Task.WhenAll(settingsTask, stoppedTask, focusTask, transfersTask, runsTask);

            (userName, language) = settingsTask.Result;
            IsStoppedByOwner = stoppedTask.Result;
            uiFocus = focusTask.Result;
            activeTransfers = transfersTask.Result;
            activeRuns = runsTask.Result;
        }

        var name = ResolvedAssistantName;
        var ownerClause = userName is not null ? $"{userName}'s" : "the user's";
        var tone = string.IsNullOrWhiteSpace(def.Tone) ? "warm, clear, and concise" : def.Tone.Trim();
        var languageClause = language is not null ? $" Respond in {language} unless the user writes in another language." : string.Empty;

        var lines = new List<string>
        {
            $"You are {name}, {ownerClause} personal AI assistant in IntoChat.",
            $"Be {tone}.{languageClause}",
            "Answer greetings, identity questions, and general knowledge directly in 1 to 2 sentences without calling any tools.",
            "Speak naturally in plain language about IntoChat and its apps; never expose internal identifiers, schemas, or raw tool names.",
        };

        if (!string.IsNullOrWhiteSpace(def.Instructions))
        {
            lines.Add(def.Instructions.Trim());
        }

        var pulse = new List<string>();
        if (!string.IsNullOrWhiteSpace(routerSnapshot?.ActiveRouteSummary))
        {
            pulse.Add($"Active model: {routerSnapshot.ActiveRouteSummary}");
        }

        if (activeTransfers > 0)
        {
            pulse.Add($"Active model downloads: {activeTransfers}");
        }

        if (activeRuns > 0)
        {
            pulse.Add($"Active background workflows: {activeRuns}");
        }

        if (!string.IsNullOrWhiteSpace(uiFocus))
        {
            pulse.Add($"Focused view: {uiFocus}");
        }

        if (pulse.Count > 0)
        {
            lines.Add($"Live status: {string.Join(" | ", pulse)}.");
        }

        return _cached = new AIContext { Instructions = string.Join("\n", lines) };
    }
}
