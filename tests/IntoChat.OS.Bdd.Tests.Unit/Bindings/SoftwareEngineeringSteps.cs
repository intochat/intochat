using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.CreativeStudio;
using IntoChat.Markdraw;
using IntoChat.OS;
using IntoChat.OS.Apps;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Codes;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Keys;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.SoftwareEngineering;
using IntoChat.SoftwareEngineering.Contracts;
using IntoChat.SoftwareEngineering.Screens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;

namespace IntoChat.OS.Bdd.Tests.Unit.Bindings;

[Binding]
public sealed class SoftwareEngineeringSteps : IAsyncDisposable
{
    private readonly ScenarioContext _scenario;
    private readonly ConversationId _activeConversationId = ConversationId.Parse("swe-bdd-session");
    private SweBddHarness? _harness;

    public SoftwareEngineeringSteps(ScenarioContext scenario)
    {
        _scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
    }

    private SweBddHarness Harness
        => _harness ?? throw new InvalidOperationException("Software Engineering BDD harness has not been initialized.");

    [Given(@"a fresh Software Engineering test environment")]
    public void GivenAFreshSoftwareEngineeringTestEnvironment()
    {
        _harness = SweBddHarness.Create();
        _scenario.Set(_harness);
    }

    [Given(@"a fresh Software Engineering test environment with intake and architect active")]
    public async Task GivenAFreshSoftwareEngineeringTestEnvironmentWithIntakeAndArchitectActive()
    {
        _harness = SweBddHarness.Create();
        _scenario.Set(_harness);
        await InstallSweAndKeepOnlyAsync("swe/intake", "swe/architect").ConfigureAwait(false);
    }

    [Given(@"a fresh Software Engineering test environment with scrum master active")]
    public async Task GivenAFreshSoftwareEngineeringTestEnvironmentWithScrumMasterActive()
    {
        _harness = SweBddHarness.Create();
        _scenario.Set(_harness);
        await InstallSweAndKeepOnlyAsync("swe/scrum-master").ConfigureAwait(false);
    }

    [Given(@"a fresh Software Engineering test environment with developer pool active")]
    public async Task GivenAFreshSoftwareEngineeringTestEnvironmentWithDeveloperPoolActive()
    {
        _harness = SweBddHarness.Create();
        _scenario.Set(_harness);
        await InstallSweAndKeepOnlyAsync("swe/developer").ConfigureAwait(false);
    }

    [Given(@"a fresh Software Engineering test environment with qa release active")]
    public async Task GivenAFreshSoftwareEngineeringTestEnvironmentWithQaReleaseActive()
    {
        _harness = SweBddHarness.Create();
        _scenario.Set(_harness);
        await InstallSweAndKeepOnlyAsync("swe/qa-release").ConfigureAwait(false);
    }

    [When(@"the owner installs Experience ""(.*)"" via Marketplace SHA-256 consent")]
    public async Task WhenTheOwnerInstallsExperienceViaMarketplaceShaConsent(string experienceId)
    {
        await InstallExperienceViaMarketplaceAsync(experienceId).ConfigureAwait(false);
    }

    [Then(@"all 5 Software Engineering behavior scripts are mounted and running")]
    public async Task ThenAll5SoftwareEngineeringBehaviorScriptsAreMountedAndRunning()
    {
        var brainId = new BrainId("owner");
        using (Harness.EnterOwner())
        {
            var mounted = await Harness.Os
                .Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey))
                .ListMounted()
                .ConfigureAwait(false);

            string[] expected =
            [
                "swe/intake",
                "swe/architect",
                "swe/scrum-master",
                "swe/developer",
                "swe/qa-release",
            ];

