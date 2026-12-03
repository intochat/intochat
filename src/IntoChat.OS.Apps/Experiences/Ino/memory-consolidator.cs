using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;

const string factSchema = """{"type":"object","properties":{"subject":{"type":"string"},"fact":{"type":"string"}}}""";
const string factPrompt = "Extract at most one durable factual statement worth remembering across sessions, or empty strings if none.";

await foreach (var ev in Brain.On<AssistantReplyPosted>(ct: ct))
{
    var posted = ev.Signal;
    if (string.IsNullOrWhiteSpace(posted.Text)) { continue; }

    var memory = Brain.Get<IMemory>();
    var trimmed = posted.Text.Trim();
    var summary = trimmed.Length <= 240 ? trimmed : trimmed[..240];
    var agent = string.IsNullOrWhiteSpace(posted.AgentHandle) ? "ino" : posted.AgentHandle.Trim();

    await memory.RecordEpisode(agent, $"[{posted.Id.Value}] {summary}");

    if (trimmed.StartsWith("Remembered standing rule:", StringComparison.OrdinalIgnoreCase)) { continue; }

    string? rawFact;
    try { rawFact = await Brain.Get<ILLM>().ClassifyJson(trimmed, factSchema, factPrompt, cancellationToken: ct); }
    catch (Exception ex) when (ex is not OperationCanceledException) { System.Diagnostics.Trace.TraceInformation($"memory-consolidator LLM skipped: {ex.Message}"); continue; }

    string? subject = null, fact = null;
    try
    {
        if (!string.IsNullOrWhiteSpace(rawFact))
        {
            using var doc = JsonDocument.Parse(rawFact);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("subject", out var s) && s.ValueKind == JsonValueKind.String) { subject = s.GetString()?.Trim(); }
                if (doc.RootElement.TryGetProperty("fact", out var f) && f.ValueKind == JsonValueKind.String) { fact = f.GetString()?.Trim(); }
            }
        }
    }
    catch (JsonException ex) { System.Diagnostics.Trace.TraceInformation($"memory-consolidator JSON parse skipped: {ex.Message}"); }

    if (!string.IsNullOrWhiteSpace(fact))
    {
        await memory.RememberFact(string.IsNullOrWhiteSpace(subject) ? $"conversation:{posted.Id.Value}" : subject, fact);
    }
}
