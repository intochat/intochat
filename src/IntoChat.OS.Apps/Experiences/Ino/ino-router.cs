using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;

const string routeSchema = """{"type":"object","properties":{"intent":{"type":"string","enum":["rule","experience","reply"]},"ruleText":{"type":"string"},"experienceId":{"type":"string"}},"required":["intent"]}""";
const string routePrompt = """Classify the user message as JSON. Set "intent":"rule" ONLY when the user states a standing personal instruction or preference for the assistant, and extract the clean rule into "ruleText". Set "intent":"experience" when addressing an installed experience capability and put its id into "experienceId". Set "intent":"reply" for questions (even questions starting with "Always" or "Never", such as "Always sunny in Philadelphia?") and normal chat.""";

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
        await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, explicitTarget, posted.Text), ct);
        continue;
    }

    var trimmed = posted.Text.Trim();
    if (string.IsNullOrWhiteSpace(trimmed)) { continue; }
    if (trimmed.StartsWith("/experience ", StringComparison.OrdinalIgnoreCase))
    {
        var rest = trimmed["/experience ".Length..].Trim();
        var sp = rest.IndexOf(' ', StringComparison.Ordinal);
        var expId = (sp > 0 ? rest[..sp] : rest).Trim().TrimStart('@');
        var expBody = sp > 0 ? rest[(sp + 1)..].Trim() : rest;
        if (expId.Length > 0) { await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, expId, expBody), ct); continue; }
    }

    string? rawClassification = null;
    try { rawClassification = await Brain.Get<ILLM>().ClassifyJson(trimmed, routeSchema, routePrompt, cancellationToken: ct); }
    catch (Exception ex) when (ex is not OperationCanceledException) { System.Diagnostics.Trace.TraceInformation($"ino-router LLM classify fallback to direct reply: {ex.Message}"); }

    string? intent = null, ruleText = null, experienceId = null;
    try
    {
        if (!string.IsNullOrWhiteSpace(rawClassification))
        {
            using var doc = JsonDocument.Parse(rawClassification);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                intent = doc.RootElement.TryGetProperty("intent", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString()?.Trim() : null;
                ruleText = doc.RootElement.TryGetProperty("ruleText", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()?.Trim() : null;
                experienceId = doc.RootElement.TryGetProperty("experienceId", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()?.Trim().TrimStart('@') : null;
            }
        }
    }
    catch (JsonException ex) { System.Diagnostics.Trace.TraceInformation($"ino-router JSON parse fallback: {ex.Message}"); }

    if (string.Equals(intent, "rule", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(ruleText))
    {
        await Brain.Get<IMemory>().RememberRule("conversation-rule", ruleText);
        await conversation.PostReply("ino", $"Remembered standing rule: {ruleText}", ct: ct);
        continue;
    }
    if (string.Equals(intent, "experience", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(experienceId))
    {
        await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, experienceId, posted.Text), ct);
        continue;
    }

    MemoryRecallHit[] recalled = [];
    try { recalled = await Brain.Get<IMemory>().Recall(trimmed, limit: 5); }
    catch (Exception ex) when (ex is not OperationCanceledException) { System.Diagnostics.Trace.TraceInformation($"ino-router recall skipped: {ex.Message}"); }

    var memoryLines = recalled.Length == 0 ? string.Empty : "\n\nRecalled context:\n" + string.Join('\n', recalled.Select(static h => $"- [{h.Kind}] {h.Text}"));
    await Brain.Publish(new DirectAssistantReplyRequested(posted.Id, posted.EntryId, posted.Text, $"You are Ino, the helpful assistant in IntoChat.{memoryLines}", ConversationKey: conversationKey), ct);
}
