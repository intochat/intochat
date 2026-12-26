using IntoChat.Contracts;
namespace IntoChat.Sdk.Tools;

public sealed record ContractInvocationRequest(
    string BrainId,
    string Contract,
    string Key,
    string Method,
    string ArgumentsJson = "{}");

public sealed record ContractInvocationResult(
    bool Succeeded,
    string? ResultJson,
    string? Error = null);

public interface ISoftwareContractDispatcher
{
    IReadOnlyList<ContractDescriptor> ListContracts();

    Task<ContractInvocationResult> InvokeAsync(
        ContractInvocationRequest request,
        CancellationToken cancellationToken = default);
}
