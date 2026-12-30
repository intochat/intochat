using System;
using System.Linq;
using DigitalBrain;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Memory;
using IntoChat.AI.SystemOne;
using IntoChat.Behaviors;

static bool IsMountedExperience(string handle) => handle.Trim().TrimStart('@').ToLowerInvariant() is
    "architect" or "software-engineering" or "swe" or "self-hosting" or "swe-factory" or "intochat/self-hosting-factory"
    or "mission-planner" or "planner" or "plan" or "intochat/mission-planner" or "disciplined-executor" or "intochat/disciplined-executor"
    or "runtime-sentinel" or "intochat/runtime-sentinel" or "creative-director" or "creative-studio" or "lottie-creator"
    or "remove-background" or "meeting-zettelkasten";

await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))
{
    var posted = ev.Signal;
    if (posted.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal)) { continue; }
    var conversationKey = string.IsNullOrWhiteSpace(ev.Publisher.Key) ? ChatDefaults.KeyOf(posted.Id) : ev.Publisher.Key;
    var view = (await Brain.AskAsync<ChatConversationSnapshot>(new ReadChatConversation(conversationKey), ct)).Signal.View;
    var targetHandle = posted.TargetAgentHandle?.Trim().TrimStart('@');
    if (view.TrustPosture == ThreadTrustPosture.CrossBrainShared && !string.Equals(targetHandle, "ino", StringComparison.OrdinalIgnoreCase)) { continue; }
    var explicitTarget = !string.IsNullOrWhiteSpace(targetHandle) ? targetHandle : view.LeadAgentId?.Trim().TrimStart('@');
    if (!string.IsNullOrWhiteSpace(explicitTarget) && !string.Equals(explicitTarget, "ino", StringComparison.OrdinalIgnoreCase))
    {
        if (IsMountedExperience(explicitTarget)) { await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, explicitTarget, posted.Text), ct); }
        else { await Brain.Publish(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, explicitTarget, posted.Text, posted.ModelId, posted.AuthorAccount), ct); }
        continue;
    }
    var trimmed = posted.Text.Trim();
    var hasAttachments = posted.Attachments is { Length: > 0 };
    if ((string.IsNullOrWhiteSpace(trimmed) && !hasAttachments) || (hasAttachments && posted.Attachments!.All(static a => a.MediaType is "application/vnd.sqlite3" or "text/calendar") && (trimmed.Length == 0 || trimmed.Contains("import", StringComparison.OrdinalIgnoreCase)))) { continue; }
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
        await Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey).RememberFactOrRule("conversation-rule", trimmed, kind: "rule", ct: ct);
        await Brain.SendAsync(new PostChatAssistantReply(conversationKey, "ino", $"Remembered standing rule: {trimmed}"), ct);
        continue;
    }
    if (string.Equals(route.RouteKind, "TargetAgent", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(route.TargetAgent))
    {
        if (IsMountedExperience(route.TargetAgent)) { await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, route.TargetAgent, posted.Text), ct); }
        else { await Brain.Publish(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, route.TargetAgent, posted.Text, posted.ModelId, posted.AuthorAccount), ct); }
        continue;
    }
    await Brain.SendAsync(new AgentRequestRouted(posted.Id.Value, posted.EntryId.Value, "ino", posted.Text, posted.ModelId, posted.AuthorAccount), ct);
}
