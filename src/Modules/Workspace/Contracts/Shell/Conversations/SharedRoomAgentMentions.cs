using System.Text.RegularExpressions;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Flutter.Conversations;

public static partial class SharedRoomAgentPolicy
{
    private const string RoomPersona = """
        You are @Ino · Room only, a shared AI assistant scoped strictly to this room ({room}).
        You can only see messages and pinned shareable mini-apps inside this room.
        You have zero access to any participant's private brain, personal files, private memory, settings, or secrets.
        Each human message carries an authenticated speaker name — always address participants accurately and never confuse speakers.
        Be concise, helpful, and collaborative for everyone in the room.
        """;

    [GeneratedRegex(@"(?:^|[\s(\[""',:;])@([a-zA-Z0-9][a-zA-Z0-9._-]{0,63})(?=$|[\s,.:;!?)\]\""'])", RegexOptions.CultureInvariant)]
    private static partial Regex MentionPattern();

    public static string[] ExtractMentions(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return []; }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (Match match in MentionPattern().Matches(text))
        {
            var handle = match.Groups[1].Value;
            if (seen.Add(handle)) { result.Add(handle); }
        }
        return [.. result];
    }

    public static bool IsMentioned(string? text, string agentId = DefaultRoomAgentId)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(agentId)) { return false; }
        foreach (var mention in ExtractMentions(text))
        {
            if (string.Equals(mention, agentId, StringComparison.OrdinalIgnoreCase)) { return true; }
            if (string.Equals(agentId, DefaultRoomAgentId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(mention, "ino", StringComparison.OrdinalIgnoreCase))
            { return true; }
        }
        return false;
    }

    public static AgentDefinition CreateRoomAgent(string? roomTitle = null, ModelSelection? model = null)
    {
        var label = string.IsNullOrWhiteSpace(roomTitle) ? "this room" : roomTitle.Trim();
        return new AgentDefinition
        {
            DisplayName = DefaultRoomDisplayName,
            Description = "Room-scoped assistant with access only to this room.",
            Instructions = RoomPersona.Replace("{room}", label, StringComparison.Ordinal).Trim(),
            Model = model,
            Contexts = [],
            IncludeComponentOperations = false,
            ToolSources = null,
        };
    }

    public static AgentDefinition Confine(AgentDefinition definition, string? roomTitle = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var label = string.IsNullOrWhiteSpace(roomTitle) ? "this room" : roomTitle.Trim();
        var isolationPrefix = RoomPersona.Replace("{room}", label, StringComparison.Ordinal).Trim();
        var instructions = string.IsNullOrWhiteSpace(definition.Instructions)
            ? isolationPrefix
            : definition.Instructions.Contains("zero access to any participant's private brain", StringComparison.OrdinalIgnoreCase)
                ? definition.Instructions
                : isolationPrefix + "\n\n" + definition.Instructions;
        return definition with
        {
            Instructions = instructions,
            Contexts = [],
            IncludeComponentOperations = false,
            ToolSources = null,
            MemoryScopeKey = null,
        };
    }

    public static void AssertConfined(AgentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Contexts.Length != 0
            || definition.IncludeComponentOperations
            || definition.ToolSources is not null
            || definition.MemoryScopeKey is not null)
        {
            throw new InvalidOperationException("SharedRoomAgentPolicy violated private-brain isolation invariants.");
        }
    }
}
