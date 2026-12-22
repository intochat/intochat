using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Passenger;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.SoftwareEngineering.Contracts;

const string schema = """{"type":"object","properties":{"ownedPaths":{"type":"array","items":{"type":"string"}},"dependsOn":{"type":"array","items":{"type":"string"}},"mermaid":{"type":"string"},"specMarkdown":{"type":"string"},"featureSkeleton":{"type":"string"}}}""";

await foreach (var ev in Brain.On<StoryRefinementRequested>(ct: ct))
{
    var req = ev.Signal;
    var convKey = string.IsNullOrWhiteSpace(req.ConversationId) ? IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main")) : (req.ConversationId.IndexOf('/') is var sl && sl >= 0 ? req.ConversationId : IConversation.KeyOf(IntoChat.OS.ConversationId.Parse(req.ConversationId)));
    var runId = OrchestrationId.From("swe:architect", req.LinearIssueId);
    var orch = Brain.Get<IOrchestrator>(runId);
    await orch.Start("swe:architect", req.LinearIssueId, $"Refine {req.LinearIssueId}", convKey, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"Refine {req.LinearIssueId}", TotalSteps: 2)], ct: ct);

    var devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(req.DevBoxId);
    var devBoxInfo = await Brain.Get<IDevBox>(devBoxId).EnsureReady(ct: ct);

    var passengerInfo = "greenfield";
    try
    {
        var ide = Brain.Get<IPassengerIde>();
        var session = await ide.Open(devBoxInfo.WorkspaceRoot, ct);
        var wsRes = await ide.RunTool("workspace", "{}", ct);
        passengerInfo = wsRes.IsError ? $"{session.WorkspacePath} ({session.ToolCount} tools)" : wsRes.Text;
    }
    catch (Exception error) when (error is not OperationCanceledException) { passengerInfo = "greenfield"; }

    var pack = await Brain.Get<IMemory>(IMemory.DefaultKey).RecallPack(req.Goal, SweExperienceDefaults.MemoryScope, 6);
    var rules = string.Join("; ", pack.OwnerRules.Select(static r => r.Body).Where(static b => !string.IsNullOrWhiteSpace(b)));
    try
    {
        var resonance = await Brain.Get<IResonanceField>(IResonanceField.DefaultKey)
            .EvaluateTurn($"Architect reuse-first refinement for {req.LinearIssueId}: {req.Goal}", "swe-architect", "swe/architect", ct);
        if (!string.IsNullOrWhiteSpace(resonance.ResonantTopologyBlock))
        {
            rules = $"{rules}; {resonance.ResonantTopologyBlock}";
        }
    }
    catch (InvalidOperationException error) { System.Diagnostics.Trace.TraceWarning($"Resonance optional: {error.Message}"); }

    var issue = Brain.Get<ILinearIssue>(req.LinearIssueId);
    var issueState = await issue.State(ct);
    var projectSlug = !string.IsNullOrWhiteSpace(req.ProjectSlug) ? req.ProjectSlug.Trim().ToLowerInvariant() : issueState.Project ?? "swe-feature";
    var milestoneSlug = !string.IsNullOrWhiteSpace(req.MilestoneSlug) ? req.MilestoneSlug.Trim() : issueState.Milestone ?? $"{projectSlug}-mvp";

    var raw = await Brain.Get<ILLM>(ILLM.DefaultKey).ClassifyJson($"Issue: {req.LinearIssueId}\nTitle: {issueState.Title}\nGoal: {req.Goal}\nBlockedBy: {string.Join(",", issueState.BlockedBy)}\nRules: {rules}\nWorkspace: {passengerInfo}", schema, "Synthesize 5-Pillar specMarkdown, Gherkin featureSkeleton, disjoint ownedPaths, dependsOn, and mermaid diagram.", cancellationToken: ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 1), ct);

    var js = (raw ?? "{}").Trim(); var ja = js.IndexOf('{'); var jb = js.LastIndexOf('}');
    using var doc = JsonDocument.Parse(ja >= 0 && jb >= ja ? js[ja..(jb + 1)] : "{}");
    var root = doc.RootElement;

    var ownedPaths = ReadStrings(root, "ownedPaths");
    if (ownedPaths.Length == 0) { ownedPaths = [$"src/{req.LinearIssueId}/"]; }
    var deps = ReadStrings(root, "dependsOn").Concat(issueState.BlockedBy).Where(static d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    var mermaid = root.TryGetProperty("mermaid", out var mp) && !string.IsNullOrWhiteSpace(mp.GetString()) ? mp.GetString()! : "flowchart LR\n  Core --> Tests";
    var feature = root.TryGetProperty("featureSkeleton", out var fp) && !string.IsNullOrWhiteSpace(fp.GetString()) ? fp.GetString()! : $"Feature: {req.LinearIssueId}\n  Scenario: Verify\n    Then it passes";
    var spec = root.TryGetProperty("specMarkdown", out var sp) && !string.IsNullOrWhiteSpace(sp.GetString()) ? sp.GetString()! : $"# {req.LinearIssueId}\nPillar 1..5\nOwnedPaths: {string.Join(", ", ownedPaths)}\n```gherkin\n{feature}\n```";

    try
    {
        var files = Brain.Get<IWorkspaceFiles>(WorkspaceFilesDefaults.Key);
        _ = await files.Write($"/work/specs/{req.LinearIssueId}.md", Encoding.UTF8.GetBytes(spec));
        _ = await files.Write($"/work/arch/{milestoneSlug}.markdraw", Encoding.UTF8.GetBytes($"# {milestoneSlug}\n```mermaid\n{mermaid}\n```"));
    }
    catch (InvalidOperationException error) { System.Diagnostics.Trace.TraceWarning($"Workspace files optional: {error.Message}"); }

    await issue.UpdateSpec(description: spec, addBlockedBy: deps, ct: ct);
    await issue.Transition("Todo", ct);

    var graph = Brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
    await graph.UpsertNodeAsync("Area", "name", SweExperienceDefaults.DefaultAreaName, ct: ct);
    await graph.UpsertNodeAsync("Project", "slug", projectSlug, ct: ct);
    await graph.UpsertRelationshipAsync("Area", "name", SweExperienceDefaults.DefaultAreaName, "HAS_PROJECT", "Project", "slug", projectSlug, ct: ct);
    await graph.UpsertNodeAsync("Milestone", "slug", milestoneSlug, new Dictionary<string, object?> { ["project"] = projectSlug }, ct: ct);
    await graph.UpsertRelationshipAsync("Project", "slug", projectSlug, "HAS_MILESTONE", "Milestone", "slug", milestoneSlug, ct: ct);
    await graph.UpsertNodeAsync("Issue", "id", req.LinearIssueId, new Dictionary<string, object?> { ["status"] = "Todo", ["milestoneSlug"] = milestoneSlug, ["ownedPathsCsv"] = string.Join('|', ownedPaths), ["devBoxId"] = devBoxId, ["specMarkdown"] = spec }, ct: ct);
    await graph.UpsertRelationshipAsync("Milestone", "slug", milestoneSlug, "HAS_ISSUE", "Issue", "id", req.LinearIssueId, ct: ct);
    foreach (var dep in deps)
    {
        await graph.UpsertRelationshipAsync("Issue", "id", req.LinearIssueId, "DEPENDS_ON", "Issue", "id", dep, ct: ct);
        await graph.UpsertRelationshipAsync("Issue", "id", dep, "BLOCKS", "Issue", "id", req.LinearIssueId, ct: ct);
    }

    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2, Summary: $"ownedPaths: {string.Join('|', ownedPaths)}"), ct);
    await Brain.Publish(new IssueRefined(req.LinearIssueId, milestoneSlug, ownedPaths, deps, devBoxId, mermaid, spec, feature), ct);
}

static string[] ReadStrings(JsonElement root, string name)
    => root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array
        ? p.EnumerateArray().Select(static x => x.GetString() ?? "").Where(static s => !string.IsNullOrWhiteSpace(s)).ToArray()
        : [];
