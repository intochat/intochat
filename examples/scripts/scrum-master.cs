#:project ../../sdk/IntoChat.Client/IntoChat.Client.csproj
#:project ../../software/relatedb/relate/IntoChat.Relate.Contracts/IntoChat.Relate.Contracts.csproj
#:project ../../software/intochat/chat/IntoChat.Chat.Contracts/IntoChat.Chat.Contracts.csproj
#:project ../../software/intochat/assistant/IntoChat.Assistant.Contracts/IntoChat.Assistant.Contracts.csproj
#:property PublishAot=false
using System.Text;
using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Client;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.RelateDb;

// Scrum Master skill: keeps Linear issues and [:BLOCKS] relationships synced into RelateDB (Cypher 25),
// and answers voice/chat sprint & blocker questions with live graph context + Linear MCP tools.
var model = Environment.GetEnvironmentVariable("SCRUM_MODEL"); // null = brain's default model
using var brain = new Brain("scrum-master");
var graph = brain.Get<IRelateGraph>();

await foreach (var e in brain.On(typeof(LinearIssueCreated), typeof(LinearIssueUpdated), typeof(LinearCommentAdded), typeof(AgentRequestRouted)))
{
    switch (e.Signal)
    {
        case LinearIssueCreated issue:
            await SyncIssueAsync(graph, issue);
            Console.WriteLine($"synced issue {issue.Identifier}");
            break;

        case LinearCommentAdded comment:
            await SyncCommentAsync(graph, comment);
            Console.WriteLine($"synced comment {comment.CommentId} on {comment.Identifier}");
            break;

        case AgentRequestRouted msg when string.Equals(msg.TargetHandle, "scrum-master", StringComparison.OrdinalIgnoreCase):
            var context = await BuildGraphContextAsync(graph);
            var reply = await brain.Get<IAgentAsk>($"scrum-{msg.ConversationId}-{msg.EntryId}")
                .Ask(
                    "You are a concise, practical Scrum Master. Answer sprint and blocker questions using the Linear issue graph below. Use Linear MCP tools if additional live details or updates are needed.",
                    $"User message:\n{msg.Text}\n\nLinear issue graph:\n{context}",
                    model,
                    toolSources: ["connection/mcp/linear"]);

            await ((IBrain)brain).SendAsync(new PostChatNote(msg.ConversationId, reply, $"scrum-{msg.EntryId}"));
            Console.WriteLine($"replied to {msg.ConversationId}/{msg.EntryId}");
            break;
    }
}

static async Task SyncIssueAsync(IRelateGraph graph, LinearIssueCreated issue)
{
    if (string.IsNullOrWhiteSpace(issue.Identifier)) { return; }

    await graph.Mutate(
        """
        MERGE (i:Issue {identifier: $identifier})
        SET i.issueId = $issueId,
            i.title = $title,
            i.state = $state,
            i.assignee = $assignee,
            i.team = $team,
            i.url = $url,
            i.version = $version
        RETURN i
        """,
        new Dictionary<string, object?>
        {
            ["identifier"] = issue.Identifier,
            ["issueId"] = issue.IssueId,
            ["title"] = issue.Title ?? "",
            ["state"] = issue.Status ?? "",
            ["assignee"] = issue.Assignee ?? "",
            ["team"] = issue.Team ?? "",
            ["url"] = issue.Url ?? "",
            ["version"] = issue.Version ?? "",
        });

    if (issue.Blocks is { Length: > 0 })
    {
        foreach (var blocked in issue.Blocks)
        {
            if (string.IsNullOrWhiteSpace(blocked)) { continue; }
            await graph.Mutate(
                """
                MERGE (a:Issue {identifier: $from})
                MERGE (b:Issue {identifier: $to})
                MERGE (a)-[:BLOCKS]->(b)
                RETURN a, b
                """,
                new Dictionary<string, object?> { ["from"] = issue.Identifier, ["to"] = blocked.Trim() });
        }
    }

    if (issue.BlockedBy is { Length: > 0 })
    {
        foreach (var blocker in issue.BlockedBy)
        {
            if (string.IsNullOrWhiteSpace(blocker)) { continue; }
            await graph.Mutate(
                """
                MERGE (a:Issue {identifier: $from})
                MERGE (b:Issue {identifier: $to})
                MERGE (a)-[:BLOCKS]->(b)
                RETURN a, b
                """,
                new Dictionary<string, object?> { ["from"] = blocker.Trim(), ["to"] = issue.Identifier });
        }
    }
}