            foreach (var scriptId in expected)
            {
                var match = mounted.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.OrdinalIgnoreCase));
                if (match is null || match.Status != BehaviorMountStatus.Running)
                {
                    throw new BddAssertionException(
                        $"Expected behavior script '{scriptId}' to be Running, found '{match?.Status.ToString() ?? "missing"}' (lastError: '{match?.LastError}').");
                }
            }
        }
    }

    [When(@"the owner sends SWE request ""(.*)""")]
    public async Task WhenTheOwnerSendsSweRequest(string text)
    {
        var brainId = new BrainId("owner");
        using (Harness.EnterOwner())
        {
            var convKey = IConversation.KeyOf(_activeConversationId);
            var conv = Harness.Os.Get<IConversation>(new NeuronId(brainId, "conversation", convKey));
            var entry = await conv.PostUserMessage(text).ConfigureAwait(false);
            await Harness.Os.Brain.Publish(
                new ExperienceRequestRouted(_activeConversationId, entry.Id, "software-engineering", text))
                .ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    [Then(@"scoped memory ""(.*)"" stores the standing rule ""(.*)""")]
    public async Task ThenScopedMemoryStoresTheStandingRule(string scope, string expectedRule)
    {
        var brainId = new BrainId("owner");
        await WaitUntilAsync(async () =>
        {
            using (Harness.EnterOwner())
            {
                var rules = await Harness.Os
                    .Get<IMemory>(new NeuronId(brainId, "ai.memory", IMemory.DefaultKey))
                    .ListRules(scope)
                    .ConfigureAwait(false);
                return rules.Any(r => r.Body.Contains(expectedRule, StringComparison.OrdinalIgnoreCase));
            }
        }, $"standing rule '{expectedRule}' in scope '{scope}'").ConfigureAwait(false);
    }

    [Then(@"swe intake publishes InstantDeliveryRequested without creating Linear issues")]
    public async Task ThenSweIntakePublishesInstantDeliveryRequestedWithoutCreatingLinearIssues()
    {
        await WaitUntilAsync(() =>
        {
            return Task.FromResult(Harness.PublishedSignals.OfType<InstantDeliveryRequested>().Any());
        }, "InstantDeliveryRequested signal").ConfigureAwait(false);

        var brainId = new BrainId("owner");
        using (Harness.EnterOwner())
        {
            var teamState = await Harness.Os
                .Get<ILinearTeam>(new NeuronId(brainId, "linear.team", SweExperienceDefaults.DefaultLinearTeam))
                .State()
                .ConfigureAwait(false);
            if (teamState.Issues.Length != 0)
            {
                throw new BddAssertionException(
                    $"Expected 0 Linear issues for instant delivery, but found {teamState.Issues.Length}.");
            }
        }
    }

    [Then(@"swe developer commits the quick fix on branch ""(.*)"" and posts a verification reply")]
    public async Task ThenSweDeveloperCommitsTheQuickFixOnBranchAndPostsAVerificationReply(string expectedBranch)
    {
        var brainId = new BrainId("owner");
        var convKey = IConversation.KeyOf(_activeConversationId);

        await WaitUntilAsync(async () =>
        {
            if (!Harness.DevBoxState.ForkedBranches.Contains(expectedBranch, StringComparer.OrdinalIgnoreCase)
                || Harness.DevBoxState.Commits.IsEmpty)
            {
                return false;
            }

            using (Harness.EnterOwner())
            {
                var view = await Harness.Os
                    .Get<IConversation>(new NeuronId(brainId, "conversation", convKey))
                    .Read()
                    .ConfigureAwait(false);
                return view.Entries
                    .OfType<Said>()
                    .Any(s => s.By is Participant.Assistant { AgentId: "developer" }
                        && s.Text.Contains("Instant delivery verified", StringComparison.OrdinalIgnoreCase));
            }
        }, $"instant commit on '{expectedBranch}' and @developer verification reply").ConfigureAwait(false);
    }

    [Then(@"Linear project ""(.*)"" has milestone ""(.*)"" with (\d+) planned stories")]
    public async Task ThenLinearProjectHasMilestoneWithPlannedStories(string projectSlug, string milestoneSlug, int expectedCount)
    {
        var brainId = new BrainId("owner");
        await WaitUntilAsync(async () =>
        {
            using (Harness.EnterOwner())
            {
                var proj = Harness.Os.Get<ILinearProject>(new NeuronId(brainId, "linear.project", projectSlug));
                var state = await proj.State().ConfigureAwait(false);
                var issues = await proj.Issues(milestone: milestoneSlug).ConfigureAwait(false);
                return state.Milestones.Any(m => string.Equals(m.Name, milestoneSlug, StringComparison.OrdinalIgnoreCase))
                    && issues.Length == expectedCount;
            }
        }, $"Linear project '{projectSlug}' milestone '{milestoneSlug}' with {expectedCount} stories").ConfigureAwait(false);

        if (Harness.PublishedSignals.OfType<StoryRefinementRequested>().Count() < expectedCount)
        {
            throw new BddAssertionException(
                $"Expected at least {expectedCount} StoryRefinementRequested signals.");
        }
    }

    [Then(@"swe architect inspects the Roslyn solution and imports a Mermaid architecture diagram onto the Markdraw canvas")]
    public async Task ThenSweArchitectInspectsRoslynAndImportsMermaidDiagramOntoMarkdrawCanvas()
    {
        var brainId = new BrainId("owner");
        var canvasId = new NeuronId(brainId, "control.canvas", SweExperienceDefaults.StandaloneCanvasKey);

        await WaitUntilAsync(async () =>
        {
            if (Harness.RoslynState.StateCalls == 0 || Harness.RoslynState.SearchCalls == 0)
            {
                return false;
            }

            if (await ((IBrainObserver)Harness.Os).State(canvasId).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Object } json)
            {
                return false;
            }

            var canvasState = json.Deserialize<CanvasState>(JsonSerializerOptions.Web);
            return canvasState is { Elements.Count: > 0, Edges.Count: > 0 };
        }, "Roslyn inspection and Markdraw Mermaid canvas import (Elements > 0, Edges > 0)").ConfigureAwait(false);
    }

    [Then(@"each refined Linear story contains 5 Pillars, disjoint OwnedPaths fences, and a Reqnroll feature skeleton in status ""(.*)""")]
    public async Task ThenEachRefinedLinearStoryContainsFivePillarsDisjointOwnedPathsAndFeatureSkeletonInStatus(string expectedStatus)
    {
        var brainId = new BrainId("owner");
        await WaitUntilAsync(() =>
        {
            return Task.FromResult(Harness.PublishedSignals.OfType<IssueRefined>().Count() >= 3);
        }, "3 IssueRefined signals").ConfigureAwait(false);

        var refinedSignals = Harness.PublishedSignals.OfType<IssueRefined>().Take(3).ToArray();
        for (var i = 0; i < refinedSignals.Length; i++)
        {
            for (var j = i + 1; j < refinedSignals.Length; j++)
            {
                if (PathsOverlap(refinedSignals[i].OwnedPaths, refinedSignals[j].OwnedPaths))
                {
                    throw new BddAssertionException(
                        $"Expected disjoint OwnedPaths between '{refinedSignals[i].LinearIssueId}' ([{string.Join(", ", refinedSignals[i].OwnedPaths)}]) " +
                        $"and '{refinedSignals[j].LinearIssueId}' ([{string.Join(", ", refinedSignals[j].OwnedPaths)}]).");
                }
            }
        }

        using (Harness.EnterOwner())
        {
            foreach (var refined in refinedSignals)
            {
                var issueState = await Harness.Os
                    .Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", refined.LinearIssueId))
                    .State()
                    .ConfigureAwait(false);

                if (!string.Equals(issueState.Status, expectedStatus, StringComparison.OrdinalIgnoreCase))
                {
                    throw new BddAssertionException(
                        $"Expected Linear issue '{refined.LinearIssueId}' status '{expectedStatus}', got '{issueState.Status}'.");
                }

                string[] pillars =
                [
                    "Pillar 1",
                    "Pillar 2",
                    "Pillar 3",
                    "Pillar 4",
                    "Pillar 5",
                    "Feature:",
                    "OwnedPaths",
                ];

                foreach (var marker in pillars)
                {
                    if (!issueState.Description.Contains(marker, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new BddAssertionException(
                            $"Expected Linear issue '{refined.LinearIssueId}' description to contain '{marker}'.");
                    }
                }
            }
        }
    }

    [Then(@"RelateDB records the Area, Project, Milestone, Issue hierarchy and DEPENDS_ON edges and IssueRefined signals are emitted")]
    public async Task ThenRelateDbRecordsHierarchyAndDependsOnEdgesAndIssueRefinedSignalsAreEmitted()
    {
        var snapshot = await Harness.RelateGraphs.For(new BrainId("owner")).SnapshotAsync(250, 500).ConfigureAwait(false);
        string[] requiredLabels = ["Area", "Project", "Milestone", "Issue"];
        foreach (var label in requiredLabels)
        {
            if (!snapshot.Nodes.Any(n => n.Labels.Contains(label, StringComparer.OrdinalIgnoreCase)))
            {
                throw new BddAssertionException($"Expected RelateDB snapshot to contain '{label}' node(s).");
            }
        }

        string[] requiredEdges = ["HAS_PROJECT", "HAS_MILESTONE", "HAS_ISSUE", "DEPENDS_ON"];
        foreach (var relType in requiredEdges)
        {
            if (!snapshot.Relationships.Any(r => string.Equals(r.Type, relType, StringComparison.OrdinalIgnoreCase)))
            {
                throw new BddAssertionException($"Expected RelateDB snapshot to contain '{relType}' relationship(s).");
            }
        }

        var dependsOnEdges = snapshot.Relationships
            .Where(r => string.Equals(r.Type, "DEPENDS_ON", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (dependsOnEdges.Length < 2)
        {
            throw new BddAssertionException($"Expected at least 2 DEPENDS_ON edges for QA/Tests story, found {dependsOnEdges.Length}.");
        }
    }

    [When(@"refined milestone ""(.*)"" stories ""(.*)"" for ""(.*)"", ""(.*)"" for ""(.*)"", and ""(.*)"" depending on ""(.*)"" for ""(.*)"" arrive")]
    public async Task WhenRefinedMilestoneStoriesArrive(
        string milestoneSlug,
        string id1,
        string path1,
        string id2,
        string path2,
        string id3,
        string depsCsv3,
        string path3)
    {
        var deps3 = depsCsv3.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        await SeedLinearIssueInTodoAsync(id1, milestoneSlug).ConfigureAwait(false);
        await SeedLinearIssueInTodoAsync(id2, milestoneSlug).ConfigureAwait(false);
        await SeedLinearIssueInTodoAsync(id3, milestoneSlug, deps3).ConfigureAwait(false);

        using (Harness.EnterOwner())
        {
            await Harness.Os.Brain.Publish(new IssueRefined(id1, milestoneSlug, [path1], [], "main")).ConfigureAwait(false);
            await Harness.Os.Brain.Publish(new IssueRefined(id2, milestoneSlug, [path2], [], "main")).ConfigureAwait(false);
            await Harness.Os.Brain.Publish(new IssueRefined(id3, milestoneSlug, [path3], deps3, "main")).ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    [Then(@"swe scrum master creates integration branch ""(.*)"" on DevBox")]
    public async Task ThenSweScrumMasterCreatesIntegrationBranchOnDevBox(string expectedBranch)
    {
        await WaitUntilAsync(() =>
        {
            return Task.FromResult(Harness.DevBoxState.ForkedBranches.Contains(expectedBranch, StringComparer.OrdinalIgnoreCase));
        }, $"integration branch '{expectedBranch}'").ConfigureAwait(false);
    }

    [Then(@"swe scrum master dispatches ""(.*)"" and ""(.*)"" in parallel worker lanes 1 and 2 with status ""(.*)"" while holding ""(.*)"" in ""(.*)""")]
    public async Task ThenSweScrumMasterDispatchesStoriesInParallelWhileHoldingDependent(
        string id1,
        string id2,
        string dispatchedStatus,
        string heldId,
        string heldStatus)
    {
        await WaitUntilAsync(() =>
        {
            var dispatched = Harness.PublishedSignals.OfType<IssueDispatchedToDev>().ToArray();
            return Task.FromResult(
                dispatched.Any(d => string.Equals(d.LinearIssueId, id1, StringComparison.OrdinalIgnoreCase))
                && dispatched.Any(d => string.Equals(d.LinearIssueId, id2, StringComparison.OrdinalIgnoreCase)));
        }, $"parallel dispatch of '{id1}' and '{id2}'").ConfigureAwait(false);

        var allDispatched = Harness.PublishedSignals.OfType<IssueDispatchedToDev>().ToArray();
        var d1 = allDispatched.First(d => string.Equals(d.LinearIssueId, id1, StringComparison.OrdinalIgnoreCase));
        var d2 = allDispatched.First(d => string.Equals(d.LinearIssueId, id2, StringComparison.OrdinalIgnoreCase));

        int[] slots = [d1.WorkerSlot, d2.WorkerSlot];
        if (!slots.Order().SequenceEqual([1, 2]))
        {
            throw new BddAssertionException($"Expected worker slots [1, 2], got [{string.Join(", ", slots)}].");
        }

        if (allDispatched.Any(d => string.Equals(d.LinearIssueId, heldId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BddAssertionException($"Dependent story '{heldId}' must NOT be dispatched before blockers land.");
        }

        var brainId = new BrainId("owner");
        using (Harness.EnterOwner())
        {
            var s1 = await Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", id1)).State().ConfigureAwait(false);
            var s2 = await Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", id2)).State().ConfigureAwait(false);
            var sHeld = await Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", heldId)).State().ConfigureAwait(false);

            if (!string.Equals(s1.Status, dispatchedStatus, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(s2.Status, dispatchedStatus, StringComparison.OrdinalIgnoreCase))
            {
                throw new BddAssertionException($"Expected '{id1}' and '{id2}' in '{dispatchedStatus}', got '{s1.Status}' and '{s2.Status}'.");
            }

            if (!string.Equals(sHeld.Status, heldStatus, StringComparison.OrdinalIgnoreCase))
            {
                throw new BddAssertionException($"Expected held story '{heldId}' in '{heldStatus}', got '{sHeld.Status}'.");
            }
        }
    }

    [When(@"overlapping refined stories ""(.*)"" for ""(.*)"" and ""(.*)"" for ""(.*)"" arrive on milestone ""(.*)""")]
    public async Task WhenOverlappingRefinedStoriesArriveOnMilestone(
        string idA,
        string pathA,
        string idB,
        string pathB,
        string milestoneSlug)
    {
        await SeedLinearIssueInTodoAsync(idA, milestoneSlug).ConfigureAwait(false);
        await SeedLinearIssueInTodoAsync(idB, milestoneSlug).ConfigureAwait(false);

        using (Harness.EnterOwner())
        {
            await Harness.Os.Brain.Publish(new IssueRefined(idA, milestoneSlug, [pathA], [], "main")).ConfigureAwait(false);
            await Harness.Os.Brain.Publish(new IssueRefined(idB, milestoneSlug, [pathB], [], "main")).ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    [Then(@"swe scrum master never dispatches ""(.*)"" and ""(.*)"" simultaneously")]
    public async Task ThenSweScrumMasterNeverDispatchesOverlappingStoriesSimultaneously(string idA, string idB)
    {
        await WaitUntilAsync(() =>
        {
            var dispatched = Harness.PublishedSignals.OfType<IssueDispatchedToDev>().ToArray();
            return Task.FromResult(dispatched.Any(d =>
                string.Equals(d.LinearIssueId, idA, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.LinearIssueId, idB, StringComparison.OrdinalIgnoreCase)));
        }, $"dispatch of first story between '{idA}' and '{idB}'").ConfigureAwait(false);

        await Task.Delay(80).ConfigureAwait(false);
        await Harness.Os.Idle().ConfigureAwait(false);

        var dispatchedBoth = Harness.PublishedSignals
            .OfType<IssueDispatchedToDev>()
            .Count(d => string.Equals(d.LinearIssueId, idA, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.LinearIssueId, idB, StringComparison.OrdinalIgnoreCase));

        if (dispatchedBoth != 1)
        {
            throw new BddAssertionException(
                $"Expected at most 1 of overlapping stories ('{idA}', '{idB}') to be dispatched simultaneously, got {dispatchedBoth}.");
        }

        var brainId = new BrainId("owner");
        using (Harness.EnterOwner())
        {
            var stateB = await Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", idB)).State().ConfigureAwait(false);
            if (!string.Equals(stateB.Status, "Todo", StringComparison.OrdinalIgnoreCase))
            {
                throw new BddAssertionException($"Expected overlapping story '{idB}' to remain in 'Todo', got '{stateB.Status}'.");
            }
        }
    }

    [When(@"story ""(.*)"" opens a verified PR onto ""(.*)""")]
    public async Task WhenStoryOpensAVerifiedPrOntoMilestone(string issueId, string milestoneBranch)
    {
        using (Harness.EnterOwner())
        {
            await Harness.Os.Brain.Publish(
                new StoryPrOpened(issueId, $"feat/{issueId.ToLowerInvariant()}", "sha-verified", milestoneBranch, "main", 1, "Verified"))
                .ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    [Then(@"story ""(.*)"" remains held in ""(.*)"" until all upstream dependencies land")]
    public async Task ThenStoryRemainsHeldInStatusUntilAllUpstreamDependenciesLand(string heldId, string expectedStatus)
    {
        await Task.Delay(80).ConfigureAwait(false);
        await Harness.Os.Idle().ConfigureAwait(false);

        if (Harness.PublishedSignals.OfType<IssueDispatchedToDev>().Any(d => string.Equals(d.LinearIssueId, heldId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BddAssertionException($"Expected '{heldId}' to remain held before all blockers land.");
        }

        var brainId = new BrainId("owner");
        using (Harness.EnterOwner())
        {
            var state = await Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", heldId)).State().ConfigureAwait(false);
            if (!string.Equals(state.Status, expectedStatus, StringComparison.OrdinalIgnoreCase))
            {
                throw new BddAssertionException($"Expected '{heldId}' status '{expectedStatus}', got '{state.Status}'.");
            }
        }
    }

    [Then(@"swe scrum master unblocks and dispatches dependent story ""(.*)""")]
    public async Task ThenSweScrumMasterUnblocksAndDispatchesDependentStory(string issueId)
    {
        await WaitUntilAsync(() =>
        {
            return Task.FromResult(Harness.PublishedSignals.OfType<IssueDispatchedToDev>()
                .Any(d => string.Equals(d.LinearIssueId, issueId, StringComparison.OrdinalIgnoreCase)));
        }, $"dispatch of unblocked story '{issueId}'").ConfigureAwait(false);
    }

    [Given(@"adversarial code review rejects round 1 with ""(.*)"" and approves round 2")]
    public void GivenAdversarialCodeReviewRejectsRound1AndApprovesRound2(string blockingFinding)
    {
        Harness.DevBoxState.DotnetTestExitCode = 0;
        Harness.DevBoxState.DotnetTestStdout = "Passed: 2, Failed: 0";
        Harness.LlmState.ReviewReplies.Clear();
        Harness.LlmState.ReviewReplies.Enqueue($"REJECT\n{blockingFinding}");
        Harness.LlmState.ReviewReplies.Enqueue("APPROVE");
    }

    [When(@"story ""(.*)"" is dispatched to developer lane (\d+) on ""(.*)"" with OwnedPaths ""(.*)""")]
    public async Task WhenStoryIsDispatchedToDeveloperLaneWithOwnedPaths(
        string issueId,
        int workerSlot,
        string milestoneBranch,
        string ownedPath)
    {
        var milestoneSlug = milestoneBranch.StartsWith("milestone/", StringComparison.OrdinalIgnoreCase)
            ? milestoneBranch["milestone/".Length..]
            : milestoneBranch;
        await SeedLinearIssueInTodoAsync(issueId, milestoneSlug).ConfigureAwait(false);

        using (Harness.EnterOwner())
        {
            await Harness.Os.Brain.Publish(
                new IssueDispatchedToDev(issueId, milestoneBranch, "main", [ownedPath], workerSlot, milestoneSlug, $"Implement {issueId} inside {ownedPath}"))
                .ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    [Then(@"swe developer iterates to review round 2, updates IDiffControl to Passed, commits inside ""(.*)"", and emits StoryPrOpened")]
    public async Task ThenSweDeveloperIteratesToRound2UpdatesDiffControlCommitsInsideFenceAndEmitsStoryPrOpened(string expectedPrefix)
    {
        StoryPrOpened? opened = null;
        await WaitUntilAsync(() =>
        {
            opened = Harness.PublishedSignals.OfType<StoryPrOpened>().LastOrDefault();
            return Task.FromResult(opened is not null);
        }, "StoryPrOpened after round 2 fix").ConfigureAwait(false);

        if (opened!.ReviewRound != 2)
        {
            throw new BddAssertionException($"Expected StoryPrOpened ReviewRound == 2, got {opened.ReviewRound}.");
        }

        var diffId = new NeuronId(new BrainId("owner"), "control.codeDiff", SweExperienceDefaults.StandaloneDiffKey);
        if (await ((IBrainObserver)Harness.Os).State(diffId).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Object } diffJson)
        {
            throw new BddAssertionException("Expected standalone IDiffControl ('swe-dev-diff') state to be populated.");
        }

        var diffState = diffJson.Deserialize<CodeDiffState>(JsonSerializerOptions.Web)
            ?? throw new BddAssertionException("Failed to deserialize CodeDiffState.");

        if (diffState.ReviewRound != 2 || diffState.Verdict != DiffVerdict.Passed)
        {
            throw new BddAssertionException(
                $"Expected IDiffControl ReviewRound == 2 and Verdict == 'Passed', got Round {diffState.ReviewRound}, Verdict '{diffState.Verdict}'.");
        }

        var cleanPrefix = expectedPrefix.TrimEnd('/');
        if (diffState.Files.Count == 0
            || diffState.Files.Any(f => !f.Path.StartsWith(cleanPrefix + "/", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(f.Path, cleanPrefix, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BddAssertionException(
                $"Expected all committed diff files inside '{expectedPrefix}', got [{string.Join(", ", diffState.Files.Select(f => f.Path))}].");
        }
    }

    [Given(@"dotnet test fails across all 3 review rounds for story ""(.*)""")]
    public void GivenDotnetTestFailsAcrossAll3ReviewRoundsForStory(string issueId)
    {
        _ = issueId;
        Harness.DevBoxState.DotnetTestExitCode = 1;
        Harness.DevBoxState.DotnetTestStdout = "Failed: 1, Passed: 0";
        Harness.DevBoxState.DotnetTestStderr = "Assert.Equal() Failure: Expected 200, Actual 500";
        Harness.LlmState.ReviewReplies.Clear();
    }

    [Then(@"swe developer stops after 3 review rounds and transitions Linear issue ""(.*)"" to ""(.*)""")]
    public async Task ThenSweDeveloperStopsAfter3ReviewRoundsAndTransitionsLinearIssueToBlocked(string issueId, string expectedStatus)
    {
        var brainId = new BrainId("owner");
        await WaitUntilAsync(async () =>
        {
            using (Harness.EnterOwner())
            {
                var state = await Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", issueId)).State().ConfigureAwait(false);
                return string.Equals(state.Status, expectedStatus, StringComparison.OrdinalIgnoreCase);
            }
        }, $"Linear issue '{issueId}' transition to '{expectedStatus}' after 3 failed rounds").ConfigureAwait(false);

        if (Harness.PublishedSignals.OfType<StoryPrOpened>().Any(p => string.Equals(p.LinearIssueId, issueId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BddAssertionException($"Blocked story '{issueId}' must NOT emit StoryPrOpened.");
        }
    }

    [Given(@"Aspire host traces report an HTTP 500 error span on ""(.*)""")]
    public void GivenAspireHostTracesReportAnHttp500ErrorSpanOn(string serviceName)
    {
        Harness.DevBoxState.DotnetTestExitCode = 0;
        Harness.DevBoxState.DotnetTestStdout = "Passed: 3, Failed: 0";
        Harness.AspireState.Resources =
        [
            new DevBoxAspireResource(serviceName, "project", "Running", ["http://127.0.0.1:5100"]),
        ];
        Harness.AspireState.Traces =
        [
            new DevBoxAspireSpan(
                "trace-err-500",
                "span-err-500",
                null,
                serviceName,
                "GET /api/weather",
                "Server",
                DateTimeOffset.UtcNow,
                42.5,
                "Error",
                "HTTP 500 Internal Server Error",
                500,
                IsError: true),
        ];
        Harness.AspireState.Logs = [];
    }

    [Given(@"Aspire host reports healthy running resources, 0 error OTel spans, 0 unhandled exceptions, and (\d+) passing scenarios")]
    public void GivenAspireHostReportsHealthyRunningResourcesZeroErrorsAndPassingScenarios(int passedCount)
    {
        Harness.DevBoxState.DotnetTestExitCode = 0;
        Harness.DevBoxState.DotnetTestStdout = $"Passed: {passedCount}, Failed: 0";
        Harness.DevBoxState.DotnetTestStderr = string.Empty;
        Harness.AspireState.Resources =
        [
            new DevBoxAspireResource("weathernews-api", "project", "Running", ["http://127.0.0.1:5100"]),
            new DevBoxAspireResource("weathernews-web", "project", "Running", ["http://127.0.0.1:5101"]),
        ];
        Harness.AspireState.Traces =
        [
            new DevBoxAspireSpan(
                "trace-ok-200",
                "span-ok-200",
                null,
                "weathernews-api",
                "GET /api/weather",
                "Server",
                DateTimeOffset.UtcNow,
                8.4,
                "Ok",
                null,
                200,
                IsError: false),
        ];
        Harness.AspireState.Logs =
        [
            new DevBoxAspireLogLine(DateTimeOffset.UtcNow, "weathernews-api", "stdout", "Application started cleanly."),
        ];
    }

    [When(@"milestone ""(.*)"" on branch ""(.*)"" is ready for release with stories ""(.*)""")]
    public async Task WhenMilestoneOnBranchIsReadyForReleaseWithStories(string milestoneSlug, string milestoneBranch, string storiesCsv)
    {
        var issueIds = storiesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var id in issueIds)
        {
            await SeedLinearIssueInTodoAsync(id, milestoneSlug).ConfigureAwait(false);
        }

        var brainId = new BrainId("owner");
        using (Harness.EnterOwner())
        {
            var qaScreen = Harness.Os.Get<IScreen>(new NeuronId(brainId, "app.swe-qa", "default"));
            _ = await qaScreen.Open().ConfigureAwait(false);

            await Harness.Os.Brain.Publish(
                new MilestoneReadyForRelease(milestoneSlug, milestoneBranch, "main", issueIds, _activeConversationId.Value))
                .ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    [Then(@"swe qa blocks ReleaseSignOffRequested and files a ""(.*)"" bug issue in Linear back to scrum master")]
    public async Task ThenSweQaBlocksReleaseSignOffAndFilesRegressionBugInLinear(string titleMarker)
    {
        var brainId = new BrainId("owner");
        LinearIssueSummary? regressionBug = null;

        await WaitUntilAsync(async () =>
        {
            using (Harness.EnterOwner())
            {
                var team = await Harness.Os
                    .Get<ILinearTeam>(new NeuronId(brainId, "linear.team", SweExperienceDefaults.DefaultLinearTeam))
                    .State()
                    .ConfigureAwait(false);
                regressionBug = team.Issues.FirstOrDefault(i => i.Title.Contains(titleMarker, StringComparison.OrdinalIgnoreCase));
                return regressionBug is not null
                    && Harness.PublishedSignals.OfType<IssueRefined>()
                        .Any(r => string.Equals(r.LinearIssueId, regressionBug.Identifier, StringComparison.OrdinalIgnoreCase));
            }
        }, $"Linear regression bug '{titleMarker}' and IssueRefined handoff").ConfigureAwait(false);

        if (Harness.PublishedSignals.OfType<ReleaseSignOffRequested>().Any())
        {
            throw new BddAssertionException("ReleaseSignOffRequested must NOT be emitted when OTel error spans are present.");
        }
    }

    [Then(@"swe qa updates release documentation on ""(.*)"", marks stories ""(.*)"" as ""(.*)"", and emits ReleaseSignOffRequested")]
    public async Task ThenSweQaUpdatesDocsMarksStoriesDoneAndEmitsReleaseSignOffRequested(
        string expectedReleaseBranch,
        string storiesCsv,
        string expectedStatus)
    {
        ReleaseSignOffRequested? signOff = null;
        await WaitUntilAsync(() =>
        {
            signOff = Harness.PublishedSignals.OfType<ReleaseSignOffRequested>().LastOrDefault();
            return Task.FromResult(signOff is not null);
        }, "ReleaseSignOffRequested signal").ConfigureAwait(false);

        if (!string.Equals(signOff!.ReleaseBranch, expectedReleaseBranch, StringComparison.OrdinalIgnoreCase)
            || signOff.OTelErrorSpans != 0
            || signOff.PassedScenarios != 3)
        {
            throw new BddAssertionException(
                $"Expected ReleaseSignOffRequested on '{expectedReleaseBranch}' with 3 passed scenarios and 0 error spans, got branch='{signOff.ReleaseBranch}', passed={signOff.PassedScenarios}, errors={signOff.OTelErrorSpans}.");
        }

        if (!Harness.DevBoxState.ForkedBranches.Contains(expectedReleaseBranch, StringComparer.OrdinalIgnoreCase))
        {
            throw new BddAssertionException($"Expected release worktree branch '{expectedReleaseBranch}' to be forked.");
        }

        var brainId = new BrainId("owner");
        var issueIds = storiesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        using (Harness.EnterOwner())
        {
            foreach (var id in issueIds)
            {
                var state = await Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", id)).State().ConfigureAwait(false);
                if (!string.Equals(state.Status, expectedStatus, StringComparison.OrdinalIgnoreCase))
                {
                    throw new BddAssertionException($"Expected story '{id}' status '{expectedStatus}', got '{state.Status}'.");
                }
            }
        }
    }

    [Then(@"a non-person agent caller attempting to approve release on app.swe-qa is refused")]
    public async Task ThenANonPersonAgentCallerAttemptingToApproveReleaseIsRefused()
    {
        var brainId = new BrainId("owner");
        var qaScreenId = new NeuronId(brainId, "app.swe-qa", "default");
        var payload = RuntimeProtocol.SerializeToElement(
            new SweQaApproveRelease("weathernews-mvp", "release/weathernews-mvp", "main"),
            typeof(SweQaApproveRelease));

        var refused = false;
        using (Harness.Os.Edge.Enter(Harness.Os.Edge.Agent(new Actor.Person("owner", "owner"), brainId)))
        {
            try
            {
                await Harness.Os
                    .Get<IScreen>(qaScreenId)
                    .Dispatch(new Command(".", "swe-qa.approve-release", payload))
                    .ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                refused = true;
            }
        }

        if (!refused)
        {
            throw new BddAssertionException("Expected non-person caller invoking swe-qa.approve-release to be refused with UnauthorizedAccessException.");
        }
    }

    [When(@"the owner approves the verified release on app.swe-qa")]
    public async Task WhenTheOwnerApprovesTheVerifiedReleaseOnAppSweQa()
    {
        var brainId = new BrainId("owner");
        var qaScreenId = new NeuronId(brainId, "app.swe-qa", "default");
        await Harness.Os.Idle().ConfigureAwait(false);

        var payload = RuntimeProtocol.SerializeToElement(
            new SweQaApproveRelease("weathernews-mvp", "release/weathernews-mvp", "main"),
            typeof(SweQaApproveRelease));

        using (Harness.EnterOwner())
        {
            await Harness.Os
                .Get<IScreen>(qaScreenId)
                .Dispatch(new Command(".", "swe-qa.approve-release", payload))
                .ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    [Then(@"ReleaseApproved is emitted and ""(.*)"" is merged into ""(.*)""")]
    public async Task ThenReleaseApprovedIsEmittedAndBranchIsMergedIntoMain(string releaseBranch, string targetBranch)
    {
        await WaitUntilAsync(() =>
        {
            var approved = Harness.PublishedSignals.OfType<ReleaseApproved>()
                .Any(a => string.Equals(a.ReleaseBranch, releaseBranch, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(a.TargetBranch, targetBranch, StringComparison.OrdinalIgnoreCase));
            var merged = Harness.DevBoxState.ExecCommands
                .Any(cmd => cmd.Contains($"merge --no-ff {releaseBranch}", StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(approved && merged);
        }, $"ReleaseApproved and git merge of '{releaseBranch}' into '{targetBranch}'").ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
            _harness = null;
        }
    }

    private async Task InstallExperienceViaMarketplaceAsync(string experienceId)
    {
        var bundle = await Harness.MarketplaceView.ReadExperience(experienceId, CancellationToken.None).ConfigureAwait(false)
            ?? throw new BddAssertionException($"Experience '{experienceId}' was not found in Marketplace.");

        var screenId = new NeuronId(new BrainId("owner"), "app.marketplace", "default");
        using (Harness.EnterOwner())
        {
            var screen = Harness.Os.Get<IScreen>(screenId);
            _ = await screen.Open().ConfigureAwait(false);
            await SendScreenSignalAsync(screen, "marketplace.select-experience", new MarketplaceSelectExperience(experienceId)).ConfigureAwait(false);
            await SendScreenSignalAsync(screen, "marketplace.open-experience-consent", new MarketplaceOpenExperienceConsent(experienceId, bundle.Sha256)).ConfigureAwait(false);
            await SendScreenSignalAsync(screen, "marketplace.confirm-install-experience", new MarketplaceConfirmInstallExperience(experienceId, bundle.Sha256)).ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    private async Task InstallSweAndKeepOnlyAsync(params string[] activeScriptIds)
    {
        await InstallExperienceViaMarketplaceAsync(SweExperienceDefaults.ExperienceId).ConfigureAwait(false);
        var keep = new HashSet<string>(activeScriptIds, StringComparer.OrdinalIgnoreCase);
        var brainId = new BrainId("owner");

        using (Harness.EnterOwner())
        {
            var host = Harness.Os.Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey));
            var mounted = await host.ListMounted().ConfigureAwait(false);
            foreach (var item in mounted)
            {
                if (!keep.Contains(item.ScriptId))
                {
                    await host.Unmount(item.ScriptId).ConfigureAwait(false);
                }
            }
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    private async Task SeedLinearIssueInTodoAsync(string identifier, string milestoneSlug, string[]? blockedBy = null)
    {
        var brainId = new BrainId("owner");
        var normId = LinearKeys.NormalizeIssueKey(identifier);
        using (Harness.EnterOwner())
        {
            var issue = Harness.Os.Get<ILinearIssue>(new NeuronId(brainId, "linear.issue", normId));
            await issue.UpdateSpec(
                title: $"Story {normId}",
                description: $"Seeded story {normId} ({milestoneSlug})",
                addBlockedBy: blockedBy).ConfigureAwait(false);
            await issue.Transition("Todo").ConfigureAwait(false);
            await Harness.Os.Idle().ConfigureAwait(false);
        }
    }

    private static Task SendScreenSignalAsync<TSignal>(IScreen screen, string alias, TSignal payload)
        where TSignal : Signal
    {
        var element = RuntimeProtocol.SerializeToElement(payload, typeof(TSignal));
        return screen.Dispatch(new Command(".", alias, element));
    }

    private static bool PathsOverlap(IReadOnlyList<string> aList, IReadOnlyList<string> bList)
    {
        foreach (var rawA in aList)
        {
            var a = rawA.Trim().Replace('\\', '/').Trim('/');
            foreach (var rawB in bList)
            {
                var b = rawB.Trim().Replace('\\', '/').Trim('/');
                if (a == "*" || b == "*"
                    || string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
                    || a.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase)
                    || b.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private async Task WaitUntilAsync(Func<Task<bool>> predicate, string description, int timeoutMs = 10_000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            await Harness.Os.Idle().ConfigureAwait(false);
            if (await predicate().ConfigureAwait(false))
            {
                return;
            }

            using (Harness.EnterOwner())
            {
                var mounted = await Harness.Os
                    .Get<IBehaviorHost>(new NeuronId(new BrainId("owner"), "behavior.host", IBehaviorHost.DefaultKey))
                    .ListMounted()
                    .ConfigureAwait(false);
                var faulted = mounted.FirstOrDefault(static m => m.Status == BehaviorMountStatus.Faulted);
                if (faulted is not null)
                {
                    throw new BddAssertionException(
                        $"Behavior script '{faulted.ScriptId}' faulted while waiting for {description}: {faulted.LastError}");
                }
            }

            await Task.Delay(20).ConfigureAwait(false);
        }

        throw new BddAssertionException($"Timed out waiting for {description}.");
    }

    private sealed class SweBddHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _signalCollectorTask;

        private SweBddHarness(
            TestOS os,
            ServiceProvider services,
            MarketplaceView marketplaceView,
            InMemorySweRelateGraphs relateGraphs,
            FakeSweDevBoxSharedState devBoxState,
            FakeSweRoslynSharedState roslynState,
            FakeSweAspireSharedState aspireState,
            FakeSweLlmSharedState llmState,
            ConcurrentQueue<Signal> publishedSignals,
            Task signalCollectorTask)
        {
            Os = os;
            _services = services;
            MarketplaceView = marketplaceView;
            RelateGraphs = relateGraphs;
            DevBoxState = devBoxState;
            RoslynState = roslynState;
            AspireState = aspireState;
            LlmState = llmState;
            PublishedSignals = publishedSignals;
            _signalCollectorTask = signalCollectorTask;
        }

        public TestOS Os { get; }
        public MarketplaceView MarketplaceView { get; }
        public InMemorySweRelateGraphs RelateGraphs { get; }
        public FakeSweDevBoxSharedState DevBoxState { get; }
        public FakeSweRoslynSharedState RoslynState { get; }
        public FakeSweAspireSharedState AspireState { get; }
        public FakeSweLlmSharedState LlmState { get; }
        public ConcurrentQueue<Signal> PublishedSignals { get; }

        public static SweBddHarness Create()
        {
            _ = typeof(UiModule).Assembly;
            _ = typeof(MarkdrawModule).Assembly;
            _ = typeof(SoftwareEngineeringModule).Assembly;
            _ = typeof(LinearModule).Assembly;
            _ = typeof(IRelateGraph).Assembly;
            _ = typeof(IMemory).Assembly;
            _ = typeof(IExperienceStore).Assembly;

            TestOS? osRef = null;
            var owners = new SingleOwnerDirectory();
            var relateGraphs = new InMemorySweRelateGraphs();
            var devBoxState = new FakeSweDevBoxSharedState();
            var roslynState = new FakeSweRoslynSharedState();
            var aspireState = new FakeSweAspireSharedState();
            var llmState = new FakeSweLlmSharedState();
            var signals = new ConcurrentQueue<Signal>();

            var config = new ConfigurationBuilder().Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton(_ => osRef!.Edge);
            services.AddSingleton<ICallerAmbient>(new DelegatingCallerAmbient(() => osRef!.Callers));
            services.AddSingleton(_ => osRef!.Proxies);
            services.AddSingleton<IBrainOwners>(owners);
            services.AddSingleton<ICodeBook, InMemoryCodeBook>();
            services.AddSingleton<IBrainSecretSealer, InMemoryBrainSecretSealer>();
            services.AddSingleton<IBrainKeySigner, IdentityBrainKeySigner>();
            services.AddSingleton<IRelateGraphs>(relateGraphs);
            services.AddSingleton(devBoxState);
            services.AddSingleton(roslynState);
            services.AddSingleton(aspireState);
            services.AddSingleton(llmState);

            SoftwareEngineeringModule.ConfigureServices(services, config);
            CreativeStudioModule.ConfigureServices(services, config);
            MarkdrawModule.ConfigureServices(services, config);
            ShippedShellAppsModule.ConfigureServices(services, config);
            AppsModule.ConfigureServices(services, config);
            AIModule.ConfigureServices(services, config);
            RoslynModule.ConfigureServices(services, config);
            LinearModule.ConfigureServices(services, config);

            services.RemoveAll<ISecretRedactor>();
            services.AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance);
            for (var i = services.Count - 1; i >= 0; i--)
            {
                if (services[i].ServiceType.Name == "IConversationMigrationService")
                {
                    services.RemoveAt(i);
                }
            }

            var provider = services.BuildServiceProvider();
            var os = TestOS.Local(options =>
            {
                options.DefaultBrain = new BrainId("owner");
                options.Services = provider;
            });
            osRef = os;

            os.RegisterCatalog();
            os.Register<FakeSweRelateGraphNeuron>();
            os.Register<FakeSweDevBoxNeuron>();
            os.Register<FakeSweRoslynNeuron>();
            os.Register<FakeSweAspireNeuron>();
            os.Register<FakeSweLlmNeuron>();
            RegisterNeuronsExcept(os, typeof(AppsModule).Assembly, "devbox", "devbox.roslyn", "devbox.aspire");
            RegisterNeuronsExcept(os, typeof(AIModule).Assembly, "ai.llm");
            os.Register(typeof(IdentityModule).Assembly);
            os.Register(typeof(AuthorityPlainNeurons).Assembly);
            os.Register(typeof(UiModule).Assembly);
            os.Register(typeof(CreativeStudioModule).Assembly);
            os.Register(typeof(MarkdrawModule).Assembly);
            os.Register(typeof(SoftwareEngineeringModule).Assembly);
            os.Register(typeof(SettingsApp).Assembly);
            os.Register(typeof(LinearModule).Assembly);

            var marketplaceView = provider.GetRequiredService<MarketplaceView>();
            var harness = new SweBddHarness(
                os,
                provider,
                marketplaceView,
                relateGraphs,
                devBoxState,
                roslynState,
                aspireState,
                llmState,
                signals,
                Task.CompletedTask);

            var collector = Task.Run(async () =>
            {
                Type[] watched =
                [
                    typeof(InstantDeliveryRequested),
                    typeof(StoryRefinementRequested),
                    typeof(IssueRefined),
                    typeof(IssueDispatchedToDev),
                    typeof(StoryPrOpened),
                    typeof(MilestoneReadyForRelease),
                    typeof(ReleaseSignOffRequested),
                    typeof(ReleaseApproved),
                ];

                try
                {
                    await foreach (var ev in os.Brain.On(watched, ct: harness._cts.Token).ConfigureAwait(false))
                    {
                        signals.Enqueue(ev.Signal);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Expected on harness disposal.
                }
            });

            return new SweBddHarness(
                os,
                provider,
                marketplaceView,
                relateGraphs,
                devBoxState,
                roslynState,
                aspireState,
                llmState,
                signals,
                collector);
        }

        public IDisposable EnterOwner()
            => Os.Edge.Enter(Os.Edge.Person("owner", "owner", new BrainId("owner")));

        private static void RegisterNeuronsExcept(TestOS os, System.Reflection.Assembly assembly, params string[] excludedAliases)
        {
            var excluded = new HashSet<string>(excludedAliases, StringComparer.Ordinal);
            var registerGeneric = typeof(TestOS)
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Single(static m => m.Name == nameof(TestOS.Register) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);

            foreach (var type in assembly.GetTypes())
            {
                if (type is not { IsClass: true, IsAbstract: false } || !typeof(Neuron).IsAssignableFrom(type))
                {
                    continue;
                }

                var attr = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<NeuronAttribute>(type, inherit: false);
                if (attr is null || excluded.Contains(attr.Type))
                {
                    continue;
                }

                registerGeneric.MakeGenericMethod(type).Invoke(os, null);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            try
            {
                await _signalCollectorTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }

            _cts.Dispose();
            await Os.DisposeAsync().ConfigureAwait(false);
            await _services.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class DelegatingCallerAmbient(Func<ICallerAmbient> resolve) : ICallerAmbient
    {
        public Caller? Current => resolve().Current;
    }

    private sealed class SingleOwnerDirectory : IBrainOwners
    {
        public Task<string?> OwnerAccount(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<string?>(brain.Value);
    }

    private sealed class InMemoryCodeBook : ICodeBook
    {
        private readonly byte[] _hmacKey = RandomNumberGenerator.GetBytes(32);
        private readonly ConcurrentDictionary<string, (CodePurpose Purpose, BrainId Brain, string Ref, DateTimeOffset ExpiresAt)> _entries = new(StringComparer.Ordinal);

        public Task<string> Bind(Code code, CodePurpose purpose, BrainId brain, string reference, DateTimeOffset expiresAt)
        {
            var hash = code.Hash(_hmacKey);
            _entries[hash] = (purpose, brain, reference, expiresAt);
            return Task.FromResult(hash);
        }

        public Task<string> HashOf(Code code) => Task.FromResult(code.Hash(_hmacKey));

        public Task<CodeTarget?> Find(CodePurpose purpose, string hash)
            => Task.FromResult(_entries.TryGetValue(hash, out var e) && e.Purpose == purpose ? new CodeTarget(e.Brain, e.Ref, e.ExpiresAt) : null);

        public Task<CodeTarget?> Lookup(CodePurpose purpose, string hash) => Find(purpose, hash);

        public Task Spend(string hash)
        {
            _entries.TryRemove(hash, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class NoopSecretRedactor : ISecretRedactor
    {
        public static NoopSecretRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}

internal sealed class FakeSweDevBoxSharedState
{
    public ConcurrentBag<string> ForkedBranches { get; } = [];
    public ConcurrentQueue<(string WorktreeId, string Message, string Sha)> Commits { get; } = new();
    public ConcurrentQueue<string> ExecCommands { get; } = new();
    public ConcurrentDictionary<string, ConcurrentDictionary<string, string>> WorktreeFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, ConcurrentDictionary<string, string>> DirtyFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int DotnetTestExitCode { get; set; }
    public string DotnetTestStdout { get; set; } = "Passed: 3, Failed: 0";
    public string DotnetTestStderr { get; set; } = string.Empty;
    private int _commitCounter;

    public string NextSha() => $"sha-{Interlocked.Increment(ref _commitCounter):D4}";
}

[Neuron("devbox")]
internal sealed class FakeSweDevBoxNeuron(FakeSweDevBoxSharedState shared) : Neuron, IDevBox
{
    private readonly List<WorktreeLease> _leases = [];
    private string _activeBranch = "main";

    public Task<DevBoxInfo> EnsureReady(DevBoxSpec? spec = null, CancellationToken ct = default)
        => Status(ct);

    public Task<DevBoxInfo> Status(CancellationToken ct = default)
        => Task.FromResult(new DevBoxInfo(
            Id.Key,
            DevBoxLifecycleState.Ready,
            new DevBoxPlacement(DevBoxPlacementKind.LocalDirect, WorkspaceRoot: "/work/swe"),
            ActiveBranch: _activeBranch,
            HeadSha: "sha-0000",
            Worktrees: [.. _leases],
            UpdatedAt: DateTimeOffset.UtcNow));

    public Task Hibernate(CancellationToken ct = default) => Task.CompletedTask;

    public Task GitInit(string defaultBranch = "main", CancellationToken ct = default)
    {
        _activeBranch = defaultBranch;
        return Task.CompletedTask;
    }

    public Task GitClone(string repoSlugOrUrl, string? branch = null, CancellationToken ct = default) => Task.CompletedTask;

    public Task<WorktreeLease> ForkWorktree(string branchName, string baseRef = "main", CancellationToken ct = default)
    {
        var wtId = branchName.Replace('/', '-');
        shared.ForkedBranches.Add(branchName);
        var files = shared.WorktreeFiles.GetOrAdd(wtId, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        files.TryAdd("README.md", "# WeatherNews\n\nInitial repository readme.\n");
        files.TryAdd("WeatherNews.AppHost/WeatherNews.AppHost.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var lease = new WorktreeLease(wtId, branchName, baseRef, "sha-base", $".worktrees/{wtId}", DateTimeOffset.UtcNow);
        _leases.RemoveAll(l => string.Equals(l.BranchName, branchName, StringComparison.OrdinalIgnoreCase));
        _leases.Add(lease);
        return Task.FromResult(lease);
    }

    public Task<string> GitDiff(string? worktreeId = null, CancellationToken ct = default)
    {
        var wtKey = worktreeId ?? "main";
        if (!shared.DirtyFiles.TryGetValue(wtKey, out var files) || files.IsEmpty)
        {
            return Task.FromResult(string.Empty);
        }

        var sb = new StringBuilder();
        foreach (var (path, content) in files)
        {
            sb.AppendLine($"diff --git a/{path} b/{path}");
            sb.AppendLine($"--- a/{path}");
            sb.AppendLine($"+++ b/{path}");
            sb.AppendLine("@@ -0,0 +1,1 @@");
            var firstLine = content.Split('\n').FirstOrDefault()?.TrimEnd('\r') ?? "";
            sb.AppendLine($"+{firstLine}");
        }
        return Task.FromResult(sb.ToString());
    }

    public Task<string> GitCommit(string message, string? worktreeId = null, CancellationToken ct = default)
    {
        var sha = shared.NextSha();
        shared.Commits.Enqueue((worktreeId ?? "main", message, sha));
        return Task.FromResult(sha);
    }

    public Task GitPush(string branch, string expectedCommitSha, string? worktreeId = null, CancellationToken ct = default)
    {
        shared.ExecCommands.Enqueue($"git push {branch} {expectedCommitSha}");
        return Task.CompletedTask;
    }

    public Task<string[]> ListFiles(string relativeDir = ".", string? worktreeId = null, CancellationToken ct = default)
    {
        var wtKey = worktreeId ?? "main";
        var files = shared.WorktreeFiles.GetOrAdd(wtKey, static _ =>
        {
            var dict = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            dict["README.md"] = "# WeatherNews\n";
            return dict;
        });

        if (relativeDir is "." or "")
        {
            return Task.FromResult(files.Keys.ToArray());
        }

        var prefix = relativeDir.Trim('/').Replace('\\', '/') + "/";
        return Task.FromResult(files.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray());
    }

    public Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        var wtKey = worktreeId ?? "main";
        var norm = relativePath.Replace('\\', '/').Trim('/');
        if (shared.WorktreeFiles.TryGetValue(wtKey, out var files) && files.TryGetValue(norm, out var content))
        {
            return Task.FromResult(content);
        }

        return Task.FromResult(string.Empty);
    }

    public Task WriteFile(string relativePath, string content, string? worktreeId = null, CancellationToken ct = default)
    {
        var wtKey = worktreeId ?? "main";
        var norm = relativePath.Replace('\\', '/').Trim('/');
        var files = shared.WorktreeFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        files[norm] = content;
        var dirty = shared.DirtyFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        dirty[norm] = content;
        return Task.CompletedTask;
    }

    public Task ApplyEditsRecording(DevBoxRoslynEdit[] edits, string? worktreeId)
    {
        var wtKey = worktreeId ?? "main";
        var files = shared.WorktreeFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var dirty = shared.DirtyFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        foreach (var edit in edits)
        {
            var norm = edit.RelativePath.Replace('\\', '/').Trim('/');
            if (norm.Length > 0 && edit.Source is not null)
            {
                files[norm] = edit.Source;
                dirty[norm] = edit.Source;
            }
        }
        return Task.CompletedTask;
    }

    public Task<DevBoxCommandResult> Exec(
        string executable,
        string[] args,
        string? workingSubdir = null,
        string? worktreeId = null,
        int timeoutSeconds = 300,
        CancellationToken ct = default)
    {
        var fullCmd = $"{executable} {string.Join(' ', args)}";
        shared.ExecCommands.Enqueue(fullCmd);

        if (string.Equals(executable, "dotnet", StringComparison.OrdinalIgnoreCase)
            && args.Length > 0
            && (string.Equals(args[0], "test", StringComparison.OrdinalIgnoreCase)
                || string.Equals(args[0], "build", StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(new DevBoxCommandResult(
                shared.DotnetTestExitCode,
                shared.DotnetTestStdout,
                shared.DotnetTestStderr,
                25));
        }

        if (string.Equals(executable, "git", StringComparison.OrdinalIgnoreCase)
            && args.Length >= 2
            && string.Equals(args[0], "checkout", StringComparison.OrdinalIgnoreCase))
        {
            _activeBranch = args[^1];
        }

        return Task.FromResult(new DevBoxCommandResult(0, "ok", string.Empty, 5));
    }
}

internal sealed class FakeSweRoslynSharedState
{
    public int StateCalls;
    public int SearchCalls;
    public int ApplyEditsCalls;
}

[Neuron("devbox.roslyn")]
internal sealed class FakeSweRoslynNeuron(FakeSweRoslynSharedState shared) : Neuron, IRoslynSolution
{
    public Task<DevBoxRoslynState> State(CancellationToken ct = default)
    {
        Interlocked.Increment(ref shared.StateCalls);
        return Task.FromResult(new DevBoxRoslynState(
            "main",
            null,
            "WeatherNews.slnx",
            Ready: true,
            ProjectCount: 3,
            DocumentCount: 9,
            LoadedReferencesCount: 42,
            ErrorCount: 0,
            WarningCount: 0,
            SnapshotVersion: 1,
            Detail: "Ready",
            UpdatedAt: DateTimeOffset.UtcNow));
    }

    public Task<DevBoxSymbolHit[]> SearchSymbols(string query, int limit = 50, CancellationToken ct = default)
    {
        Interlocked.Increment(ref shared.SearchCalls);
        return Task.FromResult<DevBoxSymbolHit[]>(
        [
            new DevBoxSymbolHit("sym:WeatherEndpoint", "Class", "WeatherEndpoint", "WeatherNews.Api.WeatherEndpoint", "WeatherNews.Api", "WeatherNews.Api/Program.cs", 12),
        ]);
    }

    public Task<DevBoxOutlineItem[]> Outline(string relativePath, CancellationToken ct = default)
        => Task.FromResult<DevBoxOutlineItem[]>(
        [
            new DevBoxOutlineItem("sym:WeatherEndpoint", "Class", "public static class WeatherEndpoint", 12, 0),
        ]);

    public Task<DevBoxCallerHit[]> CallersOf(string symbolId, int limit = 50, CancellationToken ct = default)
        => Task.FromResult<DevBoxCallerHit[]>([]);

    public Task<DevBoxDiagnosticHit[]> Diagnostics(string? relativePath = null, string? projectName = null, int limit = 100, CancellationToken ct = default)
        => Task.FromResult<DevBoxDiagnosticHit[]>([]);

    public Task<DevBoxRoslynEditResult> ApplyEdits(DevBoxRoslynEdit[] edits, CancellationToken ct = default)
    {
        Interlocked.Increment(ref shared.ApplyEditsCalls);
        return Task.FromResult(new DevBoxRoslynEditResult(
            Succeeded: true,
            TouchedFiles: [.. edits.Select(static e => e.RelativePath)],
            Diagnostics: [],
            Diff: string.Empty,
            Detail: "Applied"));
    }
}

internal sealed class FakeSweAspireSharedState
{
    public DevBoxAspireResource[] Resources { get; set; } =
    [
        new DevBoxAspireResource("weathernews-api", "project", "Running", ["http://127.0.0.1:5100"]),
    ];

    public DevBoxAspireSpan[] Traces { get; set; } = [];
    public DevBoxAspireLogLine[] Logs { get; set; } = [];
}

[Neuron("devbox.aspire")]
internal sealed class FakeSweAspireNeuron(FakeSweAspireSharedState shared) : Neuron, IAspireHost
{
    public Task<DevBoxAspireStatus> Start(string? appHostRelativePath = null, string[]? extraArgs = null, CancellationToken ct = default)
        => Task.FromResult(new DevBoxAspireStatus(
            Running: true,
            AppHostPath: appHostRelativePath ?? "WeatherNews.AppHost/WeatherNews.AppHost.csproj",
            OtlpEndpoint: "http://127.0.0.1:4317",
            PreviewBaseUrl: "http://127.0.0.1:5101",
            Resources: shared.Resources,
            ErrorSpanCount: shared.Traces.Count(static t => t.IsError),
            LastError: null,
            UpdatedAt: DateTimeOffset.UtcNow));

    public Task<DevBoxAspireStatus> Stop(CancellationToken ct = default)
        => Task.FromResult(new DevBoxAspireStatus(
            Running: false,
            AppHostPath: null,
            OtlpEndpoint: null,
            PreviewBaseUrl: null,
            Resources: [],
            ErrorSpanCount: 0,
            LastError: null,
            UpdatedAt: DateTimeOffset.UtcNow));

    public Task<DevBoxAspireResource[]> Resources(CancellationToken ct = default)
        => Task.FromResult(shared.Resources);

    public Task<DevBoxAspireSpan[]> Traces(int limit = 100, bool errorsOnly = false, CancellationToken ct = default)
    {
        var items = errorsOnly ? shared.Traces.Where(static t => t.IsError).ToArray() : shared.Traces;
        return Task.FromResult(items);
    }

    public Task<DevBoxAspireLogLine[]> Logs(string? resource = null, int tail = 200, CancellationToken ct = default)
        => Task.FromResult(shared.Logs);
}

internal sealed class FakeSweLlmSharedState
{
    public ConcurrentQueue<string> ReviewReplies { get; } = new();
}

[Neuron("ai.llm")]
internal sealed class FakeSweLlmNeuron(FakeSweLlmSharedState shared) : Neuron, ILLM
{
    public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
        => Task.FromResult(new ModelDescriptor(
            "test",
            "swe-test-model",
            null,
            "1",
            CapabilitySupport.Supported,
            CapabilitySupport.Unsupported,
            CapabilitySupport.Supported,
            32_768));

    public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(new InferenceResult(
            [new AiMessage("assistant", [new AiText("APPROVE")])],
            "stop",
            null,
            "resp-1",
            "swe-test-model"));

    public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(
        InferenceRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return new InferenceUpdate("assistant", [new AiText("APPROVE")], "stop", null, "resp-1", Model: "swe-test-model");
    }

    public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
    {
        if (prompt.Contains("Perform an independent adversarial code review", StringComparison.OrdinalIgnoreCase))
        {
            if (shared.ReviewReplies.TryDequeue(out var scripted))
            {
                return Task.FromResult(scripted);
            }

            return Task.FromResult("APPROVE");
        }

        // Return empty so developer.cs uses its deterministic C# / README scaffold generator.
        return Task.FromResult(string.Empty);
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string prompt,
        string? systemPrompt = null,
        ModelSelection? model = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return "APPROVE";
    }

    public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
        => Task.FromResult("{\"instant\":false}");
}

internal sealed class InMemorySweRelateGraphs : IRelateGraphs
{
    private readonly ConcurrentDictionary<string, InMemorySweRelateGraphStore> _stores = new(StringComparer.Ordinal);

    public IRelateGraphStore For(BrainId brain)
        => _stores.GetOrAdd(brain.Value, static _ => new InMemorySweRelateGraphStore());
}

[Neuron(IRelateGraph.TypeName)]
internal sealed class FakeSweRelateGraphNeuron(IRelateGraphs graphs) : Neuron, IRelateGraph
{
    private IRelateGraphStore Store => graphs.For(Id.Brain);

    public bool IsAvailable => Store.IsAvailable;
    public string? UnavailableReason => Store.UnavailableReason;

    public Task<RelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default)
        => Store.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(maxRows, AllowWrites: false), ct);

    public Task<RelateQueryResult> Mutate(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
        => Store.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(1000, AllowWrites: true), ct);

    public Task<RelateQueryResult> QueryAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
        => Store.QueryAsync(cypher, parameters, ct);

    public Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default)
        => Store.QueryBoundedAsync(cypher, parameters, bounds, ct);

    public Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
        => Store.UpsertNodeAsync(label, keyProperty, keyValue, properties, ct);

    public Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
        => Store.UpsertRelationshipAsync(
            fromLabel,
            fromKeyProperty,
            fromKeyValue,
            relationshipType,
            toLabel,
            toKeyProperty,
            toKeyValue,
            properties,
            ct);

    public Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default)
        => Store.SnapshotAsync(maxNodes, maxRelationships, ct);

    public void Dispose()
    {
    }
}

internal sealed class InMemorySweRelateGraphStore : IRelateGraphStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, RelateGraphNode> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RelateGraphRelationship> _relationships = new(StringComparer.OrdinalIgnoreCase);

    public bool IsAvailable => true;
    public string? UnavailableReason => null;

    public Task<RelateQueryResult> QueryAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
        => QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(1000, AllowWrites: true), ct);

    public Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default)
    {
        _ = bounds;
        _ = ct;
        lock (_gate)
        {
            if (cypher.Contains("MATCH (s:Story", StringComparison.OrdinalIgnoreCase)
                && parameters is not null
                && parameters.TryGetValue("milestone", out var msObj)
                && msObj?.ToString() is { Length: > 0 } milestone)
            {
                var rows = new List<IReadOnlyDictionary<string, object?>>();
                var stories = _nodes.Values
                    .Where(n => n.Labels.Contains("Story", StringComparer.OrdinalIgnoreCase)
                        && string.Equals(n.Properties.GetValueOrDefault("milestoneSlug")?.ToString(), milestone, StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                foreach (var s in stories)
                {
                    var deps = _relationships.Values
                        .Where(r => string.Equals(r.Type, "DEPENDS_ON", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(r.StartNodeElementId, s.ElementId, StringComparison.OrdinalIgnoreCase))
                        .ToArray();

                    if (deps.Length == 0)
                    {
                        rows.Add(BuildStoryRow(s, blockerId: null));
                    }
                    else
                    {
                        foreach (var dep in deps)
                        {
                            var blockerId = _nodes.TryGetValue(dep.EndNodeElementId, out var bNode)
                                ? bNode.Properties.GetValueOrDefault("id")?.ToString()
                                : null;
                            rows.Add(BuildStoryRow(s, blockerId));
                        }
                    }
                }

                string[] cols = ["id", "status", "devBoxId", "ownedPathsCsv", "workerSlot", "blockerId"];
                return Task.FromResult(new RelateQueryResult(cols, rows, 0.2));
            }

            return Task.FromResult(new RelateQueryResult([], [], 0.1));
        }
    }

    public Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            var elementId = $"{label}:{keyValue}";
            var merged = _nodes.TryGetValue(elementId, out var existing)
                ? new Dictionary<string, object?>(existing.Properties, StringComparer.Ordinal)
                : new Dictionary<string, object?>(StringComparer.Ordinal);
            merged[keyProperty] = keyValue;
            if (properties is not null)
            {
                foreach (var (k, v) in properties)
                {
                    merged[k] = v;
                }
            }

            _nodes[elementId] = new RelateGraphNode(elementId, [label], merged);
            return Task.FromResult(new RelateQueryResult([], [], 0.1, NodesCreated: existing is null ? 1 : 0, PropertiesSet: merged.Count));
        }
    }

    public Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            var startId = $"{fromLabel}:{fromKeyValue}";
            var endId = $"{toLabel}:{toKeyValue}";

            if (!_nodes.ContainsKey(startId))
            {
                _nodes[startId] = new RelateGraphNode(
                    startId,
                    [fromLabel],
                    new Dictionary<string, object?>(StringComparer.Ordinal) { [fromKeyProperty] = fromKeyValue });
            }

            if (!_nodes.ContainsKey(endId))
            {
                _nodes[endId] = new RelateGraphNode(
                    endId,
                    [toLabel],
                    new Dictionary<string, object?>(StringComparer.Ordinal) { [toKeyProperty] = toKeyValue });
            }

            var relId = $"{startId}-[{relationshipType}]->{endId}";
            var props = properties is not null
                ? new Dictionary<string, object?>(properties, StringComparer.Ordinal)
                : new Dictionary<string, object?>(StringComparer.Ordinal);

            var created = !_relationships.ContainsKey(relId);
            _relationships[relId] = new RelateGraphRelationship(relId, relationshipType, startId, endId, props);
            return Task.FromResult(new RelateQueryResult([], [], 0.1, RelationshipsCreated: created ? 1 : 0));
        }
    }

    public Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            var nodes = _nodes.Values.Take(maxNodes).ToArray();
            var rels = _relationships.Values.Take(maxRelationships).ToArray();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in _nodes.Values)
            {
                foreach (var l in n.Labels)
                {
                    counts[l] = counts.GetValueOrDefault(l) + 1;
                }
            }

            return Task.FromResult(new RelateGraphSnapshot(nodes, rels, counts, IsAvailable: true));
        }
    }

    public void Dispose()
    {
    }

    private static Dictionary<string, object?> BuildStoryRow(RelateGraphNode s, string? blockerId)
        => new(StringComparer.Ordinal)
        {
            ["id"] = s.Properties.GetValueOrDefault("id"),
            ["status"] = s.Properties.GetValueOrDefault("status"),
            ["devBoxId"] = s.Properties.GetValueOrDefault("devBoxId"),
            ["ownedPathsCsv"] = s.Properties.GetValueOrDefault("ownedPathsCsv"),
            ["workerSlot"] = s.Properties.GetValueOrDefault("workerSlot"),
            ["blockerId"] = blockerId,
        };
}
