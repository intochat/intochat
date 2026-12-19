using System.Text;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Kernel;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Capabilities.Storage;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Operations;

public sealed class OperationEntityFacts(OperationSilo silo) : IClassFixture<OperationSilo>
{
    internal static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    internal static async Task<OperationResult> Done(IOperation operation)
        => await ((OperationHandle)operation).Completion.WaitAsync(TimeSpan.FromSeconds(30));

    private sealed record ProbePlan() : OperationPlan(false);

    internal static NeuronOperationsQuery Query(OperationSilo silo, string brain) => new(silo.Services, new BrainId(brain));

    [Fact]
    public async Task StartReturnsACancellableHandleWhileHumanApprovalIsPending()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var operations = silo.Operations("op-wait-human");
        var operation = await operations.Start(WritePlan.CreateFolder(silo.Connections.A.Root, "Waiting-for-human"), ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(OperationSilo.DriverLifetime, (await silo.Entity("op-wait-human", operation.Id).Get())!.DriverLifetime);
        Assert.False(((OperationHandle)operation).Completion.IsCompleted);
        await operations.Cancel(operation.Id, ct);
        Assert.IsType<OperationResult.Cancelled>(await Done(operation));
        Assert.DoesNotContain(await silo.Connections.A.Children(silo.Connections.A.Root), item => item.Name == "Waiting-for-human");
    }

    [Fact]
    public async Task RunningListsAStartedOperation()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var operation = await silo.Operations("op-q-running").Start(new ProbePlan(), ct);
        await operation.Report(0.5);

        var view = (await Query(silo, "op-q-running").Read(operation.Id, ct))!;
        Assert.Equal((operation.Id, "ProbePlan", "fact", 0.5), (view.Id, view.Kind, view.Origin, view.Fraction));
        Assert.Null(view.Result);

        await operation.Complete(new OperationResult.Succeeded());
        var ended = (await Query(silo, "op-q-running").Read(operation.Id, ct))!;
        Assert.IsType<OperationResult.Succeeded>(ended.Result);
    }

    [Fact]
    public async Task ReadReturnsResultAfterComplete()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var operation = await silo.Operations("op-q-read").Start(new ProbePlan(), ct);
        Assert.Null((await Query(silo, "op-q-read").Read(operation.Id, ct))!.Result);

        await operation.Complete(new OperationResult.Succeeded());
        var view = (await Query(silo, "op-q-read").Read(operation.Id, ct))!;
        Assert.IsType<OperationResult.Succeeded>(view.Result);
        Assert.Equal(1d, view.Fraction);
    }

    [Fact]
    public async Task ReadOfUnknownIdIsNull()
    {
        using var platform = TestStamp.Kernel();
        Assert.Null(await Query(silo, "op-q-unknown").Read(new OperationId("op-nope"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ViewCarriesTraceIdOfStart()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var trace = new Trace { TraceId = "trace-of-start", PayerAccountId = "acct", BrainId = "op-q-trace", Origin = new NeuronId(new BrainId("op-q-trace"), "edge", "request") };
        IOperation operation;
        using (TraceContext.Enter(trace)) { operation = await silo.Operations("op-q-trace").Start(new ProbePlan(), ct); }

        Assert.Equal("trace-of-start", (await Query(silo, "op-q-trace").Read(operation.Id, ct))!.TraceId);
    }

    [Fact]
    public async Task Start_saves_the_entity_and_publishes_started_progress_and_done_in_order()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var operation = await silo.Operations("op-order").Start(WritePlan.CreateFolder(a.Root, "New-order"), ct);

        Assert.IsType<OperationResult.Succeeded>(await Done(operation));
        var signals = await silo.Signals("op-order", operation.Id, ct);
        Assert.IsType<OperationStarted>(signals[0]);
        Assert.Contains(signals, signal => signal is OperationProgress);
        Assert.IsType<OperationDone>(signals[^1]);
        Assert.Single(signals.OfType<OperationDone>());
        Assert.All(signals.OfType<OperationProgress>(), progress => Assert.True(signals.IndexOf(progress) is > 0 && signals.IndexOf(progress) < signals.Count - 1));
        Assert.IsType<OperationResult.Succeeded>(Assert.IsType<OperationDone>(signals[^1]).Result);

        var state = (await silo.Entity("op-order", operation.Id).Get())!;
        Assert.Equal((OperationPhase.Done, "fact", nameof(WritePlan)), (state.Phase, state.Origin, state.Kind));
        Assert.NotNull((await a.Children(a.Root)).SingleOrDefault(item => item.Name == "New-order"));
    }

    [Fact]
    public async Task A_dry_run_ends_planned_and_changes_nothing()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var before = (await a.Children(a.Root)).Count;
        var operation = await silo.Operations("op-dry").Start(WritePlan.CreateFolder(a.Root, "Dry") with { DryRun = true }, ct);

        Assert.Single(Assert.IsType<OperationResult.Planned>(await Done(operation)).Steps);
        Assert.Equal(before, (await a.Children(a.Root)).Count);
    }

    [Fact]
    public async Task A_conflict_fails_by_default_and_overwrite_replaces_only_when_explicit()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var folder = a.AddFolder(a.Root, "conflicts");
        var file = a.AddFile(folder, "x.txt", Bytes("original"));
        var operations = silo.Operations("op-conflict");

        var failed = await Done(await operations.Start(WritePlan.WriteFile(folder, "x.txt", Bytes("new")), ct));
        Assert.Equal("conflict", Assert.IsType<OperationResult.Failed>(failed).Code);
        Assert.Equal("original", await a.ReadText(file, ct));

        var renamed = await Done(await operations.Start(WritePlan.WriteFile(folder, "x.txt", Bytes("second"), ConflictPolicy.Rename), ct));
        Assert.IsType<OperationResult.Succeeded>(renamed);
        Assert.Contains(await a.Children(folder), item => item.Name == "x (1).txt");

        var overwritten = await Done(await operations.Start(WritePlan.WriteFile(folder, "x.txt", Bytes("third"), ConflictPolicy.Overwrite), ct));
        Assert.IsType<OperationResult.Succeeded>(overwritten);
        Assert.Equal("third", await a.ReadText((await a.Children(folder)).Single(item => item.Name == "x.txt").Id, ct));
    }

    [Fact]
    public async Task Inline_bytes_are_kept_out_of_the_persisted_plan_and_the_started_signal()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var operation = await silo.Operations("op-inline").Start(WritePlan.WriteFile(a.Root, "secret-inline.txt", Bytes("top secret")), ct);
        await Done(operation);

        var state = (await silo.Entity("op-inline", operation.Id).Get())!;
        Assert.Equal(10, state.InlineLength);
        Assert.StartsWith("sha256:", state.InlineHash, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Bytes("top secret")), state.PlanJson, StringComparison.Ordinal);
        var started = Assert.IsType<OperationStarted>((await silo.Signals("op-inline", operation.Id, ct))[0]);
        Assert.Equal("WritePlan", started.Kind);
    }
}
