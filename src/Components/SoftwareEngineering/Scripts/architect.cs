using System.Text.Json;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.SoftwareEngineering.Contracts;

const string schema = """{"type":"object","properties":{"ownedPaths":{"type":"array","items":{"type":"string"}},"dependsOn":{"type":"array","items":{"type":"string"}},"mermaid":{"type":"string"},"specMarkdown":{"type":"string"},"featureSkeleton":{"type":"string"},"components":{"type":"array","items":{"type":"object","properties":{"id":{"type":"string"},"label":{"type":"string"},"color":{"type":"string"}}}},"edges":{"type":"array","items":{"type":"object","properties":{"from":{"type":"string"},"to":{"type":"string"},"label":{"type":"string"}}}}}}""";
string[] warmColors = ["#C96442", "#D97706", "#3D7A5A"];

await foreach (var ev in Brain.On<StoryRefinementRequested>(ct: ct))
{
    var req = ev.Signal;
    var devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(req.DevBoxId);
    await Brain.Get<IDevBox>(devBoxId).EnsureReady(ct: ct);

    var roslyn = Brain.Get<IRoslynSolution>(DevBoxKeyCodec.SubTwinKey(devBoxId));
    var roslynInfo = "greenfield";
    try
    {
        var rState = await roslyn.State(ct);
        var hits = await roslyn.SearchSymbols("Program", 12, ct);
        roslynInfo = $"{rState.SolutionOrProjectPath ?? "active"} ({rState.ProjectCount} projects, {hits.Length} symbols)";
    }
    catch (InvalidOperationException) { roslynInfo = "greenfield"; }

    var pack = await Brain.Get<IMemory>(IMemory.DefaultKey).RecallPack(req.Goal, SweExperienceDefaults.MemoryScope, 6);
    var rules = string.Join("; ", pack.OwnerRules.Select(static r => r.Body).Where(static b => !string.IsNullOrWhiteSpace(b)));
    var issue = Brain.Get<ILinearIssue>(req.LinearIssueId);
    var issueState = await issue.State(ct);
    var projectSlug = !string.IsNullOrWhiteSpace(req.ProjectSlug) ? req.ProjectSlug.Trim().ToLowerInvariant() : issueState.Project ?? "swe-feature";
    var milestoneSlug = !string.IsNullOrWhiteSpace(req.MilestoneSlug) ? req.MilestoneSlug.Trim() : issueState.Milestone ?? $"{projectSlug}-mvp";

    var raw = await Brain.Get<ILLM>(ILLM.DefaultKey).ClassifyJson($"Issue: {req.LinearIssueId}\nTitle: {issueState.Title}\nGoal: {req.Goal}\nBlockedBy: {string.Join(",", issueState.BlockedBy)}\nRules: {rules}\nRoslyn: {roslynInfo}", schema, "Synthesize 5-Pillar specMarkdown, Gherkin featureSkeleton, disjoint ownedPaths, dependsOn, mermaid, components (#C96442/#D97706/#3D7A5A), and edges.", cancellationToken: ct);
    var js = (raw ?? "{}").Trim(); var ja = js.IndexOf('{'); var jb = js.LastIndexOf('}');
    using var doc = JsonDocument.Parse(ja >= 0 && jb >= ja ? js[ja..(jb + 1)] : "{}");
    var root = doc.RootElement;

    var ownedPaths = ReadStrings(root, "ownedPaths");
    if (ownedPaths.Length == 0) { ownedPaths = [$"src/{req.LinearIssueId}/"]; }
    var deps = ReadStrings(root, "dependsOn").Concat(issueState.BlockedBy).Where(static d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    var mermaid = root.TryGetProperty("mermaid", out var mp) && !string.IsNullOrWhiteSpace(mp.GetString()) ? mp.GetString()! : "flowchart LR\n  Core --> Tests";
    var feature = root.TryGetProperty("featureSkeleton", out var fp) && !string.IsNullOrWhiteSpace(fp.GetString()) ? fp.GetString()! : $"Feature: {req.LinearIssueId}\n  Scenario: Verify\n    Then it passes";
    var spec = root.TryGetProperty("specMarkdown", out var sp) && !string.IsNullOrWhiteSpace(sp.GetString()) ? sp.GetString()! : $"# {req.LinearIssueId}\nPillar 1..5\nOwnedPaths: {string.Join(", ", ownedPaths)}\n```gherkin\n{feature}\n```";

    var canvas = Brain.Get<IMarkdrawCanvas>(SweExperienceDefaults.StandaloneCanvasKey);
    await canvas.Dispatch(new Command(".", "control.clear"));
    if (root.TryGetProperty("components", out var comps) && comps.ValueKind == JsonValueKind.Array && comps.GetArrayLength() > 0)
    {
        var idx = 0;
        foreach (var c in comps.EnumerateArray())
        {
            var id = c.TryGetProperty("id", out var idp) ? idp.GetString() ?? $"c{idx}" : $"c{idx}";
            var label = c.TryGetProperty("label", out var lp) ? lp.GetString() ?? id : id;
            var color = c.TryGetProperty("color", out var cp) && !string.IsNullOrWhiteSpace(cp.GetString()) ? cp.GetString() : warmColors[idx % warmColors.Length];
            await canvas.Dispatch(new Command(".", "control.addNode", JsonSerializer.SerializeToElement(new AddNode(id, "rect", label, 60 + (idx % 3) * 230, 60 + (idx / 3) * 120, 190, 72, color), JsonSerializerOptions.Web)));
            idx++;
        }
        if (root.TryGetProperty("edges", out var edges) && edges.ValueKind == JsonValueKind.Array)
        {
            var eIdx = 0;
            foreach (var e in edges.EnumerateArray())
            {
                var from = e.TryGetProperty("from", out var fp2) ? fp2.GetString() ?? "" : "";
                var to = e.TryGetProperty("to", out var tp2) ? tp2.GetString() ?? "" : "";
                if (from.Length > 0 && to.Length > 0) { await canvas.Dispatch(new Command(".", "control.connectEdge", JsonSerializer.SerializeToElement(new ConnectEdge($"e{++eIdx}", from, to, e.TryGetProperty("label", out var elp) ? elp.GetString() : null, true), JsonSerializerOptions.Web))); }
            }
        }
    }
    else { await canvas.Dispatch(new Command(".", "control.importMermaid", JsonSerializer.SerializeToElement(new ImportMermaid(mermaid), JsonSerializerOptions.Web))); }

    await issue.UpdateSpec(description: spec, addBlockedBy: deps, ct: ct);
    await issue.Transition("Todo", ct);

    var graph = Brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
    await graph.UpsertNodeAsync("Area", "name", SweExperienceDefaults.DefaultAreaName, ct: ct);
    await graph.UpsertNodeAsync("Project", "slug", projectSlug, ct: ct);
    await graph.UpsertRelationshipAsync("Area", "name", SweExperienceDefaults.DefaultAreaName, "HAS_PROJECT", "Project", "slug", projectSlug, ct: ct);
    await graph.UpsertNodeAsync("Milestone", "slug", milestoneSlug, new Dictionary<string, object?> { ["project"] = projectSlug }, ct: ct);
    await graph.UpsertRelationshipAsync("Project", "slug", projectSlug, "HAS_MILESTONE", "Milestone", "slug", milestoneSlug, ct: ct);
    await graph.UpsertNodeAsync("Issue", "id", req.LinearIssueId, new Dictionary<string, object?> { ["status"] = "Todo", ["milestoneSlug"] = milestoneSlug, ["ownedPathsCsv"] = string.Join('|', ownedPaths), ["devBoxId"] = devBoxId }, ct: ct);
    await graph.UpsertRelationshipAsync("Milestone", "slug", milestoneSlug, "HAS_ISSUE", "Issue", "id", req.LinearIssueId, ct: ct);
    foreach (var dep in deps)
    {
        await graph.UpsertRelationshipAsync("Issue", "id", req.LinearIssueId, "DEPENDS_ON", "Issue", "id", dep, ct: ct);
        await graph.UpsertRelationshipAsync("Issue", "id", dep, "BLOCKS", "Issue", "id", req.LinearIssueId, ct: ct);
    }

    await Brain.Publish(new IssueRefined(req.LinearIssueId, milestoneSlug, ownedPaths, deps, devBoxId, mermaid, spec, feature), ct);
}

static string[] ReadStrings(JsonElement root, string name)
    => root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array
        ? p.EnumerateArray().Select(static x => x.GetString() ?? "").Where(static s => !string.IsNullOrWhiteSpace(s)).ToArray()
        : [];
