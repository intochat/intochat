using DigitalBrain.Access;
using DigitalBrain.Confirmation;

namespace DigitalBrain.Testing;

public sealed partial class TestConfirmations
{
    private sealed class NeuronBackedConfirmations(TestConfirmations owner, TestOS os, NeuronId callerNeuron) : IConfirmations
    {
        public ConfirmationPolicy Policy =>
            (os.Services.GetService(typeof(ConfirmationPolicies)) as ConfirmationPolicies)?.For(callerNeuron.Brain.Value!)
            ?? owner.Policy;

        public async Task<ConfirmationResult> Confirm(ConfirmationPlan plan, CancellationToken ct = default)
        {
            var awaited = CreateAwaited();
            using var scope = EnsureAppCallerIfUnstamped();
            return await awaited.Confirm(plan, ct).ConfigureAwait(false);
        }

        public async Task Resolve(string planId, bool approve, CancellationToken ct = default)
        {
            var awaited = CreateAwaited();
            using var scope = EnsureAppCallerIfUnstamped();
            await awaited.Resolve(planId, approve, ct).ConfigureAwait(false);
        }

        public async Task ResolveOption(string planId, int optionIndex, CancellationToken ct = default)
        {
            var awaited = CreateAwaited();
            using var scope = EnsureAppCallerIfUnstamped();
            await awaited.ResolveOption(planId, optionIndex, ct).ConfigureAwait(false);
        }

        private AwaitedConfirmations CreateAwaited()
        {
            var target = IConfirmationRequests.Of(callerNeuron.Brain);
            return new AwaitedConfirmations(
                os.Proxy<IConfirmationRequests>(callerNeuron, target),
                os.Proxy<IConfirmationInbox>(callerNeuron, target),
                Policy,
                owner._waiters);
        }

        private IDisposable? EnsureAppCallerIfUnstamped()
        {
            var current = TestCallerAmbient.Instance.Current;
            if (current is not null && current.Actor is not Actor.Kernel) { return null; }
            return os.Edge.Enter(os.Edge.App(callerNeuron.ToString(), new Actor.Person("owner", "owner"), callerNeuron.Brain));
        }
    }
}
