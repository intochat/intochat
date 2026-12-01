using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Modules;

namespace DigitalBrain.Tests.Unit.Access;

public sealed class AccessGateFacts
{
    private static readonly BrainId Alice = new("alice");
    private static readonly NeuronId Target = new(Alice, "wallet", "default");

    public interface IPublicContract
    {
        Task Touch();
    }

    internal interface IInternalContract
    {
        Task Touch();
    }

    [Theory]
    [InlineData(typeof(IPublicContract))]
    [InlineData(typeof(IInternalContract))]
    public async Task AdmitRefusesACallWithNoCaller(Type contract)
    {
        var gate = new AccessGate(new FixedAmbient(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            async () => await gate.Admit(Target, Describe(contract), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitReturnsTheStampedCaller()
    {
        var caller = EdgeAuthority.CreateInternal().Person("alice-user", "acct_1", Alice);
        var gate = new AccessGate(new FixedAmbient(caller));

        Assert.Same(caller, await gate.Admit(Target, Describe(typeof(IPublicContract)), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitHearingRefusesACallerOfAnotherBrain()
    {
        var bob = EdgeAuthority.CreateInternal().Person("bob-user", "acct_2", new BrainId("bob"));
        var gate = new AccessGate(new FixedAmbient(bob));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitHearingRefusesACallWithNoCaller()
    {
        var gate = new AccessGate(new FixedAmbient(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitHearingAsksEveryStageAboutAReadOnlyHearOfThePublisher()
    {
        var caller = EdgeAuthority.CreateInternal().Person("alice-user", "acct_1", Alice);
        var stage = new RecordingStage();
        var gate = new AccessGate(new FixedAmbient(caller), admissionStages: () => [stage]);

        Assert.Same(caller, await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
        var (target, call) = Assert.Single(stage.Asked);
        Assert.Equal(Target, target);
        Assert.Equal(new AccessCall(typeof(Signal), "Hear", OperationAccess.Owner, ReadOnly: true), call);
    }

    [Fact]
    public async Task AdmitHearingRefusesWhenAStageRefuses()
    {
        var caller = EdgeAuthority.CreateInternal().Person("alice-user", "acct_1", Alice);
        var gate = new AccessGate(new FixedAmbient(caller), admissionStages: () => [new RecordingStage { Refuse = true }]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
    }

    private sealed class RecordingStage : IAccessAdmissionStage
    {
        public List<(NeuronId Target, AccessCall Call)> Asked { get; } = [];

        public bool Refuse { get; init; }

        public ValueTask AdmitAsync(NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
        {
            Asked.Add((target, call));
            return Refuse ? throw new UnauthorizedAccessException("refused") : ValueTask.CompletedTask;
        }
    }

    private static CallDescriptor Describe(Type contract)
        => new("Touch", 0, typeof(Task), static (_, _) => Task.FromResult<object?>(null))
        {
            Contract = contract,
            Method = contract.GetMethod("Touch")!,
        };

    private sealed class FixedAmbient(Caller? current) : ICallerAmbient
    {
        public Caller? Current { get; } = current;
    }
}
