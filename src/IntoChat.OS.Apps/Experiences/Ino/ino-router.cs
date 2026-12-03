using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;

await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))
{
    var posted = ev.Signal;
    if (posted.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal))
    {
        continue;
    }

    var conversationKey = string.IsNullOrWhiteSpace(ev.Publisher.Key) ? IConversation.KeyOf(posted.Id) : ev.Publisher.Key;
    var conversation = Brain.Get<IConversation>(conversationKey);
    var memory = Brain.Get<IMemory>();

    var stateTask = conversation.State(ct);
    var recallTask = memory.Recall(posted.Text, limit: 5);
    await Task.WhenAll(stateTask, recallTask);

    var state = await stateTask;
    var recalled = await recallTask;

    var targetHandle = posted.TargetAgentHandle?.Trim().TrimStart('@');
    if (state.TrustPosture == ThreadTrustPosture.CrossBrainShared
        && !string.Equals(targetHandle, "ino", StringComparison.OrdinalIgnoreCase))
    {
        continue;
    }

    if (!string.IsNullOrWhiteSpace(targetHandle)
        && !string.Equals(targetHandle, "ino", StringComparison.OrdinalIgnoreCase))
    {
        await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, targetHandle, posted.Text), ct);
        continue;
    }

    var trimmed = posted.Text.Trim();
    if (trimmed.StartsWith("Remember rule:", StringComparison.OrdinalIgnoreCase)
        || trimmed.StartsWith("Preference:", StringComparison.OrdinalIgnoreCase)
        || trimmed.StartsWith("Always ", StringComparison.OrdinalIgnoreCase)
        || trimmed.StartsWith("Never ", StringComparison.OrdinalIgnoreCase))
    {
        var ruleText = trimmed.Contains(':') ? trimmed[(trimmed.IndexOf(':') + 1)..].Trim() : trimmed;
        await memory.RememberRule("conversation-rule", ruleText);
        await conversation.PostReply("ino", $"Remembered standing rule: {ruleText}", ct: ct);
        continue;
    }

    if (trimmed.StartsWith("/experience ", StringComparison.OrdinalIgnoreCase))
    {
        var rest = trimmed["/experience ".Length..].Trim();
        var sp = rest.IndexOf(' ', StringComparison.Ordinal);
        var expId = sp > 0 ? rest[..sp].Trim() : rest;
        var expBody = sp > 0 ? rest[(sp + 1)..].Trim() : rest;
        if (expId.Length > 0)
        {
            await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, expId, expBody), ct);
            continue;
        }
    }

    var memoryLines = recalled.Length == 0
        ? string.Empty
        : "Recalled context:\n" + string.Join('\n', recalled.Select(static h => $"- [{h.Kind}] {h.Text}"));
    var systemContext = string.IsNullOrWhiteSpace(memoryLines)
        ? "You are Ino, the helpful assistant in IntoChat."
        : $"You are Ino, the helpful assistant in IntoChat.\n\n{memoryLines}";

    await Brain.Publish(
        new DirectAssistantReplyRequested(posted.Id, posted.EntryId, posted.Text, systemContext, ConversationKey: conversationKey),
        ct);
}
