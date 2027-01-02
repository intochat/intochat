using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Agents.Context;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Work;
using Microsoft.Agents.AI;

namespace IntoChat.Software.Assistant.Internal.Context;

/// <summary>
/// Stateless, reusable Plane-B MAF <see cref="AIContextProvider"/> that reads live owning grains in &lt; 2 ms:
/// <see cref="IAgentDirectory"/>, <see cref="IUserSettings"/>, <see cref="IAgentContext"/>, and live pulse.
/// Per-session routing metadata is stored in <see cref="AgentSession.StateBag"/> (zero mutable instance fields).
/// </summary>
internal sealed class LiveBrainContextProvider(INeuronProxies? neuronProxies) : AIContextProvider
{
    public const string StateKey = "intochat.context.live-brain";
    public const string BrainKey = "intochat.context.live-brain.brain";
    public const string HandleKey = "intochat.context.live-brain.handle";
    public const string RouteSummaryKey = "intochat.context.live-brain.route";
    public const string ModesSummaryKey = "intochat.context.live-brain.modes";

    private static readonly string[] s_stateKeys = [StateKey, BrainKey, HandleKey, RouteSummaryKey, ModesSummaryKey];

    public override IReadOnlyList<string> StateKeys => s_stateKeys;

    public static void BindTurnContext(
        AgentSession session,
        BrainId brain,
        string? requestedAgentHandle,
        string? activeRouteSummary,
        string? availableModesSummary = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.StateBag.SetValue(BrainKey, brain.Value, AgentAbstractionsJsonUtilities.DefaultOptions);
        session.StateBag.SetValue(HandleKey, requestedAgentHandle ?? string.Empty, AgentAbstractionsJsonUtilities.DefaultOptions);
        session.StateBag.SetValue(RouteSummaryKey, activeRouteSummary ?? string.Empty, AgentAbstractionsJsonUtilities.DefaultOptions);
        session.StateBag.SetValue(ModesSummaryKey, availableModesSummary ?? string.Empty, AgentAbstractionsJsonUtilities.DefaultOptions);
    }

    public static string NormalizeAssistantName(AgentDefinition def)
        => string.IsNullOrWhiteSpace(def.DisplayName)
           || string.Equals(def.DisplayName.Trim(), ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase)
            ? "Ino"
            : def.DisplayName.Trim();

    public async Task<AgentDefinition> ResolveDefinitionAsync(
        BrainId brain,
        string? requestedAgentHandle,
        CancellationToken ct = default)
    {
        var fallback = new AgentDefinition
        {
            Handle = IAgentDirectory.PrimaryAgentHandle,
            DisplayName = "Ino",
            Tone = "warm, clear, and concise",
        };

        if (neuronProxies is null)
        {
            return fallback;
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
                return def;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        return fallback;
    }

    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        var session = context.Session;
        if (session is null
            || !session.StateBag.TryGetValue<string>(BrainKey, out var brainValue, AgentAbstractionsJsonUtilities.DefaultOptions)
            || string.IsNullOrWhiteSpace(brainValue))
        {
            return new AIContext();
        }

        var brain = new BrainId(brainValue);
        _ = session.StateBag.TryGetValue<string>(HandleKey, out var requestedAgentHandle, AgentAbstractionsJsonUtilities.DefaultOptions);
        _ = session.StateBag.TryGetValue<string>(RouteSummaryKey, out var activeRouteSummary, AgentAbstractionsJsonUtilities.DefaultOptions);
        _ = session.StateBag.TryGetValue<string>(ModesSummaryKey, out var availableModesSummary, AgentAbstractionsJsonUtilities.DefaultOptions);

        var def = await ResolveDefinitionAsync(brain, requestedAgentHandle, cancellationToken);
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
            var focusTask = ReadFocusAsync();
            var transfersTask = ReadTransfersAsync();
            var runsTask = ReadRunsAsync();
            await Task.WhenAll(settingsTask, focusTask, transfersTask, runsTask);

            (userName, language) = settingsTask.Result;
            uiFocus = focusTask.Result;
            activeTransfers = transfersTask.Result;
            activeRuns = runsTask.Result;
        }

        var name = NormalizeAssistantName(def);
        var ownerClause = userName is not null ? $"{userName}'s" : "the user's";
        var tone = string.IsNullOrWhiteSpace(def.Tone) ? "warm, clear, and concise" : def.Tone.Trim();
        var languageClause = language is not null ? $" Respond in {language} unless the user writes in another language." : string.Empty;

        var lines = new List<string>
        {
            $"You are {name}, {ownerClause} personal AI assistant in IntoChat.",
            $"Be {tone}.{languageClause}",
            "Answer greetings, identity questions, and general knowledge directly in 1 to 2 sentences without calling any tools.",
            "Speak naturally in plain language about IntoChat and its apps; never expose internal identifiers, schemas, or raw tool names.",
            "Never simulate or roleplay tool execution (never write bracketed placeholders like '[Generating...]' or claim you generated an image or modified a file unless a tool actually returned success in this turn). For images or logos, invoke the image generation tool directly; for live voice calls, guide the user to Call Ino.",
        };

        if (!string.IsNullOrWhiteSpace(def.Instructions))
        {
            lines.Add(def.Instructions.Trim());
        }

        var pulse = new List<string>();
        if (!string.IsNullOrWhiteSpace(activeRouteSummary))
        {
            pulse.Add($"Active model: {activeRouteSummary}");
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

        if (!string.IsNullOrWhiteSpace(availableModesSummary))
        {
            lines.Add($"Available IntoChat modes & models right now: {availableModesSummary}");
        }

        return new AIContext { Instructions = string.Join("\n", lines) };
    }
}