static async Task SyncCommentAsync(IRelateGraph graph, LinearCommentAdded comment)
{
    if (string.IsNullOrWhiteSpace(comment.Identifier)) { return; }

    await graph.Mutate(
        """
        MERGE (i:Issue {identifier: $identifier})
        SET i.lastCommentId = $commentId,
            i.lastCommentAuthor = $author,
            i.lastCommentUrl = $url
        RETURN i
        """,
        new Dictionary<string, object?>
        {
            ["identifier"] = comment.Identifier,
            ["commentId"] = comment.CommentId,
            ["author"] = comment.Author ?? "",
            ["url"] = comment.Url ?? "",
        });
}

static async Task<string> BuildGraphContextAsync(IRelateGraph graph)
{
    var sb = new StringBuilder();
    var blockers = await graph.QueryRead(
        """
        MATCH (blocker:Issue)-[:BLOCKS]->(blocked:Issue)
        RETURN blocker.identifier AS blocker,
               blocker.title AS blockerTitle,
               blocker.state AS blockerState,
               blocked.identifier AS blocked,
               blocked.title AS blockedTitle,
               blocked.state AS blockedState
        """);

    sb.AppendLine("## Blockers");
    if (blockers.Succeeded && blockers.Rows.Count > 0)
    {
        foreach (var row in blockers.Rows)
        {
            sb.AppendLine($"- {row.GetValueOrDefault("blocker")} ({row.GetValueOrDefault("blockerState")}) \"{row.GetValueOrDefault("blockerTitle")}\" BLOCKS {row.GetValueOrDefault("blocked")} ({row.GetValueOrDefault("blockedState")}) \"{row.GetValueOrDefault("blockedTitle")}\"");
        }
    }
    else
    {
        sb.AppendLine("- None recorded.");
    }

    var issues = await graph.QueryRead(
        """
        MATCH (i:Issue)
        RETURN i.identifier AS identifier,
               i.title AS title,
               i.state AS state,
               i.assignee AS assignee,
               i.team AS team
        LIMIT 50
        """);

    sb.AppendLine("## Active Issues");
    if (issues.Succeeded && issues.Rows.Count > 0)
    {
        foreach (var row in issues.Rows)
        {
            sb.AppendLine($"- {row.GetValueOrDefault("identifier")} [{row.GetValueOrDefault("state")}] {row.GetValueOrDefault("title")} (assignee: {row.GetValueOrDefault("assignee")}, team: {row.GetValueOrDefault("team")})");
        }
    }
    else
    {
        sb.AppendLine("- No issues synced yet.");
    }

    return sb.ToString();
}

[IntoChat.Signal("linear.issue.created")]
internal sealed record LinearIssueCreated(
    string Identifier,
    string IssueId,
    string? Title,
    string? Status,
    string? Assignee,
    string? Team,
    string? Url,
    string? Version,
    string[]? Blocks = null,
    string[]? BlockedBy = null) : Signal;

[IntoChat.Signal("linear.issue.updated")]
internal sealed record LinearIssueUpdated(string Identifier, string IssueId, string? Status = null) : Signal;

[IntoChat.Signal("linear.comment.added")]
internal sealed record LinearCommentAdded(string Identifier, string CommentId, string? Author = null, string? Url = null) : Signal;

[IntoChat.Signal("behavior.agent-request-routed")]
internal sealed record AgentRequestRouted(string ConversationId, string EntryId, string TargetHandle, string Text) : Signal;

[IntoChat.Signal("chat.post-note")]
internal sealed record PostChatNote(string ConversationId, string Text, string? IdempotencyKey = null) : Signal;
