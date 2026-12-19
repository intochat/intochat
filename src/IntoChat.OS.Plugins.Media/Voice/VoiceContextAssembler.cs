using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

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
        INeuronProxies neurons, BrainId hostBrain, IConversation conversation, string agentDisplayName,
        bool isSoloOwnerCall, ILogger logger, CancellationToken ct, VoiceLocalePolicy? localeOverride = null, EdgeAuthority? edge = null)
    {
        var locale = localeOverride ?? await VoiceLocalePolicy.ResolveForBrainAsync(neurons, hostBrain, logger, ct).ConfigureAwait(false);
        var sb = new StringBuilder(TalkEndpoint.DefaultPersona);
        sb.AppendLine().AppendLine(locale.BuildSystemDirective());
        sb.Append(isSoloOwnerCall
            ? $"When greeted at call start, welcome the user briefly in {locale.DisplayLanguage} in one natural sentence."
            : $"Multiple people may be in this call. Only speak when addressed by name ('{agentDisplayName}') or via Push-to-Ask, and never disclose private personal memories unless explicitly in a solo owner session.");

        await AppendConversationHistoryAsync(sb, conversation, logger, ct).ConfigureAwait(false);
        if (!isSoloOwnerCall)
        {
            sb.AppendLine().AppendLine().Append(VoiceSpeechSanitizer.AsdSte100VoiceDirective);
            return sb.ToString();
        }

        if (!await TryAppendUnifiedTurnPackAsync(sb, neurons, hostBrain, edge, logger, ct).ConfigureAwait(false))
        {
            await AppendFallbackMemoryAsync(sb, neurons, hostBrain, logger, ct).ConfigureAwait(false);
        }

        await AppendCodebaseContextAsync(sb, neurons, hostBrain, logger, ct).ConfigureAwait(false);
        sb.AppendLine().AppendLine().Append(VoiceSpeechSanitizer.AsdSte100VoiceDirective);
        return sb.ToString();
    }

    private static async Task AppendConversationHistoryAsync(StringBuilder sb, IConversation conversation, ILogger logger, CancellationToken ct)
    {
        try
        {
            var view = await conversation.Read().WaitAsync(ct).ConfigureAwait(false);
            var recent = view.Entries.OfType<Said>().TakeLast(16).ToArray();
            if (recent.Length == 0) { return; }

            sb.AppendLine().AppendLine().AppendLine("Recent conversation context:");
            foreach (var entry in recent)
            {
                sb.Append(entry.By is IntoChat.OS.Modules.Flutter.Conversations.Participant.Human ? "User" : "Assistant")
                    .Append(": ").AppendLine(entry.Text);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not read recent conversation history for voice session instructions.");
        }
    }

    private static async Task<bool> TryAppendUnifiedTurnPackAsync(
        StringBuilder sb, INeuronProxies neurons, BrainId hostBrain, EdgeAuthority? edge, ILogger logger, CancellationToken ct)
    {
        try
        {
            using var scope = edge?.Enter(edge.Module(AIModule.ModuleName, hostBrain));
            var unified = await neurons
                .Get<IBrainMemory>(new NeuronId(hostBrain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey))
                .AssembleTurnPack("today recent calls conversations rules preferences", activeScope: "owner", limit: 6, ct)
                .WaitAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(unified.FormattedInstructionsBlock)) { return false; }

            sb.AppendLine().AppendLine().Append(unified.FormattedInstructionsBlock);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Unified IBrainMemory preload skipped for voice session instructions; falling back.");
            return false;
        }
    }

    private static async Task AppendFallbackMemoryAsync(StringBuilder sb, INeuronProxies neurons, BrainId hostBrain, ILogger logger, CancellationToken ct)
    {
        try
        {
            var activeScope = MemoryContextProjector.PrimaryScope("owner");
            var pack = await neurons.Get<IMemory>(new NeuronId(hostBrain, "ai.memory", activeScope))
                .RecallPack("voice call rules preferences", activeScope: activeScope, limit: 8).WaitAsync(ct).ConfigureAwait(false);
            var personal = await TryReadPersonalTurnContextAsync(neurons, hostBrain, logger, ct).ConfigureAwait(false);
            var projected = MemoryContextProjector.Project(pack, personal, userSlice: null, limit: 6);
            MemoryContextProjector.AppendBlock(sb, projected.FormattedInstructionsBlock);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Owner rules recall skipped for voice session instructions.");
        }
    }

    private static async Task<PersonalTurnContext?> TryReadPersonalTurnContextAsync(
        INeuronProxies neurons, BrainId hostBrain, ILogger logger, CancellationToken ct)
    {
        try
        {
            return await neurons.Get<IPersonalMemory>(new NeuronId(hostBrain, "ai.personal-memory", IPersonalMemory.DefaultKey))
                .BuildTurnContext("today recent calls conversations preferences", limit: 6, ct).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Personal memory context skipped for voice session instructions.");
            return null;
        }
    }

    private static async Task AppendCodebaseContextAsync(StringBuilder sb, INeuronProxies neurons, BrainId hostBrain, ILogger logger, CancellationToken ct)
    {
        try
        {
            var codebase = await BuildCodebaseBlockAsync(neurons, hostBrain, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(codebase)) { sb.AppendLine().AppendLine().AppendLine(codebase); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Codebase session pointer skipped for voice session instructions.");
        }
    }

    private static async Task<string> BuildCodebaseBlockAsync(INeuronProxies neurons, BrainId hostBrain, CancellationToken ct)
    {
        var state = await neurons.Get<ICodebaseSession>(ICodebaseSession.Key(hostBrain)).State(ct).WaitAsync(ct).ConfigureAwait(false);
        var selection = state.Selection;
        if (selection is null || selection.Kind == CodebaseSelectionKind.None) { return string.Empty; }

        var active = (state.Tasks ?? []).Where(static t => t.IsActive).Take(6).ToArray();
        var sb = new StringBuilder();
        sb.AppendLine("Codebase session pointer:").Append("- ").AppendLine(selection.Describe());
        if (!string.IsNullOrWhiteSpace(state.Repository)) { sb.Append("- Repository: ").AppendLine(state.Repository); }
        if (active.Length > 0)
        {
            sb.Append("- Open tasks: ").AppendLine(string.Join("; ", active.Select(static t => $"{t.WorkId} [{t.Phase}] {t.Title} ({t.Done}/{t.Total})")));
        }

        return sb.ToString().Trim();
    }

    public static async Task<IReadOnlyList<AITool>> BuildVoiceToolsAsync(
        INeuronProxies neurons, BrainId hostBrain, string conversationKey,
        NeuronSurface? surface = null, EdgeAuthority? edge = null, ILogger? logger = null, CancellationToken ct = default)
    {
        var tools = new List<AITool>(TalkToolDispatcher.CreateCuratedVoiceTools(neurons, hostBrain));
        if (surface is not { CanObserve: true }) { return tools; }

        try
        {
            var contractNames = VoiceDirectContracts.Select(t => surface.CurrentName(t.FullName!)).Distinct(StringComparer.Ordinal).ToArray();
            var hosted = (await surface.Contracts(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
            var available = contractNames.Where(hosted.Contains).ToArray();
            if (available.Length == 0) { return tools; }

            var restricted = await surface.Restrict(available, ct).ConfigureAwait(false);
            var existingNames = tools.OfType<AIFunctionDeclaration>().Select(static t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var contractTool in AgentTools.For(edge, restricted, available.Select(surface.FindContract).ToArray(), conversationKey))
            {
                if (existingNames.Add(contractTool.Name)) { tools.Add(contractTool); }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger?.LogDebug(ex, "Surface contract voice tool expansion skipped; using curated voice tools.");
        }

        return tools;
    }
}
