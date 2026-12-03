public sealed class SweIntakeBehavior : IBehaviorScript
{
    public async Task RunAsync(IBrain brain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var processedEntries = new HashSet<string>(StringComparer.Ordinal);

        await foreach (var ev in brain.On<IntoChat.OS.Modules.Flutter.Conversations.ExperienceRequestRouted>(ct: ct))
        {
            var routed = ev.Signal;
            var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
            if (target is not ("software-engineering" or "into-chat/software-engineering" or "swe" or "swe-intake" or "architect"))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(routed.EntryId.Value)
                && !processedEntries.Add($"{routed.Id.Value}:{routed.EntryId.Value}"))
            {
                continue;
            }

            var goal = string.IsNullOrWhiteSpace(routed.Text) ? string.Empty : routed.Text.Trim();
            var conversationKey = IntoChat.OS.Modules.Flutter.Conversations.IConversation.KeyOf(routed.Id);
            var conversation = brain.Get<IntoChat.OS.Modules.Flutter.Conversations.IConversation>(conversationKey);

            // 1. Preference learning: persist standing owner rules in scoped memory.
            if (TryExtractStandingRule(goal, out var ruleText))
            {
                try
                {
                    var memory = brain.Get<IntoChat.OS.Modules.AI.Memory.IMemory>(
                        IntoChat.OS.Modules.AI.Memory.IMemory.DefaultKey);
                    await memory.RememberRule(
                        "swe-owner-rule",
                        ruleText,
                        IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.MemoryScope,
                        importance: 9);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    System.Diagnostics.Trace.TraceInformation(ex.Message);
                }

                await conversation.PostReply(
                    "architect",
                    $"Stored standing engineering rule in `{IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.MemoryScope}`: \"{ruleText}\".",
                    ct: ct);
                continue;
            }

            // 2. Context hydration: Memory + RelateDB + DevBox + Roslyn.
            IntoChat.OS.Modules.AI.Memory.MemoryRecallPack? recallPack = null;
            try
            {
                var memory = brain.Get<IntoChat.OS.Modules.AI.Memory.IMemory>(
                    IntoChat.OS.Modules.AI.Memory.IMemory.DefaultKey);
                recallPack = await memory.RecallPack(
                    string.IsNullOrWhiteSpace(goal) ? "software engineering" : goal,
                    IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.MemoryScope,
                    limit: 8);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            string graphContext = string.Empty;
            try
            {
                var graph = brain.Get<IntoChat.OS.Modules.RelateDb.IRelateGraph>(
                    IntoChat.OS.Modules.RelateDb.IRelateGraph.DefaultKey);
                var existing = await graph.QueryRead(
                    "MATCH (p:Project)-[:HAS_MILESTONE]->(m:Milestone) RETURN p.slug AS project, m.slug AS milestone LIMIT 5",
                    ct: ct);
                if (existing.Succeeded && existing.Rows.Count > 0)
                {
                    var pairs = existing.Rows
                        .Select(r => $"{(r.TryGetValue("project", out var p) ? p : null)}/{(r.TryGetValue("milestone", out var m) ? m : null)}")
                        .Where(s => !string.IsNullOrWhiteSpace(s));
                    graphContext = string.Join(", ", pairs);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            var devBoxId = ResolveDevBoxId(goal);
            var workspaceRoot = ExtractWorkspaceRoot(goal);
            try
            {
                var devBox = brain.Get<IntoChat.OS.Modules.Apps.DevBox.IDevBox>(
                    IntoChat.OS.Modules.Apps.DevBox.DevBoxKeyCodec.NormalizeDevBoxKey(devBoxId));
                if (!string.IsNullOrWhiteSpace(workspaceRoot))
                {
                    await devBox.EnsureReady(
                        new IntoChat.OS.Modules.Apps.DevBox.DevBoxSpec(
                            WorkspaceRoot: workspaceRoot,
                            DefaultBranch: "main"),
                        ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            IntoChat.OS.Modules.Apps.DevBox.DevBoxRoslynState? roslynState = null;
            try
            {
                var roslyn = brain.Get<IntoChat.OS.Modules.Apps.DevBox.IRoslynSolution>(
                    IntoChat.OS.Modules.Apps.DevBox.DevBoxKeyCodec.SubTwinKey(devBoxId));
                roslynState = await roslyn.State(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            // 3. Sufficiency Gate: Ambiguous vs Instant vs Planned.
            if (IsAmbiguousRequest(goal))
            {
                Node choiceCard = new ChoiceCardNode(
                    Id: "swe-clarify-scope",
                    Question: "Which delivery scope should @architect plan for this request?",
                    Options:
                    [
                        new ChoiceOptionNode(
                            "Quick targeted change",
                            "Modify 1-2 existing files directly via instant delivery."),
                        new ChoiceOptionNode(
                            "Full planned milestone",
                            "Decompose into backlog stories, 5-pillar specs, Markdraw diagram, and Reqnroll BDD verification."),
                    ]);
                var cardJson = System.Text.Json.JsonSerializer.Serialize(
                    choiceCard,
                    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                var card = new IntoChat.OS.Modules.Flutter.Conversations.UiCardPayload(
                    "choiceCard",
                    "Clarify Scope",
                    cardJson);

                await conversation.PostReply(
                    "architect",
                    "Before planning, please clarify 1-2 scope choices:",
                    cards: [card],
                    ct: ct);
                continue;
            }

            var ownerRulesSummary = FormatOwnerRules(recallPack);
            var enrichedGoal = BuildEnrichedGoal(goal, ownerRulesSummary, roslynState, graphContext);

            if (await IsInstantDeliveryAsync(brain, goal, ct))
            {
                await conversation.PostReply(
                    "ino",
                    $"Routing small targeted change (`<= 2` files) on DevBox `{devBoxId}` to instant delivery.",
                    ct: ct);

                await brain.Publish(
                    new IntoChat.SoftwareEngineering.Contracts.InstantDeliveryRequested(
                        routed.Id.Value,
                        devBoxId,
                        enrichedGoal),
                    ct);
                continue;
            }

            // 4. Planned Delivery: Project -> Milestone -> Backlog Stories -> StoryRefinementRequested.
            var (appTitle, projectSlug, milestoneSlug) = DeriveProjectAndMilestone(goal);
            try
            {
                var project = brain.Get<IntoChat.OS.Modules.Linear.ILinearProject>(projectSlug);
                await project.EnsureMilestone(milestoneSlug, goal, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            var team = brain.Get<IntoChat.OS.Modules.Linear.ILinearTeam>(
                IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.DefaultLinearTeam);

            var storyBlueprints = BuildStoryBlueprints(goal, appTitle);
            var createdStories = new List<(string Identifier, string Role, string Description, string[] DependsOn)>();

            for (var i = 0; i < storyBlueprints.Count; i++)
            {
                var blueprint = storyBlueprints[i];
                var depIds = blueprint.DependsOnIndices
                    .Where(idx => idx >= 0 && idx < createdStories.Count)
                    .Select(idx => createdStories[idx].Identifier)
                    .ToArray();

                var initialDescription = string.IsNullOrWhiteSpace(ownerRulesSummary)
                    ? $"{blueprint.Description}\n\nGoal: {goal}"
                    : $"{blueprint.Description}\n\nGoal: {goal}\nOwner Rules: {ownerRulesSummary}";

                var created = await team.CreateIssue(
                    title: blueprint.Title,
                    description: initialDescription,
                    project: projectSlug,
                    milestone: milestoneSlug,
                    priority: 2,
                    labels: ["swe", blueprint.RoleLabel],
                    ct: ct);

                try
                {
                    var issueTwin = brain.Get<IntoChat.OS.Modules.Linear.ILinearIssue>(created.Identifier);
                    await issueTwin.Transition("Backlog", ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    System.Diagnostics.Trace.TraceInformation(ex.Message);
                }

                createdStories.Add((created.Identifier, blueprint.RoleLabel, blueprint.Description, depIds));
            }

            var issueList = string.Join(", ", createdStories.Select(s => s.Identifier));
            await conversation.PostReply(
                "architect",
                $"Planned `{projectSlug}` milestone `{milestoneSlug}` in Backlog ({createdStories.Count} stories: {issueList}). [Open Board] Dispatching stories to @architect for 5-pillar refinement.",
                ct: ct);

            for (var i = 0; i < createdStories.Count; i++)
            {
                var story = createdStories[i];
                var depTag = story.DependsOn.Length > 0
                    ? $" [DependsOn:{string.Join(",", story.DependsOn)}]"
                    : string.Empty;
                var storyGoal = $"[Story {i + 1}/{createdStories.Count}][Role:{story.Role}][App:{appTitle}]{depTag} {story.Description} | Request: {enrichedGoal}";

                await brain.Publish(
                    new IntoChat.SoftwareEngineering.Contracts.StoryRefinementRequested(
                        LinearIssueId: story.Identifier,
                        DevBoxId: devBoxId,
                        Goal: storyGoal,
                        MilestoneSlug: milestoneSlug,
                        ProjectSlug: projectSlug,
                        ConversationId: routed.Id.Value),
                    ct);
            }
        }
    }

    private static bool TryExtractStandingRule(string goal, out string ruleText)
    {
        ruleText = string.Empty;
        if (string.IsNullOrWhiteSpace(goal))
        {
            return false;
        }

        string[] prefixes = ["Remember rule:", "Standing rule:", "Preference:", "Remember:"];
        foreach (var prefix in prefixes)
        {
            if (goal.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var body = goal[prefix.Length..].Trim();
                if (body.Length > 0)
                {
                    ruleText = body;
                    return true;
                }
            }
        }

        if (goal.StartsWith("Always ", StringComparison.OrdinalIgnoreCase)
            || goal.StartsWith("Never ", StringComparison.OrdinalIgnoreCase))
        {
            ruleText = goal.Trim();
            return true;
        }

        return false;
    }

    private static string ResolveDevBoxId(string goal)
    {
        if (goal.Contains("cloud devbox", StringComparison.OrdinalIgnoreCase)
            || goal.Contains("browser devbox", StringComparison.OrdinalIgnoreCase))
        {
            return "cloud";
        }

        return IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.DefaultDevBoxKey;
    }

    private static string? ExtractWorkspaceRoot(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal))
        {
            return null;
        }

        var quotedMatch = System.Text.RegularExpressions.Regex.Match(
            goal,
            @"""(?<path>(?:[A-Za-z]:\\|/(?:workspace|work|repos|src|tmp|var)/)[^""]+)""",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (quotedMatch.Success)
        {
            return quotedMatch.Groups["path"].Value.Trim();
        }

        var winMatch = System.Text.RegularExpressions.Regex.Match(
            goal,
            @"(?<path>[A-Za-z]:\\[^\s,;""'`]+)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (winMatch.Success)
        {
            return winMatch.Groups["path"].Value.TrimEnd('.', ')', ']');
        }

        var unixMatch = System.Text.RegularExpressions.Regex.Match(
            goal,
            @"(?<path>/(?:workspace|work|repos|src|tmp|var)/[^\s,;""'`]+)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (unixMatch.Success)
        {
            return unixMatch.Groups["path"].Value.TrimEnd('.', ')', ']');
        }

        return null;
    }

    private static bool IsAmbiguousRequest(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal) || goal.Length < 12)
        {
            return true;
        }

        return goal.Contains("[ambiguous]", StringComparison.OrdinalIgnoreCase)
            || goal.Contains("ask me options first", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> IsInstantDeliveryAsync(IBrain brain, string goal, CancellationToken ct)
    {
        if (IsMultiServiceOrPlannedGoal(goal))
        {
            return false;
        }

        string[] instantKeywords =
        [
            "fix typo",
            "typo",
            "single file",
            "one file",
            "two files",
            "quick fix",
            "hotfix",
            "small fix",
            "rename",
        ];
        if (instantKeywords.Any(k => goal.Contains(k, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var fileMatches = System.Text.RegularExpressions.Regex.Matches(
            goal,
            @"\b[\w./\\-]+\.(?:cs|md|json|txt|razor|dart)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (fileMatches.Count is >= 1 and <= 2)
        {
            return true;
        }

        // Borderline fallback: optionally consult ILLM when configured.
        try
        {
            var llm = brain.Get<IntoChat.OS.Modules.AI.Models.ILLM>(
                IntoChat.OS.Modules.AI.Models.ILLM.DefaultKey);
            var raw = await llm.ClassifyJson(
                $"Classify whether this engineering request is a small <=2 file instant change or requires planned multi-story architecture: \"{goal}\"",
                "{\"type\":\"object\",\"properties\":{\"instant\":{\"type\":\"boolean\"}}}",
                "Reply only with JSON.",
                cancellationToken: ct);
            if (!string.IsNullOrWhiteSpace(raw) && raw.Contains("\"instant\":true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation(ex.Message);
        }

        return false;
    }

    private static bool IsMultiServiceOrPlannedGoal(string goal)
    {
        string[] largeIndicators =
        [
            "aspire",
            ".net aspire",
            "apphost",
            "api + web",
            "api and web",
            "frontend",
            "backend",
            "milestone",
            "multi-project",
            "new app",
            "full app",
            "web app",
            "weathernews",
            "bdd",
            "reqnroll",
        ];
        return largeIndicators.Any(k => goal.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatOwnerRules(IntoChat.OS.Modules.AI.Memory.MemoryRecallPack? pack)
    {
        if (pack is null)
        {
            return string.Empty;
        }

        var rules = pack.OwnerRules
            .Select(r => r.Body?.Trim())
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return rules.Length == 0 ? string.Empty : string.Join("; ", rules);
    }

    private static string BuildEnrichedGoal(
        string goal,
        string ownerRulesSummary,
        IntoChat.OS.Modules.Apps.DevBox.DevBoxRoslynState? roslynState,
        string graphContext)
    {
        var parts = new List<string> { goal };
        if (!string.IsNullOrWhiteSpace(ownerRulesSummary))
        {
            parts.Add($"OwnerRules=[{ownerRulesSummary}]");
        }

        if (roslynState is { Ready: true })
        {
            parts.Add($"Solution=[{roslynState.SolutionOrProjectPath ?? "loaded"}: {roslynState.ProjectCount} projects, {roslynState.DocumentCount} docs]");
        }

        if (!string.IsNullOrWhiteSpace(graphContext))
        {
            parts.Add($"ActiveGraph=[{graphContext}]");
        }

        return string.Join(" | ", parts);
    }

    private static (string AppTitle, string ProjectSlug, string MilestoneSlug) DeriveProjectAndMilestone(string goal)
    {
        var pathRoot = ExtractWorkspaceRoot(goal);
        string? rawName = null;
        if (!string.IsNullOrWhiteSpace(pathRoot))
        {
            var normalized = pathRoot.Replace('\\', '/').TrimEnd('/');
            var lastSlash = normalized.LastIndexOf('/');
            rawName = lastSlash >= 0 ? normalized[(lastSlash + 1)..] : normalized;
        }

        if (string.IsNullOrWhiteSpace(rawName))
        {
            var namedMatch = System.Text.RegularExpressions.Regex.Match(
                goal,
                @"\b(?:called|named|app|project|build|create)\s+(?<name>[A-Z][A-Za-z0-9]{2,32})\b",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (namedMatch.Success)
            {
                var candidate = namedMatch.Groups["name"].Value;
                if (candidate is not ("Build" or "Create" or "New" or "Full" or "With" or "Using"))
                {
                    rawName = candidate;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(rawName) && goal.Contains("weathernews", StringComparison.OrdinalIgnoreCase))
        {
            rawName = "WeatherNews";
        }

        rawName ??= "SweFeature";
        var appTitle = ToPascalWord(rawName);
        var slug = Slugify(appTitle);
        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = "swe-feature";
        }

        var milestoneSuffix = string.Equals(ResolveDevBoxId(goal), "cloud", StringComparison.OrdinalIgnoreCase)
            ? "cloud-mvp"
            : "mvp";
        return (appTitle, slug, $"{slug}-{milestoneSuffix}");
    }

    private static List<StoryBlueprint> BuildStoryBlueprints(string goal, string appTitle)
    {
        if (IsMultiServiceOrPlannedGoal(goal))
        {
            return
            [
                new StoryBlueprint(
                    $"{appTitle}: AppHost, ServiceDefaults & Backend API",
                    "backend-api",
                    $"Scaffold and implement {appTitle}.AppHost, {appTitle}.ServiceDefaults, {appTitle}.Api, and {appTitle}.slnx with OTel instrumentation.",
                    []),
                new StoryBlueprint(
                    $"{appTitle}: Web Frontend & API Client",
                    "frontend-web",
                    $"Implement {appTitle}.Web frontend views, typed API client, and responsive UI integration.",
                    []),
                new StoryBlueprint(
                    $"{appTitle}: Reqnroll BDD Specs & Telemetry Tests",
                    "qa-bdd",
                    $"Author and execute Reqnroll BDD specs and Aspire OpenTelemetry verification in {appTitle}.Tests.",
                    [0, 1]),
            ];
        }

        return
        [
            new StoryBlueprint(
                $"{appTitle}: Core Domain & Service Implementation",
                "core-impl",
                $"Implement core domain logic, contracts, and service endpoints for {appTitle}.",
                []),
            new StoryBlueprint(
                $"{appTitle}: Reqnroll BDD & Integration Verification",
                "qa-bdd",
                $"Verify {appTitle} behavior with Reqnroll BDD scenarios and zero-error telemetry checks.",
                [0]),
        ];
    }

    private static string ToPascalWord(string raw)
    {
        var tokens = System.Text.RegularExpressions.Regex.Matches(raw, @"[A-Za-z0-9]+")
            .Select(m => m.Value)
            .Where(v => v.Length > 0)
            .ToArray();
        if (tokens.Length == 0)
        {
            return "SweFeature";
        }

        return string.Concat(tokens.Select(t => char.ToUpperInvariant(t[0]) + t[1..]));
    }

    private static string Slugify(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length);
        var lastDash = false;
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }

        return sb.ToString().Trim('-');
    }

    private sealed record StoryBlueprint(
        string Title,
        string RoleLabel,
        string Description,
        int[] DependsOnIndices);
}
