public sealed class SweArchitectBehavior : IBehaviorScript
{
    public async Task RunAsync(IBrain brain, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brain);

        await foreach (var ev in brain.On<IntoChat.SoftwareEngineering.Contracts.StoryRefinementRequested>(ct: ct))
        {
            var req = ev.Signal;

            // 1. Inspect Roslyn solution state & symbols on the target DevBox.
            IntoChat.OS.Modules.Apps.DevBox.DevBoxRoslynState? roslynState = null;
            IntoChat.OS.Modules.Apps.DevBox.DevBoxSymbolHit[] symbolHits = [];
            string roslynSummary = "Roslyn solution not yet initialized (greenfield scaffold).";
            try
            {
                var roslyn = brain.Get<IntoChat.OS.Modules.Apps.DevBox.IRoslynSolution>(
                    IntoChat.OS.Modules.Apps.DevBox.DevBoxKeyCodec.SubTwinKey(req.DevBoxId));
                roslynState = await roslyn.State(ct);
                symbolHits = await roslyn.SearchSymbols(string.Empty, limit: 25, ct: ct);
                if (symbolHits.Length > 0)
                {
                    var sample = symbolHits[0];
                    _ = await roslyn.Outline(sample.RelativePath, ct);
                    _ = await roslyn.CallersOf(sample.SymbolId, limit: 10, ct: ct);
                    var hitNames = string.Join(", ", symbolHits.Take(6).Select(h => h.DisplayName));
                    roslynSummary = $"Solution `{roslynState.SolutionOrProjectPath ?? "active"}` ({roslynState.ProjectCount} projects, {roslynState.DocumentCount} docs); symbols: {hitNames}";
                }
                else if (roslynState.Ready)
                {
                    roslynSummary = $"Solution `{roslynState.SolutionOrProjectPath ?? "active"}` ready ({roslynState.ProjectCount} projects, {roslynState.DocumentCount} docs).";
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            // 2. Recall OwnerRules from scoped memory.
            var ownerRules = new List<string>();
            try
            {
                var memory = brain.Get<IntoChat.OS.Modules.AI.Memory.IMemory>(
                    IntoChat.OS.Modules.AI.Memory.IMemory.DefaultKey);
                var recallPack = await memory.RecallPack(
                    req.Goal,
                    IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.MemoryScope,
                    limit: 8);
                foreach (var note in recallPack.OwnerRules)
                {
                    if (!string.IsNullOrWhiteSpace(note.Body))
                    {
                        ownerRules.Add(note.Body.Trim());
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            if (ownerRules.Count == 0)
            {
                ownerRules.Add("Target .NET 11 with Nullable enabled, ImplicitUsings enabled, and Reqnroll BDD verification.");
            }

            // 3. Read existing Linear issue state if available to merge BlockedBy dependencies.
            IntoChat.OS.Modules.Linear.LinearIssueState? issueState = null;
            var issue = brain.Get<IntoChat.OS.Modules.Linear.ILinearIssue>(req.LinearIssueId);
            try
            {
                issueState = await issue.State(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            var projectSlug = ResolveProjectSlug(req, issueState);
            var milestoneSlug = !string.IsNullOrWhiteSpace(req.MilestoneSlug)
                ? req.MilestoneSlug.Trim()
                : !string.IsNullOrWhiteSpace(issueState?.Milestone)
                    ? issueState.Milestone.Trim()
                    : $"{projectSlug}-mvp";
            var appPrefix = ResolveAppPrefix(req.Goal, projectSlug);
            var storyRole = ClassifyStoryRole(req.Goal, issueState?.Title);
            var dependsOn = ExtractDependencies(req.Goal, issueState?.BlockedBy);
            var ownedPaths = ComputeDisjointOwnedPaths(appPrefix, storyRole, req.LinearIssueId);

            // 4. Generate valid Mermaid flowchart LR architecture diagram & push to MarkdrawCanvas.
            var mermaid = BuildMermaidArchitecture(appPrefix);
            try
            {
                var canvas = brain.Get<IntoChat.OS.Modules.UI.Controls.IMarkdrawCanvas>(
                    IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.StandaloneCanvasKey);
                await canvas.Dispatch(new DigitalBrain.UI.Command(
                    ".",
                    "control.importMermaid",
                    System.Text.Json.JsonSerializer.SerializeToElement(
                        new DigitalBrain.UI.Commands.ImportMermaid(mermaid),
                        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            // 5. Author 5-Pillar Markdown specification + Reqnroll .feature skeleton.
            var featureSkeleton = BuildFeatureSkeleton(req.LinearIssueId, appPrefix, storyRole, req.Goal);
            var specMarkdown = BuildFivePillarSpec(
                req.LinearIssueId,
                appPrefix,
                storyRole,
                milestoneSlug,
                req.Goal,
                ownedPaths,
                dependsOn,
                ownerRules,
                roslynSummary,
                mermaid,
                featureSkeleton);

            // 6. Persist 5-Pillar spec & dependency edges onto Linear issue and transition to Todo.
            await issue.UpdateSpec(description: specMarkdown, addBlockedBy: dependsOn, ct: ct);
            await issue.Transition("Todo", ct);

            // 7. Sync Area -> Project -> Milestone -> Issue & DEPENDS_ON into RelateDB graph.
            try
            {
                var graph = brain.Get<IntoChat.OS.Modules.RelateDb.IRelateGraph>(
                    IntoChat.OS.Modules.RelateDb.IRelateGraph.DefaultKey);

                await graph.UpsertNodeAsync(
                    "Area",
                    "name",
                    IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.DefaultAreaName,
                    ct: ct);

                await graph.UpsertNodeAsync(
                    "Project",
                    "slug",
                    projectSlug,
                    new Dictionary<string, object?> { ["name"] = appPrefix },
                    ct: ct);

                await graph.UpsertRelationshipAsync(
                    "Area",
                    "name",
                    IntoChat.SoftwareEngineering.Contracts.SweExperienceDefaults.DefaultAreaName,
                    "HAS_PROJECT",
                    "Project",
                    "slug",
                    projectSlug,
                    ct: ct);

                await graph.UpsertNodeAsync(
                    "Milestone",
                    "slug",
                    milestoneSlug,
                    new Dictionary<string, object?> { ["project"] = projectSlug },
                    ct: ct);

                await graph.UpsertRelationshipAsync(
                    "Project",
                    "slug",
                    projectSlug,
                    "HAS_MILESTONE",
                    "Milestone",
                    "slug",
                    milestoneSlug,
                    ct: ct);

                await graph.UpsertNodeAsync(
                    "Issue",
                    "id",
                    req.LinearIssueId,
                    new Dictionary<string, object?>
                    {
                        ["status"] = "Todo",
                        ["milestone"] = milestoneSlug,
                        ["ownedPathsCsv"] = string.Join(",", ownedPaths),
                        ["goal"] = req.Goal,
                    },
                    ct: ct);

                await graph.UpsertRelationshipAsync(
                    "Milestone",
                    "slug",
                    milestoneSlug,
                    "HAS_ISSUE",
                    "Issue",
                    "id",
                    req.LinearIssueId,
                    ct: ct);

                foreach (var depId in dependsOn)
                {
                    await graph.UpsertRelationshipAsync(
                        "Issue",
                        "id",
                        req.LinearIssueId,
                        "DEPENDS_ON",
                        "Issue",
                        "id",
                        depId,
                        ct: ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceInformation(ex.Message);
            }

            // 8. Publish IssueRefined for Scrum Master & Architect Workbench.
            await brain.Publish(
                new IntoChat.SoftwareEngineering.Contracts.IssueRefined(
                    LinearIssueId: req.LinearIssueId,
                    MilestoneSlug: milestoneSlug,
                    OwnedPaths: ownedPaths,
                    DependsOn: dependsOn,
                    DevBoxId: req.DevBoxId,
                    MermaidDiagram: mermaid,
                    SpecMarkdown: specMarkdown,
                    FeatureSkeleton: featureSkeleton),
                ct);
        }
    }

    private static string ResolveProjectSlug(
        IntoChat.SoftwareEngineering.Contracts.StoryRefinementRequested req,
        IntoChat.OS.Modules.Linear.LinearIssueState? issueState)
    {
        if (!string.IsNullOrWhiteSpace(req.ProjectSlug))
        {
            return req.ProjectSlug.Trim().ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(issueState?.Project))
        {
            return issueState.Project.Trim().ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(req.MilestoneSlug))
        {
            var ms = req.MilestoneSlug.Trim().ToLowerInvariant();
            return ms.EndsWith("-mvp", StringComparison.Ordinal) ? ms[..^4] : ms;
        }

        if (req.Goal.Contains("weathernews", StringComparison.OrdinalIgnoreCase))
        {
            return "weathernews";
        }

        return "swe-feature";
    }

    private static string ResolveAppPrefix(string goal, string projectSlug)
    {
        var appTag = System.Text.RegularExpressions.Regex.Match(
            goal,
            @"\[App:(?<app>[A-Za-z0-9]+)\]",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (appTag.Success)
        {
            return appTag.Groups["app"].Value;
        }

        if (goal.Contains("weathernews", StringComparison.OrdinalIgnoreCase)
            || string.Equals(projectSlug, "weathernews", StringComparison.OrdinalIgnoreCase))
        {
            return "WeatherNews";
        }

        var parts = projectSlug.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return "SweFeature";
        }

        return string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    }

    private static string ClassifyStoryRole(string goal, string? issueTitle)
    {
        if (goal.Contains("[Role:qa-bdd]", StringComparison.OrdinalIgnoreCase))
        {
            return "qa-bdd";
        }

        if (goal.Contains("[Role:frontend-web]", StringComparison.OrdinalIgnoreCase))
        {
            return "frontend-web";
        }

        if (goal.Contains("[Role:backend-api]", StringComparison.OrdinalIgnoreCase))
        {
            return "backend-api";
        }

        var combined = $"{goal} {issueTitle}";
        if (combined.Contains("Reqnroll", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BDD", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Telemetry Tests", StringComparison.OrdinalIgnoreCase))
        {
            return "qa-bdd";
        }

        if (combined.Contains("Web Frontend", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Frontend", StringComparison.OrdinalIgnoreCase)
            || combined.Contains(".Web", StringComparison.OrdinalIgnoreCase))
        {
            return "frontend-web";
        }

        if (combined.Contains("AppHost", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("ServiceDefaults", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Backend API", StringComparison.OrdinalIgnoreCase)
            || combined.Contains(".Api", StringComparison.OrdinalIgnoreCase))
        {
            return "backend-api";
        }

        return "core-impl";
    }

    private static string[] ExtractDependencies(string goal, string[]? existingBlockedBy)
    {
        var deps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (existingBlockedBy is not null)
        {
            foreach (var d in existingBlockedBy)
            {
                if (!string.IsNullOrWhiteSpace(d))
                {
                    deps.Add(d.Trim());
                }
            }
        }

        var match = System.Text.RegularExpressions.Regex.Match(
            goal,
            @"\[DependsOn:(?<deps>[^\]]+)\]",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (match.Success)
        {
            foreach (var raw in match.Groups["deps"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                deps.Add(raw);
            }
        }

        return [.. deps.Order(StringComparer.OrdinalIgnoreCase)];
    }

    private static string[] ComputeDisjointOwnedPaths(string appPrefix, string storyRole, string issueId)
    {
        var safeIssueToken = new string(issueId.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (string.IsNullOrWhiteSpace(safeIssueToken))
        {
            safeIssueToken = "Story";
        }

        return storyRole switch
        {
            "backend-api" =>
            [
                $"{appPrefix}.AppHost/",
                $"{appPrefix}.ServiceDefaults/",
                $"{appPrefix}.Api/",
                $"{appPrefix}.slnx",
                "NuGet.config",
                "global.json",
            ],
            "frontend-web" =>
            [
                $"{appPrefix}.Web/",
            ],
            "qa-bdd" =>
            [
                $"{appPrefix}.Tests/",
            ],
            _ =>
            [
                $"src/{appPrefix}.{safeIssueToken}/",
            ],
        };
    }

    private static string BuildMermaidArchitecture(string appPrefix)
    {
        return string.Join(
            "\n",
            [
                "flowchart LR",
                $"    AppHost[\"{appPrefix}.AppHost (.NET Aspire)\"] --> Api[\"{appPrefix}.Api (REST + OTel)\"]",
                $"    AppHost --> Web[\"{appPrefix}.Web (Frontend UI)\"]",
                $"    Defaults[\"{appPrefix}.ServiceDefaults\"] --> Api",
                "    Defaults --> Web",
                "    Web --> Api",
                $"    Tests[\"{appPrefix}.Tests (Reqnroll BDD)\"] --> Web",
                "    Tests --> Api",
            ]);
    }

    private static string BuildFeatureSkeleton(string issueId, string appPrefix, string storyRole, string goal)
    {
        var cleanGoal = goal.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleanGoal.Length > 140)
        {
            cleanGoal = cleanGoal[..140] + "...";
        }

        return storyRole switch
        {
            "backend-api" => $"""
                Feature: {appPrefix} Backend API & Aspire AppHost ({issueId})
                  Background:
                    Given the {appPrefix} Aspire AppHost is configured with ServiceDefaults and OpenTelemetry

                  Scenario: API serves live domain data with zero error spans
                    When a client requests the primary {appPrefix} API endpoint
                    Then the HTTP status is 200 OK
                    And OpenTelemetry records zero error spans
                """,
            "frontend-web" => $"""
                Feature: {appPrefix} Web Frontend & API Integration ({issueId})
                  Scenario: Web frontend renders live data from {appPrefix}.Api
                    Given {appPrefix}.Api is reachable via Aspire service discovery
                    When the user opens the {appPrefix}.Web main page
                    Then the UI displays the fetched records without console or HTTP errors
                """,
            "qa-bdd" => $"""
                Feature: {appPrefix} End-to-End BDD & Telemetry Verification ({issueId})
                  Scenario: Live Aspire AppHost passes Reqnroll specs with 0 OTel errors
                    Given the {appPrefix} Aspire distributed application is running
                    When the Reqnroll verification suite executes against {appPrefix}.Web and {appPrefix}.Api
                    Then all BDD scenarios pass and Aspire telemetry reports 0 error spans
                """,
            _ => $"""
                Feature: {appPrefix} Story Verification ({issueId})
                  # {cleanGoal}
                  Scenario: Core implementation satisfies acceptance criteria
                    Given the scoped workspace changes are applied
                    When the verification suite runs
                    Then all assertions pass with zero errors
                """,
        };
    }

    private static string BuildFivePillarSpec(
        string issueId,
        string appPrefix,
        string storyRole,
        string milestoneSlug,
        string goal,
        string[] ownedPaths,
        string[] dependsOn,
        List<string> ownerRules,
        string roslynSummary,
        string mermaid,
        string featureSkeleton)
    {
        var ownedList = string.Join("\n", ownedPaths.Select(p => $"- `{p}`"));
        var depsList = dependsOn.Length == 0
            ? "- None (unblocked — ready for immediate parallel dispatch)"
            : string.Join("\n", dependsOn.Select(d => $"- `{d}`"));
        var rulesList = string.Join("\n", ownerRules.Select(r => $"- {r}"));

        return $"""
            # {issueId} — 5-Pillar Architecture Specification ({appPrefix} / `{storyRole}`)

            **Milestone:** `{milestoneSlug}`

            ## Pillar 1: Functional Requirements
            - Deliver scoped story `{issueId}` (`{storyRole}`) for `{appPrefix}`.
            - Request context: {goal}
            - Standing Owner Rules applied:
            {rulesList}

            ## Pillar 2: Technical Design & Exclusive OwnedPaths Fence
            - **Roslyn Solution Context:** {roslynSummary}
            - **Exclusive OwnedPaths Fence (zero overlap with sibling stories):**
            {ownedList}
            - **Upstream Dependencies:**
            {depsList}

            ```mermaid
            {mermaid}
            ```

            ## Pillar 3: Security & Trust Guardrails
            - Enforce typed contracts, nullable reference checks, and least-privilege boundaries.
            - No hardcoded secrets, unsafe process invocation, or cross-fence edits outside `OwnedPaths`.
            - Propagate W3C TraceContext & OpenTelemetry spans across every service boundary.

            ## Pillar 4: Reqnroll BDD Specification Skeleton
            ```gherkin
            {featureSkeleton}
            ```

            ## Pillar 5: Acceptance Criteria
            - `dotnet build` and `dotnet test` pass with zero warnings/errors within the `OwnedPaths` fence.
            - Reqnroll BDD scenarios in Pillar 4 pass with 0 OpenTelemetry error spans.
            - Diff touches only paths listed in the Pillar 2 `OwnedPaths` fence.
            """;
    }
}
