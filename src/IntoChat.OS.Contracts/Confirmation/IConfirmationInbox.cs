using IntoChat.OS.Access;
using IntoChat.OS.Contracts;

namespace IntoChat.OS.Confirmation;

[NeuronAlias("confirmations"), DefaultNeuronType("runtime.confirmations")]
[PersonOnly]
public interface IConfirmationInbox
{
    static string Key(string brain) => brain + "/confirmations";

    Task<ConfirmationInbox> Read();

    Task Resolve(string planId, bool approve);

    Task ResolveOption(string planId, int optionIndex);
}

public sealed record ConfirmationInbox(long Revision, ConfirmationRequested[] Pending);
