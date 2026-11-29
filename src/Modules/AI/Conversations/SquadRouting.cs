using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

// Which seated agent a message or a reply addresses: pure functions over the conversation's state.
internal static class SquadRouting
{
    // A shared room answers only an explicit @mention of a seated agent or of the default room agent.
    public static string? MentionedRoomAgent(ConversationState state, string text)
    {
        foreach (var mention in SharedRoomAgentPolicy.ExtractMentions(text))
        {
            var seated = state.Agents.FirstOrDefault(a => string.Equals(a.AgentId, mention, StringComparison.OrdinalIgnoreCase));
            if (seated is not null)
            {
                return seated.AgentId;
            }
            if (SharedRoomAgentPolicy.IsMentioned("@" + mention, SharedRoomAgentPolicy.DefaultRoomAgentId))
            {
                return SharedRoomAgentPolicy.DefaultRoomAgentId;
            }
        }
        return null;
    }

    // A mention matches a seated agent by id, by handle, or by id without its "agent-" prefix.
    public static SeatedAgent? FindByMention(SeatedAgent[] agents, string? mention)
    {
        if (string.IsNullOrWhiteSpace(mention))
        {
            return null;
        }

        var token = mention.Trim().TrimStart('@');
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        foreach (var seated in agents)
        {
            if (string.Equals(seated.AgentId, token, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(seated.Definition.Handle)
                    && string.Equals(seated.Definition.Handle.TrimStart('@'), token, StringComparison.OrdinalIgnoreCase))
                || string.Equals(seated.AgentId, "agent-" + token, StringComparison.OrdinalIgnoreCase))
            {
                return seated;
            }
        }

        return null;
    }

    // The agents a human message starts, in mention order; with none mentioned, the lead, then the default agent, then the first seated.
    public static string[] Targets(ConversationState state, string text, string defaultAgentId)
    {
        if (state.Agents.Length > 1 || state.Kind == ThreadKind.Squad)
        {
            var mentions = SharedRoomAgentPolicy.ExtractMentions(text);
            if (mentions.Length > 0)
            {
                var matched = new List<string>(mentions.Length);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var mention in mentions)
                {
                    if (FindByMention(state.Agents, mention) is { } agent && seen.Add(agent.AgentId))
                    {
                        matched.Add(agent.AgentId);
                    }
                }

                if (matched.Count > 0)
                {
                    return [.. matched];
                }
            }

            if (!string.IsNullOrWhiteSpace(state.LeadAgentId)
                && FindByMention(state.Agents, state.LeadAgentId) is { } lead)
            {
                return [lead.AgentId];
            }

            if (FindByMention(state.Agents, defaultAgentId) is { } defaultAgent)
            {
                return [defaultAgent.AgentId];
            }
        }

        return [state.Agents.FirstOrDefault()?.AgentId ?? defaultAgentId];
    }

    // A squad reply that mentions another seated agent hands the turn to it.
    public static SeatedAgent? Handoff(ConversationState state, string replyText, string currentAgentId)
    {
        if (state.TrustPosture != ThreadTrustPosture.OwnerTrusted || state.Kind != ThreadKind.Squad || state.Agents.Length < 2)
        {
            return null;
        }

        foreach (var mention in SharedRoomAgentPolicy.ExtractMentions(replyText))
        {
            var matched = FindByMention(state.Agents, mention);
            if (matched is not null
                && !string.Equals(matched.AgentId, currentAgentId, StringComparison.OrdinalIgnoreCase))
            {
                return matched;
            }
        }
        return null;
    }

    public static string HandleToken(SeatedAgent seated)
    {
        if (!string.IsNullOrWhiteSpace(seated.Definition.Handle))
        {
            return seated.Definition.Handle.TrimStart('@');
        }

        return seated.AgentId.StartsWith("agent-", StringComparison.OrdinalIgnoreCase) && seated.AgentId.Length > 6
            ? seated.AgentId[6..]
            : seated.AgentId;
    }

    public static SeatedAgentSummary[] Project(ConversationState state, string defaultAgentId)
    {
        if (state.Agents.Length == 0)
        {
            return [];
        }

        var leadToken = (string.IsNullOrWhiteSpace(state.LeadAgentId) ? defaultAgentId : state.LeadAgentId).Trim().TrimStart('@');
        return
        [
            .. state.Agents.Select(a =>
            {
                var handle = !string.IsNullOrWhiteSpace(a.Definition.Handle)
                    ? (a.Definition.Handle.StartsWith('@') ? a.Definition.Handle : "@" + a.Definition.Handle)
                    : "@" + HandleToken(a);
                var isLead = string.Equals(a.AgentId, leadToken, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(handle.TrimStart('@'), leadToken, StringComparison.OrdinalIgnoreCase);
                return new SeatedAgentSummary(
                    AgentId: a.AgentId,
                    DisplayName: string.IsNullOrWhiteSpace(a.Definition.DisplayName) ? a.AgentId : a.Definition.DisplayName,
                    Handle: handle,
                    MemoryScopeKey: a.Definition.MemoryScopeKey,
                    IsLead: isLead);
            }),
        ];
    }
}
