using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Operations;
using DigitalBrain.UI;
using DigitalBrain.UI.Confirmation;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Confirmation;

[NeuronAlias("test.confirmer")]
public interface IConfirmer
{
    Task<string> Delete(string item);

    Task<string> Ask(string planId, bool destructive);

    Task Relay(string planId);

    Task<ConfirmationResult> AskPlan(ConfirmationPlan plan);
}

/// <summary>Asks through IConfirmations and IOperations, and tries to relay an approval as itself.</summary>
[Neuron("test.confirmer")]
public sealed class ConfirmerNeuron(IOperations operations, IConfirmations confirmations) : Neuron, IConfirmer
{
    public async Task<string> Delete(string item)
    {
        var operation = (FakeOperation)await operations.Start(WritePlan.Delete(new ItemId(item)), CancellationToken.None);
        return await operation.Completion switch
        {
            OperationResult.Failed failed => "failed:" + failed.Code,
            var other => other.GetType().Name.ToLowerInvariant(),
        };
    }

    public async Task<string> Ask(string planId, bool destructive)
    {
        var result = await confirmations.Confirm(ConfirmationFacts.Plan(planId, destructive), CancellationToken.None);
        return $"{result.Outcome}:{result.Reason}:{result.Skipped}";
    }

    public Task Relay(string planId) => confirmations.Resolve(planId, approve: true, CancellationToken.None);

    public Task<ConfirmationResult> AskPlan(ConfirmationPlan plan) => confirmations.Confirm(plan, CancellationToken.None);
}

