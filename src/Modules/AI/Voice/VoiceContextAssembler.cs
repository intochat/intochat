using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// Single authority for assembling voice &amp; call instructions, owner memory/rules, language policy, and direct
/// <see cref="AgentTools"/> (<see cref="NeuronSurface"/>) so native Speech-to-Speech sessions
/// share the same brain context and contract tools as <see cref="AgentTurnEngineNeuron"/>.
/// </summary>
internal static class VoiceContextAssembler
{
    private static readonly Type[] VoiceDirectContracts =
    [
        typeof(IBrainMemory),
        typeof(IPersonalMemory),
        typeof(ITasks),
        typeof(IBehaviorAuthoring),
    ];

    public static async Task<string> BuildInstructionsAsync(
        INeuronProxies neurons,
        BrainId hostBrain,
        IConversation conversation,
        string agentDisplayName,
        bool isSoloOwnerCall,
        ILogger logger,
        CancellationToken ct,
        VoiceLocalePolicy? localeOverride = null)
    {
        var locale = localeOverride ?? await VoiceLocalePolicy.ResolveForBrainAsync(neurons, hostBrain, logger, ct).ConfigureAwait(false);
        var sb = new StringBuilder(TalkEndpoint.DefaultPersona);
        sb.AppendLine().AppendLine(locale.BuildSystemDirective());
        if (isSoloOwnerCall)
        {
            sb.Append($"When greeted at call start, welcome the user briefly in {locale.DisplayLanguage} in one natural sentence.");
        }
        else
        {
            sb.Append($"Multiple people may be in this call. Only speak when addressed by name ('{agentDisplayName}') or via Push-to-Ask, and never disclose private personal memories unless explicitly in a solo owner session.");
        }

        try
        {
            var view = await conversation.Read().WaitAsync(ct).ConfigureAwait(false);
            var recent = view.Entries.OfType<Said>().TakeLast(16).ToArray();
            if (recent.Length > 0)
            {
                sb.AppendLine().AppendLine().AppendLine("Recent conversation context:");
                foreach (var entry in recent)
                {
                    sb.Append(entry.By is IntoChat.OS.Modules.Flutter.Conversations.Participant.Human ? "User" : "Assistant")
                        .Append(": ")
                        .AppendLine(entry.Text);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not read recent conversation history for voice session instructions.");
        }

        if (!isSoloOwnerCall)
        {
            return sb.ToString();
        }

        try
        {
            var unified = await neurons
                .Get<IBrainMemory>(new NeuronId(hostBrain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey))
                .AssembleTurnPack("today recent calls conversations rules preferences", activeScope: "owner", limit: 6, ct)
                .WaitAsync(ct)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(unified.FormattedInstructionsBlock))
            {
                sb.AppendLine().AppendLine().Append(unified.FormattedInstructionsBlock);
                return sb.ToString();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Unified IBrainMemory preload skipped for voice session instructions; falling back.");
        }

        try
        {
            var pack = await neurons
                .Get<IMemory>(new NeuronId(hostBrain, "ai.memory", IMemory.DefaultKey))
                .RecallPack("voice call rules preferences", activeScope: "owner", limit: 8)
                .WaitAsync(ct)
                .ConfigureAwait(false);
            if (pack.OwnerRules.Length > 0)
            {
                sb.AppendLine().AppendLine("Owner standing rules:");
                foreach (var rule in pack.OwnerRules.Take(8))
                {
                    if (!string.IsNullOrWhiteSpace(rule.Body))
                    {
                        sb.Append("- ").AppendLine(rule.Body.Trim());
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Owner rules recall skipped for voice session instructions.");
        }

        try
        {
            var personal = await neurons
                .Get<IPersonalMemory>(new NeuronId(hostBrain, "ai.personal-memory", IPersonalMemory.DefaultKey))
                .BuildTurnContext("today recent calls conversations preferences", limit: 6, ct)
                .WaitAsync(ct)
                .ConfigureAwait(false);
            if (personal.LearnedPreferences.Length > 0)
            {
                sb.AppendLine().AppendLine("Learned owner profile & preferences:");
                foreach (var pref in personal.LearnedPreferences.Take(8))
                {
                    sb.Append("- ").AppendLine(pref);
                }
            }

            if (personal.EpisodicHits.Length > 0)
            {
                sb.AppendLine().AppendLine("Relevant personal memory (conversations, calls, meetings):");
                foreach (var hit in personal.EpisodicHits.Take(5))
                {
                    var datePrefix = hit.OccurredAt is { } dt ? $"[{dt:yyyy-MM-dd}] " : string.Empty;
                    sb.Append("- ").Append(datePrefix).Append(hit.Title).Append(": ").AppendLine(hit.Snippet);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Personal memory context skipped for voice session instructions.");
        }

        return sb.ToString();
    }

    public static async Task<IReadOnlyList<AITool>> BuildVoiceToolsAsync(
        INeuronProxies neurons,
        BrainId hostBrain,
        string conversationKey,
        NeuronSurface? surface = null,
        EdgeAuthority? edge = null,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        var tools = new List<AITool>(TalkToolDispatcher.CreateCuratedVoiceTools(neurons, hostBrain));
        if (surface is not { CanObserve: true })
        {
            return tools;
        }

        try
        {
            var contractNames = VoiceDirectContracts.Select(t => surface.CurrentName(t.FullName!)).Distinct(StringComparer.Ordinal).ToArray();
            var hosted = (await surface.Contracts(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
            var available = contractNames.Where(hosted.Contains).ToArray();
            if (available.Length == 0)
            {
                return tools;
            }

            var restricted = await surface.Restrict(available, ct).ConfigureAwait(false);
            var types = available.Select(surface.FindContract).ToArray();
            var existingNames = tools.OfType<AIFunctionDeclaration>().Select(static t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var contractTool in AgentTools.For(edge, restricted, types, conversationKey))
            {
                if (existingNames.Add(contractTool.Name))
                {
                    tools.Add(contractTool);
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger?.LogDebug(ex, "Surface contract voice tool expansion skipped; using curated voice tools.");
        }

        return tools;
    }
}
