using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Confirmation;

public sealed class StorageConfirmationPromptFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task The_storage_gate_asks_by_policy(ConfirmationPolicy policy, string op, bool asks)
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        var a = new FakeStorage("Drive");
        var b = new FakeStorage("Disk");
        var file = a.AddFile(a.Root, "a.txt", "x"u8.ToArray());
        var runner = BuildRunner([new("drive", "Drive", a), new("disk", "Disk", b)]);
        var plan = PlanFor(op, file, a.Root, b.Root);

        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Confirmations.Policy = policy;
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var check = Check(runner, confirmer, plan, Ct);
        await AssertGateOutcomeAsync(os, check, asks);
    }

    private static async Task AssertGateOutcomeAsync(OS os, Task<string?> check, bool asks)
    {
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
        Assert.Equal(!asks, Assert.Single(os.Confirmations.Audit).Skipped);
    }

    private static WritePlan PlanFor(string op, ItemId file, ItemId aRoot, ItemId bRoot) => op switch
    {
        "delete" => WritePlan.Delete(file),
        "cross-move" => WritePlan.Move(file, bRoot),
        "overwrite" => WritePlan.WriteFile(aRoot, "a.txt", "y"u8.ToArray(), ConflictPolicy.Overwrite),
        "create-folder" => WritePlan.CreateFolder(aRoot, "New"),
        "rename" => WritePlan.Rename(file, "b.txt"),
        _ => WritePlan.Copy(file, aRoot),
    };

    private static StorageWriteRunner BuildRunner(CapabilityConnection<IStorage>[] connections) => new(
        async (item, ct) =>
        {
            foreach (var connection in connections)
            {
                try { _ = await connection.Capability.Stat(item, ct); return connection; }
                catch (StorageException ex) { _ = ex; }
            }
            throw new NotFound(item);
        },
        (_, _, _) => Task.FromResult<OperationResult>(new OperationResult.Succeeded()));

    private static async Task<ConfirmationRequested> WaitAny(TestConfirmations confirmations)
        => (await AsyncWait.ForValueAsync(
            () => Task.FromResult(confirmations.Waiting.Count > 0 ? confirmations.Waiting[0] : null),
            found => found is not null,
            message: "Nothing was asked.",
            ct: Ct))!;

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

    [Fact]
    public async Task A_direct_provider_write_uses_the_same_confirmation_policy_before_any_effect()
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

    [Fact]
    public void Delete_copy_names_item_and_storage_and_offers_delete_and_keep()
    {
        var plan = StorageConfirmation.For("p", WritePlan.Delete(new ItemId("x"), permanent: true), false, "report.pdf", "Drive", "Drive", "Root");

        Assert.Equal(("Permanently delete report.pdf?", "This permanently removes report.pdf from Drive. You cannot undo this.", "Delete permanently", "Keep"), (plan.Title, plan.Body, plan.ApproveLabel, plan.DenyLabel));
        Assert.True(plan.Destructive);
    }

    [Theory]
    [InlineData(ConflictPolicy.Fail)]
    [InlineData(ConflictPolicy.Overwrite)]
    public async Task Rename_confirmation_names_the_source_destination_name_and_actual_parent(ConflictPolicy conflict)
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
        if (conflict == ConflictPolicy.Overwrite) { Assert.Contains("If final.txt already exists", prompt.Body, StringComparison.Ordinal); }
        Assert.DoesNotContain(file.Value, prompt.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConflictPolicy.Fail)]
    [InlineData(ConflictPolicy.Overwrite)]
    public async Task A_cross_storage_move_discloses_both_locations_verification_and_source_removal(ConflictPolicy conflict)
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
        if (conflict == ConflictPolicy.Overwrite) { Assert.Contains("If report.txt already exists", prompt.Body, StringComparison.Ordinal); }
        Assert.True(prompt.Destructive);
        Assert.DoesNotContain(file.Value, prompt.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(into.Value, prompt.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trash_confirmation_never_claims_to_delete_permanently()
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

    [Theory]
    [InlineData(WriteKind.Copy)]
    [InlineData(WriteKind.Move)]
    public async Task Same_storage_prompts_identify_the_destination_folder(WriteKind kind)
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
                catch (NotFound ex) { _ = ex; }
            }
            throw new NotFound(item);
        }, (_, _, _) => throw new InvalidOperationException("Prompt rendering must not execute storage writes."));

    [Fact]
    public async Task A_delete_through_context_operations_waits_for_a_person_and_is_refused_when_denied()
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
