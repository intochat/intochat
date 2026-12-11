using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.SystemOne;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))
{
    var posted = ev.Signal;
    if (posted.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal)) { continue; }

    var conversationKey = string.IsNullOrWhiteSpace(ev.Publisher.Key) ? IConversation.KeyOf(posted.Id) : ev.Publisher.Key;
    var conversation = Brain.Get<IConversation>(conversationKey);
    var state = await conversation.State(ct);
    var targetHandle = posted.TargetAgentHandle?.Trim().TrimStart('@');
    if (state.TrustPosture == ThreadTrustPosture.CrossBrainShared && !string.Equals(targetHandle, "ino", StringComparison.OrdinalIgnoreCase)) { continue; }

    var explicitTarget = !string.IsNullOrWhiteSpace(targetHandle) ? targetHandle : state.LeadAgentId?.Trim().TrimStart('@');
    if (!string.IsNullOrWhiteSpace(explicitTarget) && !string.Equals(explicitTarget, "ino", StringComparison.OrdinalIgnoreCase))
    {
        await Brain.Publish(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, explicitTarget, posted.Text, posted.ModelId), ct);
        await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, explicitTarget, posted.Text), ct);
        continue;
    }
    var trimmed = posted.Text.Trim();
    var hasAttachments = posted.Attachments is { Length: > 0 };
    if (string.IsNullOrWhiteSpace(trimmed) && !hasAttachments) { continue; }
    if (hasAttachments && posted.Attachments!.All(static a => a.MediaType == "application/vnd.sqlite3") && (trimmed.Length == 0 || trimmed.Contains("import", StringComparison.OrdinalIgnoreCase))) { continue; }
    if (trimmed.StartsWith("/experience ", StringComparison.OrdinalIgnoreCase))
    {
        var rest = trimmed["/experience ".Length..].Trim();
        var sp = rest.IndexOf(' ', StringComparison.Ordinal);
        var expId = (sp > 0 ? rest[..sp] : rest).Trim().TrimStart('@');
        var expBody = sp > 0 ? rest[(sp + 1)..].Trim() : rest;
        if (expId.Length > 0)
        {
            await Brain.Publish(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, expId, expBody, posted.ModelId, posted.AuthorAccount), ct);
            await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, expId, expBody), ct);
            continue;
        }
    }

    // Fast System-1 routing via VENN (<1ms) + Jev (zero ILLM.ClassifyJson calls on normal chat).
    ConversationRouteDecision route;
    if (string.IsNullOrWhiteSpace(trimmed))
    {
        route = new ConversationRouteDecision("DirectInoTurn", TargetAgent: "ino");
    }
    else
    {
        try
        {
            route = await Brain.Get<ISystemOne>().RouteConversationAsync(
                new ConversationRouteRequest(conversationKey, trimmed, []), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"ino-router SystemOne fallback to direct turn: {ex.Message}");
            route = new ConversationRouteDecision("DirectInoTurn", TargetAgent: "ino");
        }
    }

    if (string.Equals(route.RouteKind, "StandingOwnerRule", StringComparison.OrdinalIgnoreCase) && !hasAttachments)
    {
        await Brain.Get<IMemory>().RememberRule("conversation-rule", trimmed);
        await conversation.PostReply("ino", $"Remembered standing rule: {trimmed}", ct: ct);
        continue;
    }
    if (string.Equals(route.RouteKind, "TargetAgent", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(route.TargetAgent))
    {
        await Brain.Publish(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, route.TargetAgent, posted.Text, posted.ModelId, posted.AuthorAccount), ct);
        await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, route.TargetAgent, posted.Text), ct);
        continue;
    }

    await Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
        new AgentTurnRequest("ino", conversationKey, posted.Text, posted.EntryId.Value, ModelId: posted.ModelId, OriginPersonAccount: posted.AuthorAccount), ct);
}
