using System;
using System.Linq;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.SystemOne;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;

static bool IsMountedExperience(string handle) => handle.Trim().TrimStart('@').ToLowerInvariant() is
    "architect" or "software-engineering" or "swe" or "self-hosting" or "swe-factory" or "intochat/self-hosting-factory"
    or "mission-planner" or "planner" or "plan" or "intochat/mission-planner" or "disciplined-executor" or "intochat/disciplined-executor"
    or "runtime-sentinel" or "intochat/runtime-sentinel" or "creative-director" or "creative-studio" or "lottie-creator"
    or "remove-background" or "meeting-zettelkasten" or "infra" or "ino-infra";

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
        if (IsMountedExperience(explicitTarget)) { await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, explicitTarget, posted.Text), ct); }
        else { await Brain.Publish(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, explicitTarget, posted.Text, posted.ModelId, posted.AuthorAccount), ct); }
        continue;
    }
    var trimmed = posted.Text.Trim();
    var hasAttachments = posted.Attachments is { Length: > 0 };
    if ((string.IsNullOrWhiteSpace(trimmed) && !hasAttachments) || (hasAttachments && posted.Attachments!.All(static a => a.MediaType == "application/vnd.sqlite3") && (trimmed.Length == 0 || trimmed.Contains("import", StringComparison.OrdinalIgnoreCase)))) { continue; }
    if (trimmed.StartsWith("/experience ", StringComparison.OrdinalIgnoreCase))
    {
        var rest = trimmed["/experience ".Length..].Trim();
        var sp = rest.IndexOf(' ', StringComparison.Ordinal);
        var expId = (sp > 0 ? rest[..sp] : rest).Trim().TrimStart('@');
        if (expId.Length > 0) { await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, expId, sp > 0 ? rest[(sp + 1)..].Trim() : rest), ct); continue; }
    }
    ConversationRouteDecision? route = string.IsNullOrWhiteSpace(trimmed) ? new("DirectInoTurn", TargetAgent: "ino") : null;
    if (route is null)
    {
        try
        {
            var gate = await Brain.Get<IDecisionGate>().EvaluateAsync(new DecisionStimulus("ino.route", trimmed, ["DirectInoTurn", "StandingOwnerRule", "TargetAgent:architect", "TargetAgent:creative-director"]), ct);
            if (!gate.Abstained && !string.IsNullOrWhiteSpace(gate.ChosenAction))
            {
                route = gate.ChosenAction.StartsWith("TargetAgent:", StringComparison.OrdinalIgnoreCase)
                    ? new("TargetAgent", TargetAgent: gate.ChosenAction["TargetAgent:".Length..], gate.Confidence, gate.Source)
                    : new(gate.ChosenAction, TargetAgent: null, gate.Confidence, gate.Source);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { route = null; }
        if (route is null)
        {
            try { route = await Brain.Get<ISystemOne>().RouteConversationAsync(new ConversationRouteRequest(conversationKey, trimmed, ["architect", "software-engineering", "creative-director", "creative-studio"]), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { route = new("DirectInoTurn", TargetAgent: "ino"); }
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
        if (IsMountedExperience(route.TargetAgent)) { await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, route.TargetAgent, posted.Text), ct); }
        else { await Brain.Publish(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, route.TargetAgent, posted.Text, posted.ModelId, posted.AuthorAccount), ct); }
        continue;
    }
    await Brain.Get<IAgentRuntime>().ExecuteConversationTurnAsync(new AgentTurnRequest("ino", conversationKey, posted.Text, posted.EntryId.Value, ModelId: posted.ModelId, OriginPersonAccount: posted.AuthorAccount), ct);
}
