using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Kernel.AspireServer;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Orleans.Testing;
using Grpc.Core;
using IntoChat.OS.Cli;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.Composition.Machine;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.GitHub;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Tests.E2E.Scripts;

// A script is a client of the brain: it follows a signal type from the position the brain keeps for it and calls neurons over
// the kernel's gRPC edge. These journeys run the full OS in process (its Kestrel edge and silo, the test model in place of a
// real one) and prove every event is handled once: across a script crash, a kernel restart, a burst and two scripts.
public sealed class ScriptClientJourneys
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] PoemGrants = ["script.cursor/{0}/poems", "tasks/{0}/*", "ai.ask/{0}/*"];

    // The owner's script file itself, run as `dotnet run` runs it, killed while the agent writes and started again.
    [Fact]
    public async Task TheScriptFile_WritesOneFilePerPoemTask_EvenWhenKilledMidHandling()
    {
        var model = new TestModel { Blocked = true };
        await using var kernel = await ScriptKernel.StartAsync(model);
        await kernel.Approve("poems", PoemGrants);
        await kernel.Approve("feeder", "tasks/{0}/*");
        var folder = kernel.Folder("file");
        using var feeder = kernel.Script("feeder");

        // The brain keeps the script's position from its first connection; the process then continues from it whenever it starts.
        await kernel.Primed("poems");
        await feeder.Get<ITasks>(ITasks.DefaultKey).Create("Write a poem about rain");
        var first = ScriptProcess.Start(kernel, folder);
        try { await kernel.Until(() => model.Calls == 1, "the agent was never asked", TimeSpan.FromMinutes(3)); }
        finally { TestContext.Current.TestOutputHelper!.WriteLine("script output: " + first.Output); }
        first.Kill();
        model.Release();

        using var second = ScriptProcess.Start(kernel, folder);
        await kernel.Until(() => Directory.GetFiles(folder, "*.txt").Length == 1, "no poem file after the restart", TimeSpan.FromMinutes(3));
        await Task.Delay(2000, Ct);
        var file = Assert.Single(Directory.GetFiles(folder, "*.txt"));
        TestContext.Current.TestOutputHelper!.WriteLine($"{Path.GetFileName(file)}: {await File.ReadAllTextAsync(file, Ct)} | model calls {model.Calls}");
        Assert.Contains("Write a poem about rain", await File.ReadAllTextAsync(file, Ct), StringComparison.Ordinal);
        Assert.Equal(1, model.Calls);
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    // The crash point after the effect and before the acknowledgement: the event comes again and finds its file.
    [Fact]
    public async Task ACrashAfterTheFileBeforeTheAck_StillLeavesOneFile()
    {
        var model = new TestModel();
        await using var kernel = await ScriptKernel.StartAsync(model);
        await kernel.Approve("poems", PoemGrants);
        await kernel.Approve("feeder", "tasks/{0}/*");
        var folder = kernel.Folder("crash");
        using var feeder = kernel.Script("feeder");
        await kernel.Primed("poems");

        await feeder.Get<ITasks>(ITasks.DefaultKey).Create("A poem about the sea");
        using (var crashing = kernel.Script("poems"))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Poems.Run(crashing, folder, 1, crashAfterFile: true, Ct));
        }
        Assert.Single(Directory.GetFiles(folder, "*.txt"));

        using var again = kernel.Script("poems");
        var handled = await Poems.Run(again, folder, 1, crashAfterFile: false, Ct);
        TestContext.Current.TestOutputHelper!.WriteLine($"after the crash: handled {handled.Count} (written {handled.Count(h => h.Written)}), files {Directory.GetFiles(folder, "*.txt").Length}, model calls {model.Calls}");
        Assert.False(Assert.Single(handled).Written);
        Assert.Single(Directory.GetFiles(folder, "*.txt"));
        Assert.Equal(1, model.Calls);
    }

    // The kernel (silo and edge) stops while the script waits on the agent, and starts again on the same home.
    [Fact]
    public async Task AKernelRestartMidHandling_LeavesOneFile()
    {
        var model = new TestModel { Blocked = true };
        await using var kernel = await ScriptKernel.StartAsync(model);
        await kernel.Approve("poems", PoemGrants);
        await kernel.Approve("feeder", "tasks/{0}/*");
        var folder = kernel.Folder("restart");
        await kernel.Primed("poems");
        using (var feeder = kernel.Script("feeder")) { await feeder.Get<ITasks>(ITasks.DefaultKey).Create("A poem about snow"); }

        using var script = kernel.Script("poems");
        var running = Poems.Run(script, folder, 1, crashAfterFile: false, Ct, retry: true);
        await kernel.Until(() => model.Calls == 1, "the agent was never asked");
        await kernel.RestartAsync();
        model.Release();
        var handled = await running.WaitAsync(TimeSpan.FromMinutes(2), Ct);
        await Task.Delay(1500, Ct);
        TestContext.Current.TestOutputHelper!.WriteLine($"after the kernel restart: files {Directory.GetFiles(folder, "*.txt").Length}, model calls {model.Calls}, handled {handled.Count}");
        Assert.Single(Directory.GetFiles(folder, "*.txt"));
        Assert.InRange(model.Calls, 1, 2);
    }

    // 1,000 poem tasks in a burst: 1,000 files, none lost and none twice; the position moved to the last one.
    [Fact]
    public async Task ABurstOfAThousand_LosesNoneAndDuplicatesNone()
    {
        const int count = 1000;
        var model = new TestModel();
        await using var kernel = await ScriptKernel.StartAsync(model);
        await kernel.Approve("poems", PoemGrants);
        await kernel.Approve("feeder", "tasks/{0}/*");
        var folder = kernel.Folder("burst");
        await kernel.Primed("poems");
        using var script = kernel.Script("poems");
        var running = Poems.Run(script, folder, count, crashAfterFile: false, Ct);
        var clock = Stopwatch.StartNew();
        using (var feeder = kernel.Script("feeder"))
        {
            var tasks = feeder.Get<ITasks>(ITasks.DefaultKey);
            await Parallel.ForEachAsync(Enumerable.Range(1, count), new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct },
                async (i, _) => await tasks.Create($"Poem {i}"));
        }
        var handled = await running.WaitAsync(TimeSpan.FromMinutes(5), Ct);
        var files = Directory.GetFiles(folder, "*.txt");
        var titles = files.Select(File.ReadAllText).Select(text => text[(text.IndexOf("Poem ", StringComparison.Ordinal) + 5)..]).ToHashSet(StringComparer.Ordinal);
        TestContext.Current.TestOutputHelper!.WriteLine($"burst: {count} created, {handled.Count} handled, {files.Length} files, {titles.Count} distinct titles, {model.Calls} model calls, {clock.ElapsedMilliseconds} ms");
        Assert.Equal(count, files.Length);
        Assert.Equal(count, titles.Count);
        Assert.Equal(count, handled.Select(h => h.Id).Distinct().Count());
        Assert.Equal(count, model.Calls);
    }

    // Two scripts with different names each have their own position and each receive every event.
    [Fact]
    public async Task TwoScripts_EachGetEveryEvent()
    {
        const int count = 50;
        var model = new TestModel();
        await using var kernel = await ScriptKernel.StartAsync(model);
        await kernel.Approve("one", "script.cursor/{0}/one", "tasks/{0}/*");
        await kernel.Approve("two", "script.cursor/{0}/two", "tasks/{0}/*");
        await kernel.Approve("feeder", "tasks/{0}/*");
        await kernel.Primed("one");
        await kernel.Primed("two");
        using var one = kernel.Script("one");
        using var two = kernel.Script("two");
        var a = Collect(one, count);
        var b = Collect(two, count);
        using (var feeder = kernel.Script("feeder"))
        {
            for (var i = 1; i <= count; i++) { await feeder.Get<ITasks>(ITasks.DefaultKey).Create($"Task {i}"); }
        }
        var seenA = await a.WaitAsync(TimeSpan.FromMinutes(2), Ct);
        var seenB = await b.WaitAsync(TimeSpan.FromMinutes(2), Ct);
        TestContext.Current.TestOutputHelper!.WriteLine($"one saw {seenA.Count} ({seenA.Distinct().Count()} distinct), two saw {seenB.Count} ({seenB.Distinct().Count()} distinct)");
        Assert.Equal(count, seenA.Distinct().Count());
        Assert.Equal(seenA, seenB);
    }

    // A stopped script continues past the history window: with a window of five signals, six hundred tasks created while it is
    // stopped (checkpoints run meanwhile) all reach it when it starts, with no DataLoss. HeldSynapseFacts proves the pin alone.
    [Fact]
    public async Task AStoppedScript_ResumesPastTheHistoryWindow_WithoutDataLoss()
    {
        const int count = 600;
        var window = new Dictionary<string, string?>
        {
            ["IntoChatOS:Signalling:Retention:HistoryWindowSignals"] = "5",
            ["IntoChatOS:Signalling:Retention:HistoryWindowAge"] = "00:00:00",
        };
        await using var kernel = await ScriptKernel.StartAsync(new TestModel(), settings: window);
        await kernel.Approve("late", "script.cursor/{0}/late", "tasks/{0}/*");
        await kernel.Approve("feeder", "tasks/{0}/*");
        await kernel.Primed("late");
        using (var feeder = kernel.Script("feeder"))
        {
            var tasks = feeder.Get<ITasks>(ITasks.DefaultKey);
            for (var i = 1; i <= count; i++) { await tasks.Create($"Task {i}"); }
        }
        using var late = kernel.Script("late");
        var seen = await Collect(late, count).WaitAsync(TimeSpan.FromMinutes(3), Ct);
        Log($"stopped through {count} tasks: received {seen.Count} ({seen.Distinct().Count()} distinct) from #{seen.Min()} to #{seen.Max()}");
        Assert.Equal(count, seen.Distinct().Count());
    }

    // A script with no grants is refused before any signal; one granted only its cursor is refused the task board.
    [Fact]
    public async Task AScriptWithoutApproval_IsRefused()
    {
        await using var kernel = await ScriptKernel.StartAsync(new TestModel());
        using var stranger = kernel.Script("stranger");
        var follow = await Assert.ThrowsAsync<RpcException>(async () => { await foreach (var _ in stranger.On<TasksChanged>(ct: Ct)) { } });
        await kernel.Approve("cursoronly", "script.cursor/{0}/cursoronly");
        using var narrow = kernel.Script("cursoronly");
        var call = await Assert.ThrowsAsync<RpcException>(() => narrow.Get<ITasks>(ITasks.DefaultKey).Create("Not allowed"));
        TestContext.Current.TestOutputHelper!.WriteLine($"no grants: {follow.StatusCode} {follow.Status.Detail}");
        TestContext.Current.TestOutputHelper!.WriteLine($"cursor only, ITasks.Create: {call.StatusCode} {call.Status.Detail}");
        Assert.Equal(StatusCode.PermissionDenied, follow.StatusCode);
        Assert.Equal(StatusCode.PermissionDenied, call.StatusCode);
    }

    // examples/scripts/review-pull-requests.cs against FakeGitHub through the real signed webhook ingress and the repository connection.
    private const string Secret = "script-github-webhook-secret-0123456789";
    private const string Review = "review-pull-requests.cs";
    // What the person approves: the script's position, the repository connection, the agent call, and the policies neuron the
    // github.review.submit guard asks (Allow and Release; changing rules stays person-only).
    private static readonly string[] ReviewGrants = ["script.cursor/{0}/pr-review", "github/{0}/connection/github/main", "ai.ask/{0}/*", "policies/{0}/default"];
    private static readonly Dictionary<string, string> TestModelChoice = new() { ["REVIEW_MODEL"] = "" };   // "" = the brain's default

    private static string Sha(char c) => new(c, 40);

    private static string Mark(string sha) => $"<!-- intochat review {sha} -->";

    private static async Task<ScriptKernel> ReviewKernel(TestModel model, int pullRequests = 1)
    {
        var kernel = await ScriptKernel.StartAsync(model, github =>
        {
            github.WebhookSecret(Secret).Repository("intochat/os", repositoryId: 64321, installationId: 9102);
            for (var n = 1; n <= pullRequests; n++)
            {
                github.PullRequest("intochat/os", n, Sha((char)('a' + (n % 20))), title: $"Change {n}", author: "alice", diff: $"+ line {n}\n- old {n}");
            }
        });
        await kernel.GitHub.ConnectAsync(kernel.Runtime, new BrainId(kernel.Scope), "intochat/os", ct: Ct);
        await kernel.Approve("pr-review", ReviewGrants);
        await kernel.Primed("pr-review");
        return kernel;
    }

    private static async Task Deliver(ScriptKernel kernel, string action, int number, string sha, bool draft = false)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            action,
            number,
            installation = new { id = 9102L },
            repository = new { id = 64321L, name = "os", owner = new { login = "intochat" } },
            pull_request = new { number, draft, user = new { login = "alice" }, head = new { sha } },
        });
        var accepted = await kernel.GitHub.DeliverAsync(kernel.Runtime, new BrainId(kernel.Scope), "pull_request", payload, Secret, Ct);
        Assert.Equal(WebhookDeliveryResult.Accepted, accepted);
    }

    private static void Log(string text) => TestContext.Current.TestOutputHelper!.WriteLine(text);

    // Waits as Until does, and shows what the script printed when it does not happen.
    private static async Task Until(ScriptKernel kernel, ScriptProcess script, Func<bool> done, string otherwise)
    {
        try { await kernel.Until(done, otherwise, TimeSpan.FromMinutes(3)); }
        catch (TimeoutException) { Log("script output: " + script.Output); throw; }
    }

    // One review per head: a redelivered webhook for the same head posts nothing; a new push is reviewed; drafts and closed
    // pull requests are skipped. Every review carries the head's mark and went through IRepository.SubmitReview.
    [Fact]
    public async Task TheReviewScript_ReviewsEachHeadOnce_AndAgainAfterANewPush()
    {
        var model = new TestModel();
        await using var kernel = await ReviewKernel(model, pullRequests: 1);
        kernel.GitHub.PullRequest("intochat/os", 2, Sha('d'), title: "Work in progress", isDraft: true);
        using var script = ScriptProcess.Start(kernel, Review, [], TestModelChoice, supervised: true);

        await Deliver(kernel, "opened", 1, Sha('b'));
        await Until(kernel, script, () => kernel.GitHub.SubmittedReviews.Count == 1, "the pull request was never reviewed");
        await Deliver(kernel, "opened", 1, Sha('b'));
        await Deliver(kernel, "synchronize", 1, Sha('b'));
        await Deliver(kernel, "opened", 2, Sha('d'), draft: true);
        await Task.Delay(4000, Ct);
        Assert.Single(kernel.GitHub.SubmittedReviews);

        kernel.GitHub.PullRequest("intochat/os", 1, Sha('e'), title: "Change 1", author: "alice", diff: "+ second push");
        await Deliver(kernel, "synchronize", 1, Sha('e'));
        await kernel.Until(() => kernel.GitHub.SubmittedReviews.Count == 2, "the new push was never reviewed");
        kernel.GitHub.PullRequest("intochat/os", 1, Sha('e'), title: "Change 1", isOpen: false);
        await Deliver(kernel, "closed", 1, Sha('e'));
        await Task.Delay(3000, Ct);

        var reviews = kernel.GitHub.SubmittedReviews;
        foreach (var review in reviews) { Log($"review #{review.Number} head {review.HeadSha[..7]} {review.Verdict}: {review.Body.Replace('\n', ' ')}"); }
        Log($"reviews {reviews.Count}, model calls {model.Calls}, script starts {script.Starts}\nscript output: {script.Output}");
        Assert.Equal(2, reviews.Count);
        Assert.Equal([Sha('b'), Sha('e')], reviews.Select(r => r.HeadSha));
        Assert.All(reviews, r => Assert.Contains(Mark(r.HeadSha), r.Body, StringComparison.Ordinal));
        Assert.Equal(2, model.Calls);
    }

    // Crash before posting: the script dies while the agent answers; the restarted script posts once with the kept answer.
    [Fact]
    public async Task TheReviewScript_KilledBeforePosting_PostsOnce()
    {
        var model = new TestModel { Blocked = true };
        await using var kernel = await ReviewKernel(model);
        await Deliver(kernel, "opened", 1, Sha('b'));
        var first = ScriptProcess.Start(kernel, Review, [], TestModelChoice);
        await kernel.Until(() => model.Calls == 1, "the agent was never asked", TimeSpan.FromMinutes(3));
        first.Dispose();
        model.Release();
        using var second = ScriptProcess.Start(kernel, Review, [], TestModelChoice);
        await kernel.Until(() => kernel.GitHub.SubmittedReviews.Count == 1, "no review after the restart", TimeSpan.FromMinutes(3));
        await Task.Delay(3000, Ct);
        Log($"killed before posting: reviews {kernel.GitHub.SubmittedReviews.Count}, model calls {model.Calls}");
        Assert.Single(kernel.GitHub.SubmittedReviews);
        Assert.Equal(1, model.Calls);
    }

    // Crash after posting, before the acknowledgement: GitHub has the review but its answer is lost, so the script ends without
    // acknowledging. The event comes again, the script finds its mark among the pull request's reviews and posts nothing.
    [Fact]
    public async Task TheReviewScript_PostedButAnswerLost_DoesNotPostTwice()
    {
        var model = new TestModel();
        await using var kernel = await ReviewKernel(model);
        kernel.GitHub.LoseReviewResponses = 1;
        using var script = ScriptProcess.Start(kernel, Review, [], TestModelChoice, supervised: true);
        await Deliver(kernel, "opened", 1, Sha('b'));
        await kernel.Until(() => kernel.GitHub.SubmittedReviews.Count == 1 && script.Starts >= 2, "the script never ended and started again", TimeSpan.FromMinutes(3));
        await Task.Delay(6000, Ct);
        Log($"answer lost after posting: reviews {kernel.GitHub.SubmittedReviews.Count}, model calls {model.Calls}, script starts {script.Starts}");
        Assert.Single(kernel.GitHub.SubmittedReviews);
        Assert.Equal(1, model.Calls);
    }

    // The kernel restarts while the agent writes the review; the supervised script reconnects and the review is posted once.
    [Fact]
    public async Task TheReviewScript_KernelRestartMidReview_PostsOnce()
    {
        var model = new TestModel { Blocked = true };
        await using var kernel = await ReviewKernel(model);
        using var script = ScriptProcess.Start(kernel, Review, [], TestModelChoice, supervised: true);
        await Deliver(kernel, "opened", 1, Sha('b'));
        await kernel.Until(() => model.Calls == 1, "the agent was never asked", TimeSpan.FromMinutes(3));
        await kernel.RestartAsync();
        model.Release();
        await kernel.Until(() => kernel.GitHub.SubmittedReviews.Count == 1, "no review after the kernel restart", TimeSpan.FromMinutes(3));
        await Task.Delay(4000, Ct);
        Log($"kernel restart mid-review: reviews {kernel.GitHub.SubmittedReviews.Count}, model calls {model.Calls}, script starts {script.Starts}");
        Assert.Single(kernel.GitHub.SubmittedReviews);
        Assert.InRange(model.Calls, 1, 2);
    }

    // 20 pull requests opened at once: 20 reviews, one per pull request, none twice.
    [Fact]
    public async Task TheReviewScript_TwentyPullRequestsInABurst_EachReviewedOnce()
    {
        const int count = 20;
        var model = new TestModel();
        await using var kernel = await ReviewKernel(model, pullRequests: count);
        using var script = ScriptProcess.Start(kernel, Review, [], TestModelChoice, supervised: true);
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(1, count).Select(n => Deliver(kernel, "opened", n, Sha((char)('a' + (n % 20))))));
        await kernel.Until(() => kernel.GitHub.SubmittedReviews.Count >= count, "not every pull request was reviewed", TimeSpan.FromMinutes(3));
        await Task.Delay(3000, Ct);
        var reviews = kernel.GitHub.SubmittedReviews;
        Log($"burst: {count} opened, {reviews.Count} reviews, {reviews.Select(r => r.Number).Distinct().Count()} distinct pull requests, {model.Calls} model calls, {clock.ElapsedMilliseconds} ms");
        Assert.Equal(count, reviews.Count);
        Assert.Equal(count, reviews.Select(r => r.Number).Distinct().Count());
    }

    // A script hears only publishers it is approved for: without the repository grant it receives no pull request signal, while
    // the approved script receives the same event.
    [Fact]
    public async Task AScript_HearsOnlyPublishersItIsApprovedFor()
    {
        await using var kernel = await ReviewKernel(new TestModel());
        await kernel.Approve("deaf", "script.cursor/{0}/deaf", "tasks/{0}/*");
        await kernel.Primed("deaf");
        using var deaf = kernel.Script("deaf");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var heard = new List<long>();
        var listening = Task.Run(async () =>
        {
            try { await foreach (var e in deaf.On<PullRequestChanged>(ct: stop.Token)) { heard.Add(e.Id); } }
            catch (OperationCanceledException) { }
            catch (RpcException error) when (error.StatusCode == StatusCode.Cancelled) { }
        }, Ct);
        await Deliver(kernel, "opened", 1, Sha('b'));
        await listening;
        using var approved = kernel.Script("pr-review");
        var first = await approved.On<PullRequestChanged>(ct: Ct).FirstAsync(Ct);
        Log($"not approved for the repository: heard {heard.Count} pull request signals");
        Log($"approved script: heard #{first.Signal.Number} from {first.Publisher}");
        Assert.Empty(heard);
        Assert.Equal(1, first.Signal.Number);
    }

    // Phase 4 Scrum Master journey: LinearIssueChanged with Blocks -> RelateDB Cypher 25 graph -> UserMessageReceived
    // -> Scrum Master queries RelateDB + calls IAgentAsk (with Linear MCP toolSources) + replies via ReplyTurn,
    // and appears in IDebuggerReads.Topology() as script.scrum-master.
    [Fact]
    public async Task ScrumMasterJourney_SyncsLinearBlockersToRelateDb_AnswersUserMessage_AndAppearsInTopology()
    {
        var model = new TestModel();
        await using var kernel = await ScriptKernel.StartAsync(model);
        await kernel.Approve(
            "scrum-master",
            "script.cursor/{0}/scrum-master",
            "linear/{0}/*",
            "relate.graph/{0}/*",
            "conversation/{0}/*",
            "ai.ask/{0}/*");
        await kernel.Approve("feeder", "conversation/{0}/*", "creator.reads/{0}/*");
        await kernel.Primed("scrum-master");

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var syncedIssue = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var repliedTurn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var scrumBrain = kernel.Script("scrum-master");
        using var feeder = kernel.Script("feeder");
        var scrumLoop = Task.Run(async () =>
        {
            var graph = scrumBrain.Get<IRelateGraph>();
            try
            {
                await foreach (var e in scrumBrain.On(
                    from: (NeuronId?)null,
                    [typeof(LinearIssueChanged), typeof(LinearCommentAdded), typeof(UserMessageReceived)],
                    ct: stop.Token))
                {
                    switch (e.Signal)
                    {
                        case LinearIssueChanged issue:
                            await graph.QueryAsync(
                                "MERGE (i:Issue {identifier: $identifier}) SET i.title = $title, i.state = $state RETURN i",
                                new Dictionary<string, object?>
                                {
                                    ["identifier"] = issue.Identifier,
                                    ["title"] = issue.Title,
                                    ["state"] = issue.State ?? "",
                                },
                                stop.Token);
                            foreach (var blocked in issue.Blocks ?? [])
                            {
                                await graph.QueryAsync(
                                    "MERGE (a:Issue {identifier: $from}) MERGE (b:Issue {identifier: $to}) MERGE (a)-[:BLOCKS]->(b) RETURN a, b",
                                    new Dictionary<string, object?> { ["from"] = issue.Identifier, ["to"] = blocked },
                                    stop.Token);
                            }
                            syncedIssue.TrySetResult();
                            break;

                        case UserMessageReceived msg when msg.Text.Contains("@scrum", StringComparison.OrdinalIgnoreCase):
                            var blockers = await graph.QueryAsync(
                                "MATCH (a:Issue)-[:BLOCKS]->(b:Issue) RETURN a.identifier AS blocker, b.identifier AS blocked",
                                ct: stop.Token);
                            var summary = blockers.Succeeded && blockers.Rows.Count > 0
                                ? string.Join("; ", blockers.Rows.Select(r => $"{r.GetValueOrDefault("blocker")} blocks {r.GetValueOrDefault("blocked")}"))
                                : "none";
                            var reply = await scrumBrain.Get<IAgentAsk>($"scrum-{msg.Id.Value}-{msg.Entry.Value}")
                                .Ask("You are a Scrum Master.", $"{msg.Text} | Blockers: {summary}", toolSources: ["connection/mcp/linear"]);
                            var conversation = scrumBrain.Get<IConversation>(IConversation.KeyOf(msg.Id));
                            if (!string.IsNullOrWhiteSpace(msg.RunId))
                            {
                                await conversation.ReplyTurn(msg.RunId, reply, agentId: "scrum-master");
                            }
                            else
                            {
                                await conversation.Post(reply, $"scrum-{msg.Entry.Value}");
                            }
                            repliedTurn.TrySetResult();
                            break;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (RpcException error) when (error.StatusCode == StatusCode.Cancelled) { }
        }, Ct);

        // Give the Follow stream a moment to register in the brain's active script registry.
        var debugger = feeder.Get<IDebuggerReads>();
        await ScriptKernel.Until(async () =>
        {
            var topology = await debugger.Topology();
            return topology.Nodes.Any(n => n.Id == "script.scrum-master")
                || topology.Scripts.Any(s => s.Id == "script.scrum-master" || s.Name == "scrum-master");
        }, "script.scrum-master never appeared in IDebuggerReads.Topology()", TimeSpan.FromSeconds(20));

        // 1. Publish a LinearIssueChanged signal with a [:BLOCKS] relation into the brain journal.
        var journal = kernel.Runtime.Services.GetRequiredService<IBrainJournalWriter>();
        var linearPublisher = new NeuronId(kernel.Runtime.Brain, "linear", "connection/linear/main");
        var issueChanged = new LinearIssueChanged(
            IssueId: "issue-1",
            Identifier: "ENG-1",
            Action: "update",
            Version: "1",
            SubjectKey: "linear:org-1:issue:issue-1",
            Title: "Fix token refresh",
            Url: "https://linear.app/acme/issue/ENG-1",
            State: "In Progress",
            Assignee: "Ada",
            Team: "ENG",
            Blocks: ["ENG-2"]);
        var encodedSignal = new JournalSignalWrite(
            "linear.issue-changed",
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(issueChanged, DigitalBrain.Invocation.RuntimeProtocol.Json));
        await journal.Claim(kernel.Scope, Ct);
        await journal.Append(kernel.Scope, null, linearPublisher.ToString(), [encodedSignal], Ct);

        await syncedIssue.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        // 2. Verify RelateDB now contains the [:BLOCKS] relationship via Cypher 25.
        var relate = scrumBrain.Get<IRelateGraph>();
        var graphCheck = await relate.QueryAsync("MATCH (a:Issue)-[:BLOCKS]->(b:Issue) RETURN a.identifier AS blocker, b.identifier AS blocked", ct: Ct);
        if (graphCheck.Succeeded)
        {
            var row = Assert.Single(graphCheck.Rows);
            Assert.Equal("ENG-1", row["blocker"]?.ToString());
            Assert.Equal("ENG-2", row["blocked"]?.ToString());
        }

        // 3. User asks in IConversation -> emits UserMessageReceived -> Scrum Master replies via ReplyTurn.
        var convId = ConversationId.New();
        var conv = feeder.Get<IConversation>(IConversation.KeyOf(convId));
        await conv.Say("Hey @scrum what is blocking ENG-2?");

        await repliedTurn.Task.WaitAsync(TimeSpan.FromSeconds(25), Ct);

        var view = await conv.Read();
        var scrumReply = Assert.Single(view.Entries.OfType<Said>(), s => s.Sender?.AccountId == "scrum-master");
        Assert.Contains("ENG-1 blocks ENG-2", scrumReply.Text, StringComparison.Ordinal);

        // 4. Confirm IDebuggerReads.Topology() exposes script.scrum-master.
        var finalTopology = await debugger.Topology();
        Assert.True(
            finalTopology.Nodes.Any(n => n.Id == "script.scrum-master")
                || finalTopology.Scripts.Any(s => s.Id == "script.scrum-master" || s.Name == "scrum-master"),
            "Expected script.scrum-master to appear in IDebuggerReads.Topology().");

        stop.Cancel();
        await scrumLoop;
    }

    // Phase 5 Sandboxed Named Script Host journey: deploy + auto-start a real C# script via IScriptHost,
    // verify script.<name> appears in IDebuggerReads.Topology(), publish a task signal and prove the
    // sandboxed script reacts through the real brain, then StopAsync and prove it exits and is no longer held.
    [Fact]
    public async Task HostedScriptJourney_DeployAutoStart_ReactsToSignal_AppearsInTopology_AndStopsCleanly()
    {
        var model = new TestModel();
        await using var kernel = await ScriptKernel.StartAsync(model);
        await kernel.Approve(
            "host-caller",
            "workspace.scripts/{0}/*",
            "tasks/{0}/*",
            "creator.reads/{0}/*");

        using var caller = kernel.Script("host-caller");
        var scriptHost = caller.Get<IScriptHost>();
        var tasks = caller.Get<ITasks>();
        var debugger = caller.Get<IDebuggerReads>();

        const string scriptName = "auto-triage";
        var manifest = new SkillManifest(
            Name: scriptName,
            Title: "Auto Triage",
            Summary: "Transitions newly queued tasks into InProgress.",
            EntryScript: "auto-triage.cs",
            AllowedContracts: ["script.cursor", "tasks"],
            SubscribedSignals: ["tasks.changed"]);

        const string scriptSource = """
            using IntoChat.OS.Modules.Apps.Tasks;
            using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

            var tasks = brain.Get<ITasks>();
            await foreach (var e in brain.On<TasksChanged>(ct: ct))
            {
                if (e.Signal.Status != TaskStatus.Queued) { continue; }
                await tasks.Transition(e.Signal.TaskId, TaskStatus.InProgress, "triaged-by-hosted-script");
            }
            """;

        // 1. Deploy and auto-start the C# script skill via IScriptHost.
        var deployed = await scriptHost.DeployAsync(manifest, scriptSource, autoStart: true, Ct);
        Assert.Equal(HostedScriptStatus.Running, deployed.Status);
        Assert.Null(deployed.LastError);

        // 2. Verify script.<name> appears in IDebuggerReads.Topology() while running.
        await ScriptKernel.Until(async () =>
        {
            var topology = await debugger.Topology();
            return topology.Nodes.Any(n => n.Id == $"script.{scriptName}")
                && topology.Scripts.Any(s => s.Id == $"script.{scriptName}" || s.Name == scriptName);
        }, $"script.{scriptName} never appeared in IDebuggerReads.Topology()", TimeSpan.FromSeconds(20));

        // 3. Publish a TasksChanged signal by creating a task; prove the hosted script reacts.
        var created = await tasks.Create("Triage me via hosted script");
        await ScriptKernel.Until(async () =>
        {
            var current = await tasks.Read(created.TaskId);
            return current?.Status == TaskStatus.InProgress;
        }, "Hosted script never reacted to TasksChanged signal", TimeSpan.FromSeconds(25));

        // 4. Stop the hosted script and prove it exits cleanly and is no longer held in Topology.
        var stopped = await scriptHost.StopAsync(scriptName, Ct);
        Assert.Equal(HostedScriptStatus.Stopped, stopped.Status);

        var afterStopTopology = await debugger.Topology();
        Assert.DoesNotContain(afterStopTopology.Nodes, n => n.Id == $"script.{scriptName}");
        Assert.DoesNotContain(afterStopTopology.Scripts, s => s.Id == $"script.{scriptName}" || s.Name == scriptName);
    }

    private static async Task<List<long>> Collect(Brain script, int count)
    {
        var seen = new List<long>();
        await foreach (var e in script.On<TasksChanged>(ct: Ct))
        {
            if (e.Signal.Status != TaskStatus.Queued) { continue; }
            seen.Add(e.Id);
            if (seen.Count == count) { break; }
        }
        return seen;
    }

    // The body of examples/scripts/write-poems.cs, with a crash point the file cannot have, and a stop after count poem tasks.
    private static class Poems
    {
        public sealed record Handled(long Id, bool Written);

        public static async Task<List<Handled>> Run(Brain brain, string folder, int count, bool crashAfterFile, CancellationToken ct, bool retry = false)
        {
            var handled = new List<Handled>();
            var tasks = brain.Get<ITasks>(ITasks.DefaultKey);
            await foreach (var e in brain.On<TasksChanged>(ct: ct))
            {
                if (e.Signal.Status != TaskStatus.Queued) { continue; }
                while (true)
                {
                    try
                    {
                        var task = await tasks.Read(e.Signal.TaskId);
                        if (task is null || !task.Title.Contains("poem", StringComparison.OrdinalIgnoreCase)) { break; }
                        var file = Path.Combine(folder, $"{e.Id}.txt");
                        if (File.Exists(file)) { handled.Add(new(e.Id, false)); break; }
                        var poem = await brain.Get<IAgentAsk>($"poems-{e.Id}").Ask("You are a poet. Answer with four short lines.", task.Title);
                        await File.WriteAllTextAsync(file + ".tmp", poem, ct);
                        File.Move(file + ".tmp", file, overwrite: true);
                        if (crashAfterFile) { throw new InvalidOperationException("crash after the file, before the ack"); }
                        handled.Add(new(e.Id, true));
                        break;
                    }
                    // Only the kernel-restart journey retries in place; the script file lets the process end instead.
                    catch (RpcException) when (retry) { await Task.Delay(500, ct); }
                }
                if (handled.Count == count) { break; }
            }
            return handled;
        }
    }

    // The test model: answers with the question, counts calls, and can hold every answer until released.
    private sealed class TestModel : IChatClient
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public bool Blocked { get; init; }

        public int Calls => Volatile.Read(ref _calls);

        public void Release() => _release.TrySetResult();

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (Blocked) { await _release.Task.WaitAsync(cancellationToken); }
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Lines for: " + messages.Last(m => m.Role == ChatRole.User).Text)) { ModelId = "test" };
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text) { ModelId = "test" };
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    // An examples/scripts file as its own process, the way the owner runs it. Supervised, it is started again whenever it exits, as a
    // host would: a script that meets a failed call ends, and its next start continues from its position.
    private sealed class ScriptProcess : IDisposable
    {
        private readonly System.Text.StringBuilder _output = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly Func<Process> _start;
        private Process _process;

        private ScriptProcess(Func<Process> start)
        {
            _start = start;
            _process = Launch();
        }

        public string Output { get { lock (_output) { return _output.ToString(); } } }

        public int Starts { get; private set; }

        public static ScriptProcess Start(ScriptKernel kernel, string folder) => Start(kernel, "write-poems.cs", [folder]);

        public static ScriptProcess Start(ScriptKernel kernel, string file, string[] args, IReadOnlyDictionary<string, string>? environment = null, bool supervised = false)
        {
            var script = Path.Combine(Repo.Root, "examples", "scripts", file);
            var started = new ScriptProcess(() =>
            {
                var info = new ProcessStartInfo("dotnet", ["run", script, "--", .. args])
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Repo.Root,
                };
                info.Environment["INTOCHAT_BASE"] = kernel.BaseAddress.ToString();
                info.Environment["INTOCHAT_BRAIN"] = kernel.Scope;
                info.Environment[CliProof.PresenceVariable] = kernel.PresenceToken;
                foreach (var (name, value) in environment ?? new Dictionary<string, string>()) { info.Environment[name] = value; }
                return Process.Start(info)!;
            });
            if (supervised) { _ = Task.Run(started.Supervise); }
            return started;
        }

        private Process Launch()
        {
            var process = _start();
            Starts++;
            process.OutputDataReceived += (_, line) => { lock (_output) { _output.AppendLine(line.Data); } };
            process.ErrorDataReceived += (_, line) => { lock (_output) { _output.AppendLine(line.Data); } };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }

        private async Task Supervise()
        {
            while (!_stop.IsCancellationRequested)
            {
                try { await _process.WaitForExitAsync(_stop.Token); } catch (OperationCanceledException) { return; }
                await Task.Delay(1000);
                if (!_stop.IsCancellationRequested) { _process = Launch(); }
            }
        }

        public void Kill()
        {
            if (!_process.HasExited) { _process.Kill(entireProcessTree: true); _process.WaitForExit(10_000); }
        }

        public void Dispose()
        {
            _stop.Cancel();
            Kill();
            _process.Dispose();
            _stop.Dispose();
        }
    }

    private static class Repo
    {
        public static string Root { get; } = Find();

        private static string Find()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "examples", "scripts", "write-poems.cs"))) { dir = dir.Parent; }
            return dir?.FullName ?? throw new DirectoryNotFoundException("examples/scripts/write-poems.cs");
        }
    }

    // The full OS on the local topology with its edge on a fixed loopback port, restartable on the same home.
    private sealed class ScriptKernel : IAsyncDisposable
    {
        private readonly TestModel _model;
        private readonly string _home;
        private readonly int _port;
        private readonly FakeSet _fakes;
        private readonly IReadOnlyDictionary<string, string?> _settings;
        private WebApplication _app = null!;
        private PortLease _ports = null!;

        private ScriptKernel(TestModel model, string home, int port, Action<FakeGitHub>? github, IReadOnlyDictionary<string, string?>? settings)
        {
            _model = model;
            _settings = settings ?? new Dictionary<string, string?>();
            _home = home;
            _port = port;
            _fakes = new FakeSet().GitHub(github);
            Runtime = new KernelRuntime(this);
        }

        // The fake GitHub the kernel's repository connections reach; one instance across restarts, so posted reviews remain.
        public FakeGitHub GitHub => _fakes.Get<FakeGitHub>();

        // The kernel as FakeGitHub's helpers address a runtime: connect a repository, deliver a signed webhook.
        public INeuronRuntime Runtime { get; }

        public Uri BaseAddress => new($"http://127.0.0.1:{_port}");

        public string Scope { get; } = BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;

        public string PresenceToken { get; private set; } = "";

        public static async Task<ScriptKernel> StartAsync(TestModel model, Action<FakeGitHub>? github = null, IReadOnlyDictionary<string, string?>? settings = null)
        {
            var home = Path.Combine(Path.GetTempPath(), "intochat-scripts-e2e-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(home, "run"));
            await File.WriteAllBytesAsync(Path.Combine(home, "run", "presence"), RandomNumberGenerator.GetBytes(32), Ct);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var kernel = new ScriptKernel(model, home, port, github, settings);
            await kernel.Boot();
            return kernel;
        }

        private async Task Boot()
        {
            _ports = PortReservation.ReservePair();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Development",
                ApplicationName = typeof(OperatingSystemModules).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
            });
            builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
            builder.WebHost.UseUrls(BaseAddress.ToString());
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                [IntoChatOSNames.HomeKey] = _home,
                [MachineHosting.IdFileKey] = Path.Combine(_home, "machine-id"),
                [IntoChatOSNames.ShellEnabledKey] = "false",
                [IntoChatOSNames.FrontEnabledKey] = "false",
                [AuthKeys.Posture] = "Open",
                [TopologyContext.SiloPortKey] = _ports.SiloPort.ToString(CultureInfo.InvariantCulture),
            });
            builder.Configuration.AddInMemoryCollection(_settings);
            LocalRunDefaults.Apply(builder.Configuration);
            builder.AddIntoChatOSServer(server => server.AddOperatingSystem(OperatingSystemModules.InProcessModules));
            builder.Services.RemoveAll<IChatClient>();
            builder.Services.AddSingleton<IChatClient>(_model);
            _fakes.Apply(builder.Services);
            // No local runtime, device route or role pins: the agent's question goes to the host's chat client, the test model.
            builder.Services.RemoveAll<IntoChat.OS.Modules.Devices.IDeviceChatRoute>();
            builder.Services.RemoveAll<IntoChat.OS.Modules.Devices.ILocalRuntime>();
            builder.Services.PostConfigure<IntoChat.OS.Modules.AI.AIOptions>(ai =>
            {
                ai.Ollama.Endpoint = null;
                ai.Roles.Device.Clear();
                ai.Roles.Cloud.Clear();
            });
            _app = builder.Build();
            _app.MapIntoChatOSServer();
            await _app.StartAsync(Ct);
            PresenceToken = _app.Services.GetRequiredService<IPresenceProof>().Token;
            using var http = new HttpClient { BaseAddress = BaseAddress };
            await Until(async () => { try { return (await http.GetAsync("/ready", Ct)).IsSuccessStatusCode; } catch (HttpRequestException) { return false; } }, "the kernel never became ready", TimeSpan.FromMinutes(1));
        }

        public async Task RestartAsync()
        {
            await Stop();
            await Boot();
        }

        // The person approves a script: one Run grant per target ("{0}" is the brain).
        public async Task Approve(string script, params string[] targets)
        {
            using var http = new HttpClient { BaseAddress = BaseAddress };
            http.DefaultRequestHeaders.Add(PresenceProof.HeaderName, PresenceToken);
            foreach (var target in targets)
            {
                var grant = Grant.Tuple($"brain:{Scope}", $"app:script.{script}", string.Format(CultureInfo.InvariantCulture, target, Scope), GrantRelations.Run);
                using var response = await http.PostAsJsonAsync($"/brains/{Scope}/grants", grant, Ct);
                Assert.True(response.IsSuccessStatusCode, $"grant {target}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
            }
        }

        // A script's first connection starts at the brain's present: connect once so later events are after its position.
        public async Task Primed(string script)
        {
            using var brain = Script(script);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await foreach (var _ in brain.On<TasksChanged>(ct: stop.Token)) { } }
            catch (OperationCanceledException) { }
            catch (RpcException error) when (error.StatusCode == StatusCode.Cancelled) { }
        }

        public Brain Script(string name) => new(name, BaseAddress, Scope, new CliProof(CliProofKind.Presence, PresenceToken));

        public string Folder(string name) => Directory.CreateDirectory(Path.Combine(_home, "out-" + name)).FullName;

        public Task Until(Func<bool> done, string otherwise, TimeSpan? within = null) => Until(() => Task.FromResult(done()), otherwise, within);

        public static async Task Until(Func<Task<bool>> done, string otherwise, TimeSpan? within = null)
        {
            var deadline = DateTimeOffset.UtcNow + (within ?? TimeSpan.FromSeconds(60));
            while (!await done())
            {
                if (DateTimeOffset.UtcNow > deadline) { throw new TimeoutException(otherwise); }
                await Task.Delay(100, Ct);
            }
        }

        private async Task Stop()
        {
            try { await _app.StopAsync(CancellationToken.None); }
            finally
            {
                await _app.DisposeAsync();
                _ports.Dispose();
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Stop();
            DigitalBrain.Testing.TempDirectory.DeleteIfPresent(_home);
        }

        // What FakeGitHub.ConnectAsync and DeliverAsync use of a runtime, over the running kernel.
        private sealed class KernelRuntime(ScriptKernel kernel) : INeuronRuntime
        {
            public NeuronRuntimeKind Kind => NeuronRuntimeKind.Silo;

            public BrainId Brain => new(kernel.Scope);

            public IServiceProvider Services => kernel._app.Services;

            public DigitalBrain.Access.EdgeAuthority Edge => Services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>();

            public T Get<T>(NeuronId id) where T : class => DigitalBrain.Runtime.Orleans.Hosting.SiloNeurons.Get<T>(Services, id);

            public Task Idle() => Task.CompletedTask;

            // The repository connection's state, written as the silo writes an affine neuron's state ("neuron.host").
            public async Task SeedState(NeuronId id, string json, CancellationToken ct)
            {
                var journal = Services.GetRequiredService<IBrainJournalWriter>();
                await journal.Claim(id.Brain.Value, ct);
                var grain = Orleans.Runtime.GrainId.Create("neuron.host", id.ToString()).ToString();
                await journal.Append(id.Brain.Value, new JournalStateWrite(grain, "github", JournalStateChange.Write, null, System.Text.Encoding.UTF8.GetBytes(json), null), id.ToString(), [], ct);
            }

            public Task Elapse(TimeSpan by, CancellationToken ct) => Task.Delay(by, ct);

            public Task<IReadOnlyList<T>> Signals<T>(NeuronId publisher, CancellationToken ct) where T : Signal => throw new NotSupportedException();

            public Task ApproveAsPerson(string planId, CancellationToken ct) => throw new NotSupportedException();

            public Task Restart(CancellationToken ct) => kernel.RestartAsync();

            public Task Deactivate(NeuronId id) => throw new NotSupportedException();

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
