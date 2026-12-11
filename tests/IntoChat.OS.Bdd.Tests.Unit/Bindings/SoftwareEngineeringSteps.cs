using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Catalog;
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
using IntoChat.OS.Tests.Support.Fakes.Linear;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Keys;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.SoftwareEngineering;
using IntoChat.SoftwareEngineering.Contracts;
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
                    && issues.Length == expectedCount
                    && Harness.PublishedSignals.OfType<StoryRefinementRequested>().Count() >= expectedCount;
            }
        }, $"Linear project '{projectSlug}' milestone '{milestoneSlug}' with {expectedCount} stories and StoryRefinementRequested signals").ConfigureAwait(false);
    }

    [Then(@"swe architect inspects the Roslyn solution and imports a Mermaid architecture diagram onto the Markdraw canvas")]
    public async Task ThenSweArchitectInspectsRoslynAndImportsMermaidDiagramOntoMarkdrawCanvas()
    {
        var brainId = new BrainId("owner");

        await WaitUntilAsync(async () =>
        {
            if (Harness.RoslynState.StateCalls == 0 || Harness.RoslynState.SearchCalls == 0)
            {
                return false;
            }

            if (!Harness.PublishedSignals.OfType<IssueRefined>().Any(static r => !string.IsNullOrWhiteSpace(r.MermaidDiagram)))
            {
                return false;
            }

            using (Harness.EnterOwner())
            {
                var runs = await Harness.Os.Get<IWork>(new NeuronId(brainId, "ai.work", IWork.DefaultKey)).List().ConfigureAwait(false);
                return runs.Any(static w => string.Equals(w.Owner, "swe:architect", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(w.Phase, "completed", StringComparison.OrdinalIgnoreCase));
            }
        }, "Roslyn inspection, Mermaid diagram synthesis, and swe:architect IWork completion").ConfigureAwait(false);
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

        using (Harness.EnterOwner())
        {
            var runs = await Harness.Os.Get<IWork>(new NeuronId(new BrainId("owner"), "ai.work", IWork.DefaultKey)).List().ConfigureAwait(false);
            if (!runs.Any(w => string.Equals(w.Owner, "swe:developer", StringComparison.OrdinalIgnoreCase)
                && string.Equals(w.Key, opened.LinearIssueId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(w.Phase, "completed", StringComparison.OrdinalIgnoreCase)))
            {
                throw new BddAssertionException($"Expected completed swe:developer IWork run for '{opened.LinearIssueId}'.");
            }
        }

        var wtKey = opened.BranchName.Replace('/', '-');
        if (!Harness.DevBoxState.DirtyFiles.TryGetValue(wtKey, out var writtenFiles) || writtenFiles.IsEmpty)
        {
            throw new BddAssertionException($"Expected committed worktree files on '{opened.BranchName}'.");
        }

        var cleanPrefix = expectedPrefix.TrimEnd('/');
        if (writtenFiles.Keys.Any(path => !path.StartsWith(cleanPrefix + "/", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(path, cleanPrefix, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BddAssertionException(
                $"Expected all committed files inside '{expectedPrefix}', got [{string.Join(", ", writtenFiles.Keys)}].");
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
            var engineerScreen = Harness.Os.Get<IScreen>(new NeuronId(brainId, "app.engineer", "default"));
            _ = await engineerScreen.Open().ConfigureAwait(false);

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
        var engineerScreenId = new NeuronId(brainId, "app.engineer", "default");
        var payload = RuntimeProtocol.SerializeToElement(
            new ApproveEngineerRelease(MilestoneSlug: "weathernews-mvp", ReleaseBranch: "release/weathernews-mvp", DevBoxId: "main", TargetBranch: "main"),
            typeof(ApproveEngineerRelease));

        var refused = false;
        using (Harness.Os.Edge.Enter(Harness.Os.Edge.Agent(new Actor.Person("owner", "owner"), brainId)))
        {
            try
            {
                await Harness.Os
                    .Get<IScreen>(engineerScreenId)
                    .Dispatch(new Command(".", "swe.engineer.approve-release", payload))
                    .ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                refused = true;
            }
        }

        if (!refused)
        {
            throw new BddAssertionException("Expected non-person caller invoking swe.engineer.approve-release to be refused with UnauthorizedAccessException.");
        }
    }

    [When(@"the owner approves the verified release on app.swe-qa")]
    public async Task WhenTheOwnerApprovesTheVerifiedReleaseOnAppSweQa()
    {
        var brainId = new BrainId("owner");
        var engineerScreenId = new NeuronId(brainId, "app.engineer", "default");
        await Harness.Os.Idle().ConfigureAwait(false);

        var payload = RuntimeProtocol.SerializeToElement(
            new ApproveEngineerRelease(MilestoneSlug: "weathernews-mvp", ReleaseBranch: "release/weathernews-mvp", DevBoxId: "main", TargetBranch: "main"),
            typeof(ApproveEngineerRelease));

        using (Harness.EnterOwner())
        {
            await Harness.Os
                .Get<IScreen>(engineerScreenId)
                .Dispatch(new Command(".", "swe.engineer.approve-release", payload))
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
        try
        {
            await AsyncWait.EventuallyAsync(
                async () =>
                {
                    if (await predicate().ConfigureAwait(false)) { return true; }
                    using (Harness.EnterOwner())
                    {
                        var mounted = await Harness.Os
                            .Get<IBehaviorHost>(new NeuronId(new BrainId("owner"), "behavior.host", IBehaviorHost.DefaultKey))
                            .ListMounted()
                            .ConfigureAwait(false);
                        if (mounted.FirstOrDefault(static m => m.Status == BehaviorMountStatus.Faulted) is { } faulted)
                        {
                            throw new BddAssertionException(
                                $"Behavior script '{faulted.ScriptId}' faulted while waiting for {description}: {faulted.LastError}");
                        }
                    }
                    return false;
                },
                TimeSpan.FromMilliseconds(timeoutMs),
                beforeCheck: () => Harness.Os.Idle(),
                ct: TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new BddAssertionException($"Timed out waiting for {description}.");
        }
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
            _ = typeof(RelateDbModule).Assembly;
            _ = typeof(DevBoxModule).Assembly;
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
            var linearBackend = new InMemoryLinearBackend();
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
            services.AddSingleton(linearBackend);
            services.AddSingleton(devBoxState);
            services.AddSingleton(roslynState);
            services.AddSingleton(aspireState);
            services.AddSingleton(llmState);

            SoftwareEngineeringModule.ConfigureServices(services, config);
            CreativeStudioModule.ConfigureServices(services, config);
            MarkdrawModule.ConfigureServices(services, config);
            ShippedShellAppsModule.ConfigureServices(services, config);
            AppsModule.ConfigureServices(services, config);
            DevBoxModule.ConfigureServices(services, config);
            AIModule.ConfigureServices(services, config);
            RoslynModule.ConfigureServices(services, config);
            LinearModule.ConfigureServices(services, config);
            new FakeSet().Grants().Apply(services);

            services.RemoveAll<IRelateGraphs>();
            services.AddSingleton<IRelateGraphs>(relateGraphs);
            services.RemoveAll<ILocalDevBoxExecutor>();
            services.AddSingleton<ILocalDevBoxExecutor>(new FakeLocalDevBoxExecutor(devBoxState, roslynState, aspireState));
            services.RemoveAll<IModelInference>();
            services.AddSingleton<IModelInference>(new ScriptedSweModelInference(llmState));
            services.RemoveAll<ISecretRedactor>();
            services.AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance);
            services.AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner());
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
            os.Register(typeof(AppsModule).Assembly);
            os.Register(typeof(RoslynModule).Assembly);
            os.Register(typeof(RelateDbModule).Assembly);
            os.Register(typeof(AIModule).Assembly);
            os.Register(typeof(IdentityModule).Assembly);
            os.Register(typeof(AuthorityPlainNeurons).Assembly);
            os.Register(typeof(UiModule).Assembly);
            os.Register(typeof(CreativeStudioModule).Assembly);
            os.Register(typeof(MarkdrawModule).Assembly);
            os.Register(typeof(SoftwareEngineeringModule).Assembly);
            os.Register(typeof(SettingsApp).Assembly);
            RegisterNeuronsExcept(os, typeof(LinearModule).Assembly, IConnectionCatalog.TypeName, LinearModule.ManifestName);
            os.Register<FakeLinearCatalog>();
            os.Register<FakeLinearInbound>();

            var marketplaceView = provider.GetRequiredService<MarketplaceView>();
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
                    await foreach (var ev in os.Brain.On(watched, ct: CancellationToken.None).ConfigureAwait(false))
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
            => Os.Edge.Enter(TestCallers.Stand(Os.Edge.Person("owner", "owner", new BrainId("owner")), Standing.Owner));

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
            _cts.Dispose();
            await Os.DisposeAsync().ConfigureAwait(false);
            try
            {
                await _signalCollectorTask.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            }
            catch
            {
                // OS disposed; stream completes cleanly.
            }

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

internal sealed class FakeSweRoslynSharedState
{
    public int StateCalls;
    public int SearchCalls;
    public int ApplyEditsCalls;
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

internal sealed class FakeSweLlmSharedState
{
    public ConcurrentQueue<string> ReviewReplies { get; } = new();
}

internal sealed class FakeLocalDevBoxExecutor(
    FakeSweDevBoxSharedState devBox,
    FakeSweRoslynSharedState roslyn,
    FakeSweAspireSharedState aspire) : ILocalDevBoxExecutor
{
    private string _activeBranch = "main";

    public Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default)
    {
        _ = ct;
        var wtKey = request.WorktreeId ?? "main";
        switch (request.Operation)
        {
            case "ensure-ready":
            case "status":
                return Task.FromResult(new DevBoxAgentResponse(
                    Ok: true,
                    WorkspaceRoot: request.WorkspaceRoot ?? "/work/swe",
                    ActiveBranch: _activeBranch,
                    HeadSha: "sha-0000"));

            case "hibernate":
            case "git-clone":
                return Task.FromResult(new DevBoxAgentResponse(Ok: true, ActiveBranch: request.Branch ?? _activeBranch));

            case "git-init":
                _activeBranch = request.DefaultBranch ?? "main";
                return Task.FromResult(new DevBoxAgentResponse(Ok: true, ActiveBranch: _activeBranch, HeadSha: "sha-0000"));

            case "fork-worktree":
                {
                    var branch = request.Branch ?? "feat/worktree";
                    var wtId = branch.Replace('/', '-');
                    devBox.ForkedBranches.Add(branch);
                    var files = devBox.WorktreeFiles.GetOrAdd(wtId, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                    files.TryAdd("README.md", "# WeatherNews\n\nInitial repository readme.\n");
                    files.TryAdd("WeatherNews.AppHost/WeatherNews.AppHost.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    var lease = new WorktreeLease(wtId, branch, request.BaseRef ?? "main", "sha-base", $".worktrees/{wtId}", DateTimeOffset.UtcNow);
                    return Task.FromResult(new DevBoxAgentResponse(Ok: true, CreatedWorktree: lease));
                }

            case "git-diff":
                {
                    if (!devBox.DirtyFiles.TryGetValue(wtKey, out var files) || files.IsEmpty)
                    {
                        return Task.FromResult(new DevBoxAgentResponse(Ok: true, Diff: string.Empty));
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

                    return Task.FromResult(new DevBoxAgentResponse(Ok: true, Diff: sb.ToString()));
                }

            case "git-commit":
                {
                    var sha = devBox.NextSha();
                    devBox.Commits.Enqueue((wtKey, request.CommitMessage ?? "commit", sha));
                    return Task.FromResult(new DevBoxAgentResponse(Ok: true, CommitSha: sha, HeadSha: sha));
                }

            case "git-push":
                devBox.ExecCommands.Enqueue($"git push {request.Branch} {request.ExpectedCommitSha}");
                return Task.FromResult(new DevBoxAgentResponse(Ok: true));

            case "list-files":
                {
                    var files = devBox.WorktreeFiles.GetOrAdd(wtKey, static _ =>
                    {
                        var d = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        d["README.md"] = "# WeatherNews\n";
                        return d;
                    });

                    if (request.RelativeDir is null or "." or "")
                    {
                        return Task.FromResult(new DevBoxAgentResponse(Ok: true, Files: [.. files.Keys]));
                    }

                    var prefix = request.RelativeDir.Trim('/').Replace('\\', '/') + "/";
                    return Task.FromResult(new DevBoxAgentResponse(Ok: true, Files: [.. files.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))]));
                }

            case "read-file":
                {
                    var norm = (request.RelativePath ?? "").Replace('\\', '/').Trim('/');
                    var content = devBox.WorktreeFiles.TryGetValue(wtKey, out var files) && files.TryGetValue(norm, out var found)
                        ? found
                        : string.Empty;
                    return Task.FromResult(new DevBoxAgentResponse(Ok: true, Content: content));
                }

            case "write-file":
                {
                    var norm = (request.RelativePath ?? "").Replace('\\', '/').Trim('/');
                    var files = devBox.WorktreeFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                    files[norm] = request.Content ?? string.Empty;
                    var dirty = devBox.DirtyFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                    dirty[norm] = request.Content ?? string.Empty;
                    return Task.FromResult(new DevBoxAgentResponse(Ok: true));
                }

            case "exec":
                {
                    var exe = request.Executable ?? "";
                    var args = request.Args ?? [];
                    devBox.ExecCommands.Enqueue($"{exe} {string.Join(' ', args)}");
                    if (string.Equals(exe, "dotnet", StringComparison.OrdinalIgnoreCase)
                        && args.Length > 0
                        && (string.Equals(args[0], "test", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(args[0], "build", StringComparison.OrdinalIgnoreCase)))
                    {
                        return Task.FromResult(new DevBoxAgentResponse(
                            Ok: true,
                            CommandResult: new DevBoxCommandResult(devBox.DotnetTestExitCode, devBox.DotnetTestStdout, devBox.DotnetTestStderr, 25)));
                    }

                    if (string.Equals(exe, "git", StringComparison.OrdinalIgnoreCase)
                        && args.Length >= 2
                        && string.Equals(args[0], "checkout", StringComparison.OrdinalIgnoreCase))
                    {
                        _activeBranch = args[^1];
                    }

                    return Task.FromResult(new DevBoxAgentResponse(Ok: true, CommandResult: new DevBoxCommandResult(0, "ok", string.Empty, 5)));
                }

            case "roslyn.state":
                Interlocked.Increment(ref roslyn.StateCalls);
                return Task.FromResult(new DevBoxAgentResponse(
                    Ok: true,
                    RoslynState: new DevBoxRoslynState("main", request.WorktreeId, "WeatherNews.slnx", true, 3, 9, 42, 0, 0, 1, "Ready", DateTimeOffset.UtcNow)));

            case "roslyn.search":
                Interlocked.Increment(ref roslyn.SearchCalls);
                return Task.FromResult(new DevBoxAgentResponse(
                    Ok: true,
                    Symbols: [new DevBoxSymbolHit("sym:WeatherEndpoint", "Class", "WeatherEndpoint", "WeatherNews.Api.WeatherEndpoint", "WeatherNews.Api", "WeatherNews.Api/Program.cs", 12)]));

            case "roslyn.outline":
                return Task.FromResult(new DevBoxAgentResponse(
                    Ok: true,
                    Outline: [new DevBoxOutlineItem("sym:WeatherEndpoint", "Class", "public static class WeatherEndpoint", 12, 0)]));

            case "roslyn.callers":
                return Task.FromResult(new DevBoxAgentResponse(Ok: true, Callers: []));

            case "roslyn.diagnostics":
                return Task.FromResult(new DevBoxAgentResponse(Ok: true, Diagnostics: []));

            case "roslyn.apply-edits":
                {
                    Interlocked.Increment(ref roslyn.ApplyEditsCalls);
                    var touched = new List<string>();
                    if (request.Edits is not null)
                    {
                        var files = devBox.WorktreeFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                        var dirty = devBox.DirtyFiles.GetOrAdd(wtKey, static _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                        foreach (var edit in request.Edits)
                        {
                            var norm = edit.RelativePath.Replace('\\', '/').Trim('/');
                            if (norm.Length > 0 && edit.Source is not null)
                            {
                                files[norm] = edit.Source;
                                dirty[norm] = edit.Source;
                                touched.Add(norm);
                            }
                        }
                    }

                    return Task.FromResult(new DevBoxAgentResponse(
                        Ok: true,
                        EditResult: new DevBoxRoslynEditResult(true, [.. touched], [], string.Empty, "Applied")));
                }

            case "aspire.start":
                return Task.FromResult(new DevBoxAgentResponse(
                    Ok: true,
                    AspireStatus: new DevBoxAspireStatus(
                        true,
                        request.AppHostPath ?? "WeatherNews.AppHost/WeatherNews.AppHost.csproj",
                        "http://127.0.0.1:4317",
                        "http://127.0.0.1:5101",
                        aspire.Resources,
                        aspire.Traces.Count(static t => t.IsError),
                        null,
                        DateTimeOffset.UtcNow)));

            case "aspire.stop":
                return Task.FromResult(new DevBoxAgentResponse(
                    Ok: true,
                    AspireStatus: new DevBoxAspireStatus(false, null, null, null, [], 0, null, DateTimeOffset.UtcNow)));

            case "aspire.resources":
                return Task.FromResult(new DevBoxAgentResponse(Ok: true, AspireResources: aspire.Resources));

            case "aspire.traces":
                return Task.FromResult(new DevBoxAgentResponse(
                    Ok: true,
                    AspireSpans: request.ErrorsOnly ? aspire.Traces.Where(static t => t.IsError).ToArray() : aspire.Traces));

            case "aspire.logs":
                return Task.FromResult(new DevBoxAgentResponse(Ok: true, AspireLogs: aspire.Logs));

            default:
                return Task.FromResult(new DevBoxAgentResponse(Ok: false, Error: $"Unsupported FakeLocalDevBoxExecutor operation '{request.Operation}'."));
        }
    }
}

internal sealed class ScriptedSweModelInference(FakeSweLlmSharedState llmState) : IModelInference
{
    public bool HasProfile(string name) => false;

    public Task<ModelDescriptor> Describe(ModelSelection? selection, ModelId? model, CancellationToken cancellationToken, string? brainId)
        => Task.FromResult(new ModelDescriptor(
            "test",
            model?.Value ?? "swe-test-model",
            null,
            "1",
            CapabilitySupport.Supported,
            CapabilitySupport.Unsupported,
            CapabilitySupport.Supported,
            32_768));

    public Task<InferenceResult> Generate(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId)
    {
        var prompt = request.Messages.LastOrDefault()?.Content.OfType<AiText>().Select(static t => t.Text).FirstOrDefault() ?? string.Empty;
        var schema = request.Options?.ResponseSchemaJson ?? string.Empty;
        var reply = Classify(prompt, schema);
        return Task.FromResult(new InferenceResult(
            [new AiMessage("assistant", [new AiText(reply)])],
            "stop",
            new InferenceUsage(1, 1, 2),
            "resp-1",
            model?.Value ?? "swe-test-model"));
    }

    public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(
        InferenceRequest request,
        ModelId? model,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        string? brainId)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prompt = request.Messages.LastOrDefault()?.Content.OfType<AiText>().Select(static t => t.Text).FirstOrDefault() ?? string.Empty;
        yield return new InferenceUpdate("assistant", [new AiText(Classify(prompt, string.Empty))], "stop", null, "resp-1", Model: model?.Value ?? "swe-test-model");
        await Task.CompletedTask;
    }

    private string Classify(string prompt, string schema)
    {
        if (schema.Contains("\"stories\"", StringComparison.Ordinal))
        {
            var req = ExtractLine(prompt, "Request:");
            if (req.StartsWith("Always ", StringComparison.OrdinalIgnoreCase)
                || req.StartsWith("Never ", StringComparison.OrdinalIgnoreCase))
            {
                return JsonSerializer.Serialize(new { kind = "rule", ruleText = req });
            }

            if (req.Contains("typo", StringComparison.OrdinalIgnoreCase)
                || req.Contains("single file", StringComparison.OrdinalIgnoreCase)
                || req.Contains("quick fix", StringComparison.OrdinalIgnoreCase))
            {
                return JsonSerializer.Serialize(new { kind = "instant" });
            }

            return JsonSerializer.Serialize(new
            {
                kind = "planned",
                projectSlug = "weathernews",
                milestoneSlug = "weathernews-mvp",
                stories = new object[]
                {
                    new { title = "WeatherNews API & Aspire AppHost", description = "Build WeatherNews.AppHost and WeatherNews.Api endpoints", blockedBy = Array.Empty<int>() },
                    new { title = "WeatherNews Web Frontend", description = "Build WeatherNews.Web frontend consuming WeatherNews.Api", blockedBy = Array.Empty<int>() },
                    new { title = "WeatherNews Reqnroll & Integration Tests", description = "Add WeatherNews.Tests verification and OTel specs", blockedBy = new[] { 0, 1 } },
                },
            });
        }

        if (schema.Contains("\"ownedPaths\"", StringComparison.Ordinal))
        {
            var issue = ExtractLine(prompt, "Issue:");
            var title = ExtractLine(prompt, "Title:");
            string[] ownedPaths = title.Contains("Web", StringComparison.OrdinalIgnoreCase) || issue.EndsWith("-2", StringComparison.Ordinal)
                ? ["WeatherNews.Web/"]
                : title.Contains("Test", StringComparison.OrdinalIgnoreCase) || title.Contains("QA", StringComparison.OrdinalIgnoreCase) || issue.EndsWith("-3", StringComparison.Ordinal)
                    ? ["WeatherNews.Tests/"]
                    : ["WeatherNews.Api/"];

            var feature = $"Feature: {issue}\n  Scenario: Verify {title}\n    Then verification passes";
            var spec = $"# {title}\nPillar 1: Problem statement\nPillar 2: Scope\nOwnedPaths: {string.Join(", ", ownedPaths)}\nPillar 3: Clean Architecture\nPillar 4: Verification\nPillar 5: Telemetry & Rollout\n```gherkin\n{feature}\n```";
            return JsonSerializer.Serialize(new
            {
                ownedPaths,
                dependsOn = Array.Empty<string>(),
                mermaid = "flowchart LR\n  AppHost --> Api\n  Web --> Api",
                specMarkdown = spec,
                featureSkeleton = feature,
                components = new object[]
                {
                    new { id = "apphost", label = "AppHost", color = "#C96442" },
                    new { id = "api", label = "WeatherNews.Api", color = "#D97706" },
                    new { id = "web", label = "WeatherNews.Web", color = "#3D7A5A" },
                },
                edges = new object[]
                {
                    new { from = "apphost", to = "api", label = "hosts" },
                    new { from = "web", to = "api", label = "calls" },
                },
            });
        }

        if (schema.Contains("\"files\"", StringComparison.Ordinal))
        {
            var fenceLine = ExtractLine(prompt, "OwnedPaths:");
            var firstFence = fenceLine.Split([',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "*";
            var cleanPrefix = firstFence.Replace('\\', '/').Trim('/');
            var path = string.IsNullOrEmpty(cleanPrefix) || cleanPrefix == "*"
                ? "README.md"
                : $"{cleanPrefix}/GeneratedFeature.cs";
            var content = path == "README.md"
                ? "# WeatherNews\n\nInstant fix verified.\n"
                : "namespace Generated;\npublic static class FeatureGuard { public static int Check(string? v) => v is null ? 400 : 200; }\n";
            return JsonSerializer.Serialize(new { files = new[] { new { path, content } } });
        }

        if (schema.Contains("\"verdict\"", StringComparison.Ordinal))
        {
            if (llmState.ReviewReplies.TryDequeue(out var scripted))
            {
                return scripted.StartsWith("REJECT", StringComparison.OrdinalIgnoreCase)
                    ? JsonSerializer.Serialize(new { verdict = "ChangesRequested", feedback = scripted })
                    : JsonSerializer.Serialize(new { verdict = "Approved", feedback = "Approved" });
            }

            var passedTests = prompt.Contains("TestExit: 0", StringComparison.Ordinal);
            return passedTests
                ? JsonSerializer.Serialize(new { verdict = "Approved", feedback = "Approved" })
                : JsonSerializer.Serialize(new { verdict = "ChangesRequested", feedback = "dotnet test failed" });
        }

        if (schema.Contains("\"releaseNotes\"", StringComparison.Ordinal))
        {
            return JsonSerializer.Serialize(new { summary = "QA verified.", releaseNotes = "All checks passed." });
        }

        return "APPROVE";
    }

    private static string ExtractLine(string prompt, string prefix)
    {
        foreach (var line in prompt.Split('\n'))
        {
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return line[prefix.Length..].Trim();
            }
        }

        return string.Empty;
    }
}

internal sealed class InMemorySweRelateGraphs : IRelateGraphs
{
    private readonly ConcurrentDictionary<string, InMemorySweRelateGraphStore> _stores = new(StringComparer.Ordinal);

    public IRelateGraphStore For(BrainId brain)
        => _stores.GetOrAdd(brain.Value, static _ => new InMemorySweRelateGraphStore());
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
            if (cypher.Contains("Issue", StringComparison.OrdinalIgnoreCase)
                && parameters is not null
                && parameters.TryGetValue("milestone", out var msObj)
                && msObj?.ToString() is { Length: > 0 } milestone)
            {
                var rows = new List<IReadOnlyDictionary<string, object?>>();
                var issues = _nodes.Values
                    .Where(n => (n.Labels.Contains("Issue", StringComparer.OrdinalIgnoreCase) || n.Labels.Contains("Story", StringComparer.OrdinalIgnoreCase))
                        && string.Equals(n.Properties.GetValueOrDefault("milestoneSlug")?.ToString(), milestone, StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                foreach (var issue in issues)
                {
                    var blockers = _relationships.Values
                        .Where(r => string.Equals(r.Type, "BLOCKS", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(r.EndNodeElementId, issue.ElementId, StringComparison.OrdinalIgnoreCase))
                        .Select(r => _nodes.TryGetValue(r.StartNodeElementId, out var bNode) ? bNode.Properties.GetValueOrDefault("id")?.ToString() : null)
                        .Where(static id => !string.IsNullOrWhiteSpace(id))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();

                    if (blockers.Length == 0)
                    {
                        rows.Add(BuildIssueRow(issue, blockerId: null));
                    }
                    else
                    {
                        foreach (var blockerId in blockers)
                        {
                            rows.Add(BuildIssueRow(issue, blockerId));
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

    private static Dictionary<string, object?> BuildIssueRow(RelateGraphNode n, string? blockerId)
        => new(StringComparer.Ordinal)
        {
            ["id"] = n.Properties.GetValueOrDefault("id"),
            ["status"] = n.Properties.GetValueOrDefault("status"),
            ["devBoxId"] = n.Properties.GetValueOrDefault("devBoxId"),
            ["ownedPathsCsv"] = n.Properties.GetValueOrDefault("ownedPathsCsv"),
            ["workerSlot"] = n.Properties.GetValueOrDefault("workerSlot"),
            ["blockerId"] = blockerId,
        };
}
