using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;
namespace IntoChat.Sdk.Identity.Access;

public readonly record struct AccessCall(Type Contract, string Method, OperationAccess Access, bool ReadOnly);

public interface IAppGrantStore
{
    ValueTask<bool> IsAllowedAsync(Caller caller, NeuronId target, AccessCall call, CancellationToken cancellationToken = default);
}
