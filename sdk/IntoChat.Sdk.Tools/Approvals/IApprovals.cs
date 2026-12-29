using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Tools.Approvals;

[NeuronAlias("approvals"), DefaultNeuronType("approvals")]
[Internal]
public interface IApprovals
{
    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "approvals", "approvals/index");

    [ReadOnly]
    Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default);
}
