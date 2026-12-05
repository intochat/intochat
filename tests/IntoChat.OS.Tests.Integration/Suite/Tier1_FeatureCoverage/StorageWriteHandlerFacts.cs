using DigitalBrain.Rules;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using IntoChat.OS.Tests.E2E.Fixtures.Doubles;
using IntoChat.OS.Tests.E2E.Harness;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.E2E.Tier1_FeatureCoverage;

public sealed class StorageWriteHandlerFacts : E2ETestBase
{
    private sealed class StubOperationsQuery : IOperationsQuery
    {
        public Task<OperationView?> Read(OperationId id, CancellationToken ct) => Task.FromResult<OperationView?>(null);
    }

    private static (StorageWriteHandler handler, FakeStorage storage, ServiceProvider services) CreateStorageHarness()
    {
        var fakeStorage = new FakeStorage();
        var ownerSource = new FakeStorageOwnerSource(fakeStorage);

        var services = new ServiceCollection();
        services.AddSingleton<IStorageWriteAuthorizer>(new FakeStorageWriteAuthorizer());
        services.AddSingleton(new ConfirmationPolicies());
        services.AddSingleton<StorageWriteResult>((storage, id, ct) => Task.FromResult<OperationResult>(new OperationResult.Succeeded()));
        var provider = services.BuildServiceProvider();

        var handler = new StorageWriteHandler(ownerSource);
        return (handler, fakeStorage, provider);
    }

    [Fact]
    public async Task T1_Storage_WriteHandler_Describe_DryRunReturnsNullApproval()
    {
        var (handler, storage, provider) = CreateStorageHarness();
        var brain = NewBrain("storage-dry");
        var itemId = new ItemId("file-delete-1");
        storage.SetItem(itemId, "delete-me.txt", ItemKind.File, "hash-1");

        var plan = WritePlan.Delete(itemId, permanent: true) with { DryRun = true };
        var scope = new OperationScope(brain, "test-user", provider, Guard: null, new StubOperationsQuery());

        var approval = await handler.Describe(plan, scope, CancellationToken.None);
        Assert.Null(approval);
    }

    [Fact]
    public async Task T1_Storage_WriteHandler_Describe_DestructivePlanReturnsApprovalWithConcurrencyGuard()
    {
        var (handler, storage, provider) = CreateStorageHarness();
        var brain = NewBrain("storage-guard");
        var itemId = new ItemId("file-perm-delete");
        storage.SetItem(itemId, "important.doc", ItemKind.File, "hash-v100");

        var plan = WritePlan.Delete(itemId, permanent: true);
        var scope = new OperationScope(brain, "test-user", provider, Guard: null, new StubOperationsQuery());

        var approval = await handler.Describe(plan, scope, CancellationToken.None);
        Assert.NotNull(approval);
        Assert.True(approval.Question.Destructive);
        Assert.Equal("hash-v100", approval.Guard);
    }

    [Fact]
    public async Task T1_Storage_WriteHandler_Run_MismatchedGuard_FailsWithPlanInvalid()
    {
        var (handler, storage, provider) = CreateStorageHarness();
        var brain = NewBrain("storage-mismatch");
        var itemId = new ItemId("file-change");
        // Storage has current hash "hash-v200"
        storage.SetItem(itemId, "file.txt", ItemKind.File, "hash-v200");

        var plan = WritePlan.Delete(itemId, permanent: true);
        // Scope carries stale approved guard "hash-v100"
        var scope = new OperationScope(brain, "test-user", provider, Guard: "hash-v100", new StubOperationsQuery());
        var fakeNeuron = new FakeOperationNeuron();

        var result = await handler.Run(plan, fakeNeuron, scope, CancellationToken.None);

        var failed = Assert.IsType<OperationResult.Failed>(result);
        Assert.Equal("plan-invalid", failed.Code);
        Assert.Equal("The item changed.", failed.Message);
        Assert.Equal(0, storage.WriteCount); // Storage write was never called
    }

    [Fact]
    public async Task T1_Storage_WriteHandler_Run_MatchingGuard_ExecutesWriteAndReportsProgress()
    {
        var (handler, storage, provider) = CreateStorageHarness();
        var brain = NewBrain("storage-match");
        var itemId = new ItemId("file-exec");
        storage.SetItem(itemId, "file.txt", ItemKind.File, "hash-v100");

        var plan = WritePlan.Delete(itemId, permanent: true);
        var scope = new OperationScope(brain, "test-user", provider, Guard: "hash-v100", new StubOperationsQuery());
        var fakeNeuron = new FakeOperationNeuron();

        var result = await handler.Run(plan, fakeNeuron, scope, CancellationToken.None);

        Assert.IsType<OperationResult.Succeeded>(result);
        Assert.Equal(1, storage.WriteCount);
    }
}
