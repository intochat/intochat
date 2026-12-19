using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Operations;

public sealed class OperationNeuronApprovalFacts(OperationSilo silo) : IClassFixture<OperationSilo>
{
    [Fact]
    public async Task AwaitingApproval_RejectsProgressAndSurvivesMismatchedApprovalAnswer()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string brain = "op-gate";
        var operation = await silo.Operations(brain).Start(WritePlan.CreateFolder(silo.Connections.A.Root, "Approval-Awaited-Folder"), ct);
        var neuron = silo.Entity(brain, operation.Id);

        var state = (await neuron.Get())!;
        Assert.Equal(OperationPhase.AwaitingApproval, state.Phase);
        Assert.NotNull(state.ApprovalPlanId);
        var signalsBefore = (await silo.Signals(brain, operation.Id, ct)).Count;

        Assert.False(await neuron.Progress(0.5));
        Assert.Equal(signalsBefore, (await silo.Signals(brain, operation.Id, ct)).Count);

        var edge = silo.Services.GetRequiredService<EdgeAuthority>();
        var inbox = NeuronHosting.Get<IConfirmationInbox>(silo.Services, IConfirmationRequests.Of(new BrainId(brain)));
        await TryResolveWrongPlanAsync(inbox, edge, brain);
        Assert.Equal(OperationPhase.AwaitingApproval, (await neuron.Get())!.Phase);
        Assert.Equal(signalsBefore, (await silo.Signals(brain, operation.Id, ct)).Count);

        await ResolveAndAssertSucceededAsync(inbox, brain, state.ApprovalPlanId, operation, neuron, ct);
    }

    private static async Task TryResolveWrongPlanAsync(IConfirmationInbox inbox, EdgeAuthority edge, string brain)
    {
        try
        {
            using (edge.Enter(edge.Stand(edge.Person("person", "person", new BrainId(brain)), Standing.Owner)))
            {
                await inbox.Resolve("wrong-plan-id", approve: true);
            }
        }
        catch (InvalidOperationException ex)
        {
            _ = ex;
        }
    }

    private async Task ResolveAndAssertSucceededAsync(
        IConfirmationInbox inbox,
        string brain,
        string approvalPlanId,
        IOperation operation,
        IOperationNeuron neuron,
        CancellationToken ct)
    {
        var edge = silo.Services.GetRequiredService<EdgeAuthority>();
        using (edge.Enter(edge.Stand(edge.Person("person", "person", new BrainId(brain)), Standing.Owner)))
        {
            await inbox.Resolve(approvalPlanId, approve: true);
        }

        var doneResult = await ((OperationHandle)operation).Completion.WaitAsync(TimeSpan.FromSeconds(10), ct);
        if (doneResult is OperationResult.Failed f)
        {
            Assert.Fail($"Failed with code='{f.Code}', reason='{f.Message}'");
        }
        Assert.IsType<OperationResult.Succeeded>(doneResult);

        var finalState = (await neuron.Get())!;
        Assert.Equal(OperationPhase.Done, finalState.Phase);
        Assert.IsType<OperationResult.Succeeded>(finalState.Result);

        var signals = await silo.Signals(brain, operation.Id, ct);
        Assert.IsType<OperationStarted>(signals[0]);
        Assert.Contains(signals, s => s is OperationAwaitingApproval);
        Assert.IsType<OperationDone>(signals[^1]);
    }

    [Fact]
    public async Task AwaitingApproval_WhenApprovedByNonPerson_FailsWithOnlyAPersonCanApproveThis()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string brain = "op-gate";
        var operation = await silo.Operations(brain).Start(WritePlan.CreateFolder(silo.Connections.A.Root, "Self-Approval-Folder"), ct);
        var neuron = silo.Entity(brain, operation.Id);

        var state = (await neuron.Get())!;
        Assert.Equal(OperationPhase.AwaitingApproval, state.Phase);
        Assert.NotNull(state.ApprovalPlanId);

        var inbox = NeuronHosting.Get<IConfirmationInbox>(silo.Services, IConfirmationRequests.Of(new BrainId(brain)));
        var edge = silo.Services.GetRequiredService<EdgeAuthority>();
        await AssertNonPersonResolveDeniedAndDeclineAsync(edge, inbox, brain, state.ApprovalPlanId, neuron);
        await AssertDeclinedOperationResultAsync(operation, neuron, ct);
    }

    private static async Task AssertNonPersonResolveDeniedAndDeclineAsync(
        EdgeAuthority edge,
        IConfirmationInbox inbox,
        string brain,
        string approvalPlanId,
        IOperationNeuron neuron)
    {
        using (edge.Enter(edge.App("probe-app", new Actor.Person("person", "person"), new BrainId(brain))))
        {
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => inbox.Resolve(approvalPlanId, approve: true));
            Assert.Contains("person-only", denied.Message, StringComparison.Ordinal);
        }

        Assert.Equal(OperationPhase.AwaitingApproval, (await neuron.Get())!.Phase);
        using (edge.Enter(edge.Stand(edge.Person("person", "person", new BrainId(brain)), Standing.Owner)))
        {
            await inbox.Resolve(approvalPlanId, approve: false);
        }
    }

    private static async Task AssertDeclinedOperationResultAsync(IOperation operation, IOperationNeuron neuron, CancellationToken ct)
    {
        var doneResult = await ((OperationHandle)operation).Completion.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal("declined", Assert.IsType<OperationResult.Failed>(doneResult).Code);
        var finalState = (await neuron.Get())!;
        Assert.Equal(OperationPhase.Done, finalState.Phase);
        Assert.Equal("declined", ((OperationResult.Failed)finalState.Result!).Code);
    }
}
