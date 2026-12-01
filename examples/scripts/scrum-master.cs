#:project ../../src/IntoChat.OS.Cli/IntoChat.OS.Cli.csproj
#:project ../../src/Modules/Plugins/Contracts/IntoChat.OS.Modules.Plugins.Contracts.csproj
#:project ../../src/Modules/Infrastructure/IntoChat.OS.Modules.Infrastructure.csproj
#:property PublishAot=false
using System.Text;
using IntoChat.OS.Cli;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.RelateDb;

// Scrum Master skill: keeps Linear issues and [:BLOCKS] relationships synced into RelateDB (Cypher 25),
// and answers voice/chat sprint & blocker questions with live graph context + Linear MCP tools.
var model = Environment.GetEnvironmentVariable("SCRUM_MODEL"); // null = brain's default model
using var brain = new Brain("scrum-master");
var graph = brain.Get<IRelateGraph>();

await foreach (var e in brain.On(typeof(LinearIssueChanged), typeof(LinearCommentAdded), typeof(UserMessageReceived)))
{
    switch (e.Signal)
    {
        case LinearIssueChanged issue:
            await SyncIssueAsync(graph, issue);
            Console.WriteLine($"synced issue {issue.Identifier} ({issue.Action})");
            break;

        case LinearCommentAdded comment:
            await SyncCommentAsync(graph, comment);
            Console.WriteLine($"synced comment {comment.CommentId} on {comment.Identifier}");
            break;

        case UserMessageReceived msg when IsAddressedToScrumMaster(msg):
            var context = await BuildGraphContextAsync(graph);
            var reply = await brain.Get<IAgentAsk>($"scrum-{msg.Id.Value}-{msg.Entry.Value}")
                .Ask(
                    "You are a concise, practical Scrum Master. Answer sprint and blocker questions using the Linear issue graph below. Use Linear MCP tools if additional live details or updates are needed.",
                    $"User message:\n{msg.Text}\n\nLinear issue graph:\n{context}",
                    model,
                    toolSources: ["connection/mcp/linear"]);

            var conversation = brain.Get<IConversation>(IConversation.KeyOf(msg.Id));
            if (!string.IsNullOrWhiteSpace(msg.RunId))
            {
                await conversation.ReplyTurn(msg.RunId, reply, agentId: "scrum-master");
            }
            else
            {
                await conversation.Post(reply, $"scrum-{msg.Entry.Value}");
            }
            Console.WriteLine($"replied to {msg.Id.Value}/{msg.Entry.Value}");
            break;
    }
}

static bool IsAddressedToScrumMaster(UserMessageReceived msg)
{
    if (string.Equals(msg.TargetAgentId, "scrum-master", StringComparison.OrdinalIgnoreCase))
    {
        return true;
    }

    var text = msg.Text;
    return !string.IsNullOrWhiteSpace(text)
        && (text.Contains("@scrum", StringComparison.OrdinalIgnoreCase)
            || text.Contains("scrum", StringComparison.OrdinalIgnoreCase)
            || text.Contains("blocker", StringComparison.OrdinalIgnoreCase)
            || text.Contains("blocked", StringComparison.OrdinalIgnoreCase)
            || text.Contains("sprint", StringComparison.OrdinalIgnoreCase));
}

static async Task SyncIssueAsync(IRelateGraph graph, LinearIssueChanged issue)
{
    if (string.IsNullOrWhiteSpace(issue.Identifier)) { return; }

    if (string.Equals(issue.Action, "remove", StringComparison.OrdinalIgnoreCase))
    {
        await graph.QueryAsync(
            "MATCH (i:Issue {identifier: $identifier}) DETACH DELETE i",
            new Dictionary<string, object?> { ["identifier"] = issue.Identifier });
        return;
    }

    await graph.QueryAsync(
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
            ["state"] = issue.State ?? "",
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
            await graph.QueryAsync(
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
            await graph.QueryAsync(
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

    await graph.QueryAsync(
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
    var blockers = await graph.QueryAsync(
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

    var issues = await graph.QueryAsync(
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