// 07-02 (CAP-06, FILES-04, D-03, D-09, D-16, D-19, D-22): the confirmation gate contract, its TestOS implementation and ConfirmView.
public sealed class ConfirmationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static ConfirmationPlan Plan(string id, bool destructive)
        => new(id, destructive ? ConfirmationAction.Delete : ConfirmationAction.Rename, destructive, "Delete a.txt?", "This removes a.txt from Drive. You cannot undo this.", "Delete", "Keep", "a.txt");

    private static async Task<ConfirmationRequested> Waiting(TestConfirmations confirmations, string id)
    {
        for (var i = 0; i < 500; i++)
        {
            if (confirmations.Waiting.FirstOrDefault(pending => pending.PlanId == id) is { } found) { return found; }
            await Task.Delay(10, Ct);
        }
        throw new TimeoutException($"Plan {id} was never asked.");
    }

    [Fact]
    public async Task ConfirmationPoliciesSelfApprovalGuardExpiryAndConfirmView()
    {
        await The_policy_has_exactly_always_destructive_only_never_and_defaults_to_destructive_only();
        await Destructive_only_approves_a_non_destructive_plan_without_asking_and_audits_it_skipped();
        await Never_approves_even_a_destructive_plan_and_still_writes_the_audit_signal();
        await Always_asks_even_a_non_destructive_plan_and_waits_for_a_person();
        await An_app_or_agent_approving_is_denied_self_approval();
        await No_answer_within_five_minutes_expires_on_the_clock();
        await The_first_answer_wins_and_a_second_answer_writes_nothing();
        Confirm_view_is_a_card_with_the_static_expiry_line_and_an_approval_node_resolving_the_plan();
        Confirm_view_for_an_app_or_agent_viewer_cannot_resolve_and_says_it_waits();
        await A_person_clicking_the_rendered_approve_button_approves();
        await An_app_relaying_resolve_itself_is_denied_self_approval();
    }

    private static async Task The_policy_has_exactly_always_destructive_only_never_and_defaults_to_destructive_only()
    {
        Assert.Equal(["DestructiveOnly", "Always", "Never"], Enum.GetNames<ConfirmationPolicy>());
        Assert.Equal(ConfirmationPolicy.DestructiveOnly, default);
        await using var os = OS.Local();
        Assert.Equal(ConfirmationPolicy.DestructiveOnly, os.Confirmations.Policy);
        Assert.Equal(TimeSpan.FromMinutes(5), Plan("p", true).Expiry);
    }

    private static async Task Destructive_only_approves_a_non_destructive_plan_without_asking_and_audits_it_skipped()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local();
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var outcome = await confirmer.Ask("p1", destructive: false);

        Assert.Equal("Approved:None:True", outcome);
        Assert.Empty(os.Confirmations.Requested);
        var audit = Assert.Single(os.Confirmations.Audit);
        Assert.True(audit.Skipped);
        Assert.Equal(PrincipalKind.App, audit.Requester.Kind);
    }

    private static async Task Never_approves_even_a_destructive_plan_and_still_writes_the_audit_signal()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local();
        os.Confirmations.Policy = ConfirmationPolicy.Never;
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var outcome = await confirmer.Ask("p2", destructive: true);

        Assert.Equal("Approved:None:True", outcome);
        var audit = Assert.Single(os.Confirmations.Audit);
        Assert.Equal((ConfirmationOutcome.Approved, true, ConfirmationPolicy.Never), (audit.Outcome, audit.Skipped, audit.Policy));
    }

    private static async Task Always_asks_even_a_non_destructive_plan_and_waits_for_a_person()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Confirmations.Policy = ConfirmationPolicy.Always;
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p3", destructive: false);
        var request = await Waiting(os.Confirmations, "p3");
        Assert.False(asked.IsCompleted);
        Assert.Equal((PrincipalKind.App, ConfirmationPolicy.Always), (request.Requester.Kind, request.Policy));

        await os.Confirmations.Approve("p3");

        Assert.Equal("Approved:None:False", await asked);
        var signals = await os.Journal(new BrainId("ada")).Read(IConfirmationRequests.Of(new BrainId("ada")), 0, SignalPage.MaxLimit, Ct);
        Assert.IsType<ConfirmationRequested>(signals.Signals[0].Signal);
        var resolved = Assert.IsType<ConfirmationResolved>(signals.Signals[1].Signal);
        Assert.Equal(("p3", ConfirmationPrincipal.Person("person")), (resolved.PlanId, resolved.Approver));
    }

    private static async Task An_app_or_agent_approving_is_denied_self_approval()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p4", destructive: true);
        await Waiting(os.Confirmations, "p4");

        os.Confirmations.Current = ConfirmationPrincipal.Agent("agent-7");
        await os.Confirmations.Approve("p4");

        Assert.Equal("Denied:SelfApproval:False", await asked);
        Assert.Equal(PrincipalKind.Agent, Assert.Single(os.Confirmations.Audit).Approver!.Kind);
    }

    private static async Task No_answer_within_five_minutes_expires_on_the_clock()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p5", destructive: true);
        var request = await Waiting(os.Confirmations, "p5");
        Assert.Equal(os.Clock.GetUtcNow() + TimeSpan.FromMinutes(5), request.ExpiresAt);

        os.Clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        await Task.Delay(50, Ct);
        Assert.False(asked.IsCompleted);
        os.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("Expired:Expired:False", await asked);
        await os.Idle();
        Assert.Null(Assert.Single(os.Confirmations.Audit).Approver);
        Assert.Empty(os.Confirmations.Waiting);
    }

    private static async Task The_first_answer_wins_and_a_second_answer_writes_nothing()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p6", destructive: true);
        await Waiting(os.Confirmations, "p6");

        await os.Confirmations.Deny("p6");
        await os.Confirmations.Approve("p6");

        Assert.Equal("Denied:ByPerson:False", await asked);
        Assert.Single(os.Confirmations.Audit);
    }

    // D-19: the card resolves by plan id through the OS inbox surface; no Emit.
    private static void Confirm_view_is_a_card_with_the_static_expiry_line_and_an_approval_node_resolving_the_plan()
    {
        var card = ConfirmView.For("p7", "Delete a.txt?", "This removes a.txt from Drive. You cannot undo this.", TimeSpan.FromMinutes(5), viewerIsHuman: true);

        Assert.Equal(("Delete a.txt?", "This removes a.txt from Drive. You cannot undo this."), (card.Title, card.Body));
        Assert.Equal("This request expires in 5 minutes.", Assert.IsType<Text>(card.Children[0]).Value);
        var approval = Assert.IsType<ApprovalCardNode>(card.Children[1]);
        Assert.Equal((ConfirmView.ApprovalKey, "p7", new Resolve("p7")), (approval.Key, approval.Id, approval.Resolve));
        Assert.DoesNotContain(card.Children, node => node is Button);
    }

    private static void Confirm_view_for_an_app_or_agent_viewer_cannot_resolve_and_says_it_waits()
    {
        var card = ConfirmView.For("p8", "t", "b", TimeSpan.FromMinutes(5), viewerIsHuman: false);

        Assert.Contains(card.Children, node => node is Text { Value: "Waiting for you to approve." });
        Assert.Null(Assert.IsType<ApprovalCardNode>(card.Children[2]).Resolve);
    }

    private static async Task A_person_clicking_the_rendered_approve_button_approves()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local();
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p9", destructive: true);
        var request = await Waiting(os.Confirmations, "p9");
        Assert.Equal(PrincipalKind.App, request.Requester.Kind);
        var card = ConfirmView.For(request.PlanId, request.Plan.Title, request.Plan.Body, request.Plan.Expiry, viewerIsHuman: true);

        os.Confirmations.Current = ConfirmationPrincipal.Person("ada");
        await os.Confirmations.Click(card.Children.OfType<ApprovalCardNode>().Single());

        Assert.Equal("Approved:None:False", await asked);
        Assert.Equal(ConfirmationPrincipal.Person("ada"), Assert.Single(os.Confirmations.Audit).Approver);
        var journal = await os.Journal(new BrainId("ada")).Read(IConfirmationRequests.Of(new BrainId("ada")), 0, SignalPage.MaxLimit, Ct);
        Assert.Contains(journal.Signals, item => item.Signal is ConfirmationRequested);
        Assert.Contains(journal.Signals, item => item.Signal is ConfirmationResolved);
    }

    private static async Task An_app_relaying_resolve_itself_is_denied_self_approval()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var asker = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "asker"));
        var relay = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "relay"));

        var asked = asker.Ask("p10", destructive: true);
        await Waiting(os.Confirmations, "p10");
        await relay.Relay("p10");

        Assert.Equal("Denied:SelfApproval:False", await asked);
        Assert.Equal(PrincipalKind.App, Assert.Single(os.Confirmations.Audit).Approver!.Kind);
    }

    public static TheoryData<ConfirmationPolicy, string, bool> Matrix()
    {
        var data = new TheoryData<ConfirmationPolicy, string, bool>();
        var destructive = new Dictionary<string, bool>
        {
            ["delete"] = true,
            ["cross-move"] = true,
            ["overwrite"] = true,
            ["create-folder"] = false,
            ["rename"] = false,
            ["same-copy"] = false,
        };
        foreach (var (op, isDestructive) in destructive)
        {
            data.Add(ConfirmationPolicy.Always, op, true);
            data.Add(ConfirmationPolicy.DestructiveOnly, op, isDestructive);
            data.Add(ConfirmationPolicy.Never, op, false);
        }
        return data;
    }

    // D-22 policy matrix through the storage operation gate (the same StorageConfirmationGate the runtime's default gate uses).
    [Fact]
    public async Task StorageConfirmationPolicyMatrixAndPromptDescriptions()
    {
        foreach (var row in Matrix())
        {
            await VerifyStorageGatePolicy(row.Data.Item1, row.Data.Item2, row.Data.Item3);
        }
        await A_direct_provider_write_uses_the_same_confirmation_policy_before_any_effect();
        Delete_copy_names_item_and_storage_and_offers_delete_and_keep();
        await Storage_prompts_describe_rename_cross_move_and_same_storage_operations();
        await Trash_confirmation_never_claims_to_delete_permanently();
        await A_delete_through_context_operations_waits_for_a_person_and_is_refused_when_denied();
    }

    private static async Task VerifyStorageGatePolicy(ConfirmationPolicy policy, string op, bool asks)
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        var a = new FakeStorage("Drive");
        var b = new FakeStorage("Disk");
        var file = a.AddFile(a.Root, "a.txt", "x"u8.ToArray());
        var connections = new[] { new CapabilityConnection<IStorage>("drive", "Drive", a), new CapabilityConnection<IStorage>("disk", "Disk", b) };
        var runner = new StorageWriteRunner(async (item, ct) =>
        {
            foreach (var connection in connections)
            {
                try { _ = await connection.Capability.Stat(item, ct); return connection; }
                catch (StorageException) { }
            }
            throw new NotFound(item);
        }, (_, _, _) => Task.FromResult<OperationResult>(new OperationResult.Succeeded()));
        var plan = op switch
        {
            "delete" => WritePlan.Delete(file),
            "cross-move" => WritePlan.Move(file, b.Root),
            "overwrite" => WritePlan.WriteFile(a.Root, "a.txt", "y"u8.ToArray(), ConflictPolicy.Overwrite),
            "create-folder" => WritePlan.CreateFolder(a.Root, "New"),
            "rename" => WritePlan.Rename(file, "b.txt"),
            _ => WritePlan.Copy(file, a.Root),
        };
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Confirmations.Policy = policy;
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var check = Check(runner, confirmer, plan, Ct);
        if (asks)
        {
            var request = await WaitAny(os.Confirmations);
            Assert.DoesNotContain("/", request.Plan.Title + request.Plan.Body, StringComparison.Ordinal);
            await os.Confirmations.Deny(request.PlanId);
            Assert.Equal("The confirmation was denied.", await check);
        }
        else
        {
            Assert.Null(await check);
            Assert.Empty(os.Confirmations.Requested);
        }
        var audit = Assert.Single(os.Confirmations.Audit);
        Assert.Equal(!asks, audit.Skipped);
    }

    private static async Task<ConfirmationRequested> WaitAny(TestConfirmations confirmations)
    {
        for (var i = 0; i < 500; i++)
        {
            if (confirmations.Waiting.Count > 0) { return confirmations.Waiting[0]; }
            await Task.Delay(10, Ct);
        }
        throw new TimeoutException("Nothing was asked.");
    }

    private static async Task<string?> Check(StorageWriteRunner runner, IConfirmer confirmer, WritePlan plan, CancellationToken ct)
    {
        var question = await runner.Confirmation(plan, ct).ConfigureAwait(false);
        var result = await confirmer.AskPlan(question).ConfigureAwait(false);
        return result.Approved ? null : "The confirmation was denied.";
    }

    private static Task<string?> Check(IStorage storage, IConfirmer confirmer, WritePlan plan, CancellationToken ct)
    {
        var runner = new StorageWriteRunner(
            (_, _) => Task.FromResult(new CapabilityConnection<IStorage>("drive", "Drive", storage)),
            (_, _, _) => Task.FromResult<OperationResult>(new OperationResult.Succeeded()));
        return Check(runner, confirmer, plan, ct);
    }

    private static async Task A_direct_provider_write_uses_the_same_confirmation_policy_before_any_effect()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        var storage = new FakeStorage("Drive");
        var file = storage.AddFile(storage.Root, "a.txt", "x"u8.ToArray());
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));
        var checking = Check(storage, confirmer, WritePlan.Delete(file), Ct);
        var request = await WaitAny(os.Confirmations);
        Assert.Contains("a.txt", request.Plan.Title, StringComparison.Ordinal);
        Assert.False(checking.IsCompleted);
        await os.Confirmations.Deny(request.PlanId);
        Assert.Equal("The confirmation was denied.", await checking);
        Assert.Equal("a.txt", (await storage.Stat(file, Ct)).Name);
    }

    private static void Delete_copy_names_item_and_storage_and_offers_delete_and_keep()
    {
        var plan = StorageConfirmation.For("p", WritePlan.Delete(new ItemId("x"), permanent: true), false, "report.pdf", "Drive", "Drive", "Root");

        Assert.Equal(("Permanently delete report.pdf?", "This permanently removes report.pdf from Drive. You cannot undo this.", "Delete permanently", "Keep"), (plan.Title, plan.Body, plan.ApproveLabel, plan.DenyLabel));
        Assert.True(plan.Destructive);
    }

    private static async Task Storage_prompts_describe_rename_cross_move_and_same_storage_operations()
    {
        foreach (var conflict in new[] { ConflictPolicy.Fail, ConflictPolicy.Overwrite })
        {
            await VerifyRenameConfirmation(conflict);
            await VerifyCrossStorageMove(conflict);
        }
        foreach (var kind in new[] { WriteKind.Copy, WriteKind.Move })
        {
            await VerifySameStoragePrompt(kind);
        }
    }

    private static async Task VerifyRenameConfirmation(ConflictPolicy conflict)
    {
        var storage = new FakeStorage("Work Drive");
        var folder = storage.AddFolder(storage.Root, "Invoices");
        var file = storage.AddFile(folder, "draft.txt", "x"u8.ToArray());
        var runner = PromptRunner(new CapabilityConnection<IStorage>("drive", "Work Drive", storage));

        var prompt = await runner.Confirmation(WritePlan.Rename(file, "final.txt", conflict), Ct);

        Assert.Equal("Rename draft.txt to final.txt?", prompt.Title);
        Assert.Equal("final.txt", prompt.TargetLabel);
        Assert.Contains("draft.txt in Invoices on Work Drive", prompt.Body, StringComparison.Ordinal);
        Assert.Contains("final.txt in Invoices on Work Drive", prompt.Body, StringComparison.Ordinal);
        Assert.Equal(conflict == ConflictPolicy.Overwrite, prompt.Destructive);
        if (conflict == ConflictPolicy.Overwrite)
        { Assert.Contains("If final.txt already exists", prompt.Body, StringComparison.Ordinal); }
        Assert.DoesNotContain(file.Value, prompt.Body, StringComparison.Ordinal);
    }

    private static async Task VerifyCrossStorageMove(ConflictPolicy conflict)
    {
        var source = new FakeStorage("Work Drive");
        var target = new FakeStorage("Personal Drive");
        var from = source.AddFolder(source.Root, "Inbox");
        var into = target.AddFolder(target.Root, "Archive");
        var file = source.AddFile(from, "report.txt", "x"u8.ToArray());
        var prompt = await PromptRunner(new("work", "Work Drive", source), new("personal", "Personal Drive", target))
            .Confirmation(WritePlan.Move(file, into, conflict), Ct);

        Assert.Equal(ConfirmationAction.Move, prompt.Action);
        Assert.Contains("report.txt in Inbox on Work Drive", prompt.Body, StringComparison.Ordinal);
        Assert.Contains("report.txt in Archive on Personal Drive", prompt.Body, StringComparison.Ordinal);
        Assert.Contains("verified", prompt.Body, StringComparison.Ordinal);
        Assert.Contains("source is moved to trash", prompt.Body, StringComparison.Ordinal);
        if (conflict == ConflictPolicy.Overwrite)
        { Assert.Contains("If report.txt already exists", prompt.Body, StringComparison.Ordinal); }
        Assert.True(prompt.Destructive);
        Assert.DoesNotContain(file.Value, prompt.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(into.Value, prompt.Body, StringComparison.Ordinal);
    }

    private static async Task Trash_confirmation_never_claims_to_delete_permanently()
    {
        var storage = new FakeStorage("Work Drive");
        var folder = storage.AddFolder(storage.Root, "Invoices");
        var file = storage.AddFile(folder, "report.txt", "x"u8.ToArray());
        var prompt = await PromptRunner(new CapabilityConnection<IStorage>("drive", "Work Drive", storage)).Confirmation(WritePlan.Delete(file), Ct);

        Assert.Equal("Move report.txt to trash?", prompt.Title);
        Assert.Equal("Move to trash", prompt.ApproveLabel);
        Assert.Contains("Invoices on Work Drive", prompt.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot undo", prompt.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("permanently", prompt.Body, StringComparison.Ordinal);
    }

    private static async Task VerifySameStoragePrompt(WriteKind kind)
    {
        var storage = new FakeStorage("Work Drive");
        var from = storage.AddFolder(storage.Root, "Inbox");
        var into = storage.AddFolder(storage.Root, "Archive");
        var file = storage.AddFile(from, "report.txt", "x"u8.ToArray());
        var plan = kind == WriteKind.Copy ? WritePlan.Copy(file, into) : WritePlan.Move(file, into);
        var prompt = await PromptRunner(new CapabilityConnection<IStorage>("drive", "Work Drive", storage)).Confirmation(plan, Ct);

        Assert.Contains("report.txt in Inbox on Work Drive", prompt.Body, StringComparison.Ordinal);
        Assert.Contains("report.txt in Archive on Work Drive", prompt.Body, StringComparison.Ordinal);
        Assert.False(prompt.Destructive);
    }

    private static StorageWriteRunner PromptRunner(params CapabilityConnection<IStorage>[] connections)
        => new(async (item, ct) =>
        {
            foreach (var connection in connections)
            {
                try { _ = await connection.Capability.Stat(item, ct); return connection; }
                catch (NotFound) { }
            }
            throw new NotFound(item);
        }, (_, _, _) => throw new InvalidOperationException("Prompt rendering must not execute storage writes."));

    private static async Task A_delete_through_context_operations_waits_for_a_person_and_is_refused_when_denied()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        var drive = new FakeStorage("Drive");
        var file = drive.AddFile(drive.Root, "a.txt", "x"u8.ToArray());
        os.WithStorage("drive", drive);
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "d"));

        var deleting = confirmer.Delete(file.Value);
        var request = await WaitAny(os.Confirmations);
        await os.Confirmations.Deny(request.PlanId);

        Assert.Equal("failed:declined", await deleting);
        Assert.Equal(("Move a.txt to trash?", ConfirmationAction.Delete), (request.Plan.Title, request.Plan.Action));
        Assert.Contains((await drive.List(drive.Root, new ListQuery(), Ct)).Items, item => item.Name == "a.txt");
    }
}
