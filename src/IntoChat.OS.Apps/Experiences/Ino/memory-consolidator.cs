using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;

await foreach (var ev in Brain.On<AssistantReplyPosted>(ct: ct))
{
    var posted = ev.Signal;
    if (string.IsNullOrWhiteSpace(posted.Text))
    {
        continue;
    }

    var memory = Brain.Get<IMemory>();
    var trimmed = posted.Text.Trim();
    var summary = trimmed.Length <= 240 ? trimmed : trimmed[..240];
    var agent = string.IsNullOrWhiteSpace(posted.AgentHandle) ? "ino" : posted.AgentHandle.Trim();

    await memory.RecordEpisode(agent, $"[{posted.Id.Value}] {summary}");

    if (!trimmed.StartsWith("Remembered standing rule:", StringComparison.OrdinalIgnoreCase)
        && trimmed.StartsWith("Fact:", StringComparison.OrdinalIgnoreCase))
    {
        var factText = trimmed["Fact:".Length..].Trim();
        if (factText.Length > 0)
        {
            await memory.RememberFact($"conversation:{posted.Id.Value}", factText);
        }
    }
}
