using System.Text;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class AgentTurnHelpers
{
    private const string DefaultVoiceDirective =
        "Voice response rules (ASD-STE100): Reply in 1 to 3 short spoken sentences. "
        + "Use at most 20 words per sentence. Use active voice and plain everyday words. "
        + "Never output markdown, bullet lists, numbered lists, code blocks, JSON, or URLs.";

    internal static bool IsCallerStopMessage(string? message)
        => !string.IsNullOrWhiteSpace(message)
            && string.Equals(message.Trim(), "Stopped by caller.", StringComparison.OrdinalIgnoreCase);

    internal static string SanitizeTurnError(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "The assistant ran into a temporary error. Please try again.";
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains("Response did not arrive on time", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("TimeoutException", StringComparison.OrdinalIgnoreCase))
        {
            return "The assistant took too long to respond. Please try again.";
        }

        var firstLine = trimmed.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        var isInternalDump = firstLine.Length == 0
            || firstLine.StartsWith("at ", StringComparison.Ordinal)
            || firstLine.Contains("IsAlwaysInterleave", StringComparison.OrdinalIgnoreCase)
            || firstLine.Contains("neuron.host/", StringComparison.OrdinalIgnoreCase);
        if (isInternalDump)
        {
            return "The assistant ran into a temporary error. Please try again.";
        }

        return firstLine.Length > 240 ? $"Turn error: {firstLine[..240]}..." : firstLine;
    }

    internal static string NormalizeContextKey(string key, string brainId)
    {
        var trimmed = key.Trim().TrimStart('/');
        var prefix = brainId + "/";
        return trimmed.StartsWith(prefix, StringComparison.Ordinal) ? trimmed[prefix.Length..] : trimmed;
    }

    internal static ModelSelection? ResolveTurnModel(string? explicitModelId, ModelSelection? seatedModel)
    {
        if (string.IsNullOrWhiteSpace(explicitModelId))
        {
            return seatedModel;
        }

        var trimmed = explicitModelId.Trim();
        return seatedModel is null ? new ModelSelection(trimmed) : seatedModel with { Model = trimmed };
    }

    internal static string BuildInstructions(
        string handle,
        AgentDefinition? seated,
        string ownerRulesBlock,
        string codebaseBlock,
        AiResponseModality modality = AiResponseModality.Text,
        IAiVoiceTurnPolicy? voicePolicy = null,
        string? orchestrationsRadar = null)
    {
        var basePrompt = !string.IsNullOrWhiteSpace(seated?.Instructions)
            ? seated.Instructions.Trim()
            : $"You are @{handle}, a helpful personal assistant in IntoChat OS.\nAnswer directly, clearly, and concisely; use your tools when needed, never invent tool names, and never dump raw tool schemas or descriptions.";
        basePrompt += "\nAlways reply in the exact same human language as the user's latest message unless the user explicitly asks to translate or switch languages.";

        var prompt = string.IsNullOrWhiteSpace(ownerRulesBlock) ? basePrompt : basePrompt + "\n\n" + ownerRulesBlock;
        if (!string.IsNullOrWhiteSpace(codebaseBlock))
        {
            prompt += "\n\n" + codebaseBlock;
        }

        if (!string.IsNullOrWhiteSpace(orchestrationsRadar))
        {
            prompt += "\n\n" + orchestrationsRadar;
        }

        if (modality == AiResponseModality.Voice)
        {
            prompt += "\n\n" + (voicePolicy?.VoiceDirective ?? DefaultVoiceDirective);
        }

        return prompt;
    }

    internal static string FormatOrchestrationsRadar(Orchestration[] items)
    {
        if (items.Length == 0) { return string.Empty; }
        var sb = new StringBuilder().AppendLine("Active orchestrations:");
        foreach (var o in items.OrderByDescending(static x => x.Priority).Take(8))
        {
            var parent = string.IsNullOrWhiteSpace(o.ParentId) ? string.Empty : $" (child of {o.ParentId})";
            var prio = o.Priority != 0 ? $" (p{o.Priority})" : string.Empty;
            sb.AppendLine($"- [{o.Id}]{parent} {o.Phase}{prio}: {o.Title} [{o.DoneTasks}/{o.TotalTasks}]");
            foreach (var t in o.Tasks)
            {
                if (t.Phase == TaskPhase.Blocked)
                {
                    sb.AppendLine($"  * BLOCKED {t.Id}: {t.Question ?? t.Title}");
                }
                else if (t.WorktreeId is not null || t.OwnedPaths.Length > 0)
                {
                    var wt = t.WorktreeId is not null ? $" wt={t.WorktreeId}" : string.Empty;
                    var paths = t.OwnedPaths.Length > 0 ? $" paths={string.Join(",", t.OwnedPaths)}" : string.Empty;
                    sb.AppendLine($"  - {t.Id} [{t.Phase}]{wt}{paths}");
                }
            }
        }
        return sb.ToString().Trim();
    }

    internal static bool DoesModelSupportVision(ModelSelection? selection, ModelCatalog? catalog)
    {
        if (!string.IsNullOrWhiteSpace(selection?.Model) && KnownModels.Find(selection.Model) is { } card)
        {
            return card.Can.HasFlag(Abilities.Vision);
        }

        return catalog is not null || selection?.Model is null;
    }

    internal static string FrameRoomSpeakerText(SenderIdentity sender, string text)
    {
        var framedBody = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\n  ", StringComparison.Ordinal);
        return $"[{SanitizeSpeakerToken(sender.DisplayName)} ({SanitizeSpeakerToken(sender.AccountId)})]: {framedBody}";
    }

    internal static string SanitizeSpeakerToken(string value)
        => value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("[", "", StringComparison.Ordinal)
            .Replace("]", "", StringComparison.Ordinal)
            .Trim();

    internal static string NormalizeConversationKey(string conversationKey, BrainId brain)
    {
        var trimmed = string.IsNullOrWhiteSpace(conversationKey) ? "conversations/main" : conversationKey.Trim();
        return trimmed.StartsWith(brain.Value + "/", StringComparison.Ordinal)
            ? trimmed
            : new NeuronId(brain, "conversation", trimmed.TrimStart('/')).FullKey();
    }

    internal static bool IsTrustedInterrupt(ContextEntry entry)
        => entry.EffectiveTags.Contains(ContextTags.Interrupt)
            && entry.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform;

    internal static string AgentName(string conversation)
    {
        var parts = conversation.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[1] : conversation;
    }

    internal static TurnPlan AdaptPlanToModelCapabilities(TurnPlan plan, ModelDescriptor descriptor)
    {
        if (descriptor.Vision == CapabilitySupport.Supported)
        {
            return plan;
        }

        return plan with
        {
            Transcript = [.. plan.Transcript.Select(StripVisualParts)],
            Input = StripVisualParts(plan.Input),
        };
    }

    private static AiMessage StripVisualParts(AiMessage msg)
    {
        if (!msg.Content.Any(static c => c is AiImage || (c is AiBinary b && IsVisualMedia(b.MediaType))))
        {
            return msg;
        }

        return msg with
        {
            Content = [.. msg.Content.Select<AiContent, AiContent>(static c => c switch
            {
                AiImage img => new AiText($"[Image attachment omitted: active model does not support vision ({img.MediaType ?? "image"})]"),
                AiBinary bin when IsVisualMedia(bin.MediaType) => new AiText($"[Binary visual attachment omitted: active model does not support vision ({bin.MediaType})]"),
                _ => c,
            })],
        };
    }

    private static bool IsVisualMedia(string mediaType)
        => mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "application/pdf", StringComparison.OrdinalIgnoreCase);
}
