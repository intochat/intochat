using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;
using OrleansSdk = Orleans;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Operations;

public sealed class OperationExecutionAndRestartFacts(OperationSilo silo) : IClassFixture<OperationSilo>
{
    [Fact]
    public async Task Cancel_mid_way_ends_cancelled_and_no_progress_is_saved_after_the_cancel()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var b = silo.Connections.B;
        var folder = a.AddFolder(a.Root, "hundred");
        for (var i = 0; i < 100; i++) { a.AddFile(folder, $"f{i:D3}.txt", OperationEntityFacts.Bytes($"file {i}")); }
        b.Delay = TimeSpan.FromMilliseconds(20);
        try
        {
            var operations = silo.Operations("op-cancel");
            var operation = await operations.Start(WritePlan.Copy(folder, b.Inner.Root), ct);
            await AsyncWait.EventuallyAsync(async () => (await silo.Signals("op-cancel", operation.Id, ct)).OfType<OperationProgress>().Count() >= 2, ct: ct);

            await operations.Cancel(operation.Id, ct);
            var progressAtCancel = (await silo.Signals("op-cancel", operation.Id, ct)).OfType<OperationProgress>().Count();

            Assert.IsType<OperationResult.Cancelled>(await OperationEntityFacts.Done(operation));
            var signals = await silo.Signals("op-cancel", operation.Id, ct);
            Assert.Equal(progressAtCancel, signals.OfType<OperationProgress>().Count());
            Assert.IsType<OperationDone>(signals[^1]);
            Assert.DoesNotContain(await b.Inner.Children(b.Inner.Root), item => item.Name == "hundred");
            Assert.Equal(100, (await a.Children(folder)).Count);
        }
        finally { b.Delay = TimeSpan.Zero; }
    }

    [Fact]
    public async Task A_cross_connection_move_through_the_entity_copies_verifies_and_trashes_the_source()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var b = silo.Connections.B.Inner;
        var file = a.AddFile(a.Root, "moved.txt", OperationEntityFacts.Bytes("moving"));
        var operation = await silo.Operations("op-move").Start(WritePlan.Move(file, b.Root), ct);

        Assert.IsType<OperationResult.Succeeded>(await OperationEntityFacts.Done(operation));
        Assert.Equal("moving", await b.ReadText((await b.Children(b.Root)).Single(item => item.Name == "moved.txt").Id, ct));
        Assert.DoesNotContain(await a.Children(a.Root), item => item.Name == "moved.txt");
    }

    [Fact]
    public async Task The_gate_is_asked_and_a_refusal_ends_failed_denied_with_nothing_written()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var operation = await silo.Operations("op-gate").Start(WritePlan.CreateFolder(a.Root, "Denied-folder"), ct);
        var state = (await silo.Entity("op-gate", operation.Id).Get())!;
        var inbox = NeuronHosting.Get<IConfirmationInbox>(silo.Services, IConfirmationRequests.Of(new BrainId("op-gate")));
        var edge = silo.Services.GetRequiredService<EdgeAuthority>();
        using (edge.Enter(edge.Stand(edge.Person("person", "person", new BrainId("op-gate")), Standing.Owner)))
        {
            await inbox.Resolve(state.ApprovalPlanId!, approve: false);
        }

        Assert.Equal("declined", Assert.IsType<OperationResult.Failed>(await OperationEntityFacts.Done(operation)).Code);
        Assert.DoesNotContain(await a.Children(a.Root), item => item.Name == "Denied-folder");
    }

    [Fact]
    public async Task A_hosted_neuron_starts_operations_through_its_context_with_itself_as_origin()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var writer = NeuronHosting.Get<IWriter>(silo.Services, NeuronId.Parse("op-ctx/probe.writer/w1"));
        var id = new OperationId(await writer.CreateFolder(a.Root.Value, "From-context"));

        var result = (await OperationWait.For(OperationEntityFacts.Query(silo, "op-ctx"), id, ct)).Result!;
        Assert.IsType<OperationResult.Succeeded>(result);
        Assert.Equal("op-ctx/probe.writer/w1", (await silo.Entity("op-ctx", id).Get())!.Origin);
        Assert.Contains(await a.Children(a.Root), item => item.Name == "From-context");
    }
}

public sealed class OperationRestartFacts(OperationSilo silo) : IClassFixture<OperationSilo>
{
    [Fact]
    public async Task APendingApprovalIsInterruptedAfterTheDriverEndsAndTheEndpointChanges()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        await using var restarting = new OperationSilo();
        await restarting.InitializeAsync();
        const string brain = "op-new-endpoint";
        var operation = await restarting.Operations(brain).Start(WritePlan.CreateFolder(restarting.Connections.A.Root, "Waiting-for-human"), ct);
        var before = (await restarting.Entity(brain, operation.Id).Get())!;
        Assert.Equal(OperationPhase.AwaitingApproval, before.Phase);
        Assert.Equal(OperationSilo.DriverLifetime, before.DriverLifetime);

        var previousAddress = restarting.Services.GetRequiredService<OrleansSdk.Runtime.ILocalSiloDetails>().SiloAddress;
        await restarting.Restart(ct);
        var address = restarting.Services.GetRequiredService<OrleansSdk.Runtime.ILocalSiloDetails>().SiloAddress;
        Assert.Equal(OperationSilo.DriverLifetime, before.Driver);
        Assert.NotEqual(previousAddress.Endpoint, address.Endpoint);
        restarting.DriverEnded = true;
        await restarting.Entity(brain, operation.Id).Reconcile();
        await restarting.Entity(brain, operation.Id).Reconcile();

        var after = (await restarting.Entity(brain, operation.Id).Get())!;
        Assert.Equal("interrupted", Assert.IsType<OperationResult.Failed>(after.Result).Code);
        Assert.Empty(await restarting.Connections.A.Children(restarting.Connections.A.Root));
        Assert.Single((await restarting.Signals(brain, operation.Id, ct)).OfType<OperationDone>());
    }

    [Fact]
    public async Task A_done_operation_survives_a_silo_restart_and_is_not_run_again_on_reactivation()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var a = silo.Connections.A;
        var operation = await silo.Operations("op-restart").Start(WritePlan.CreateFolder(a.Root, "Kept"), ct);
        Assert.IsType<OperationResult.Succeeded>(await ((OperationHandle)operation).Completion.WaitAsync(TimeSpan.FromSeconds(30), ct));
        var signalsBefore = (await silo.Signals("op-restart", operation.Id, ct)).Count;

        await silo.Restart(ct);

        var state = (await silo.Entity("op-restart", operation.Id).Get())!;
        Assert.Equal((OperationPhase.Done, "op-restart"), (state.Phase, state.Brain));
        Assert.IsType<OperationResult.Succeeded>(state.Result);
        await silo.Entity("op-restart", operation.Id).Reconcile();
        Assert.Single(await a.Children(a.Root), item => item.Name == "Kept");
        Assert.Equal(signalsBefore, (await silo.Signals("op-restart", operation.Id, ct)).Count);
        var waited = await OperationWait.For(new NeuronOperationsQuery(silo.Services, new BrainId("op-restart")), operation.Id, ct);
        Assert.IsType<OperationResult.Succeeded>(waited.Result);
    }
}
