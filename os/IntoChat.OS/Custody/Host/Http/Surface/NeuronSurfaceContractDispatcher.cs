using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Host.Http.Surface;

public sealed class NeuronSurfaceContractDispatcher(NeuronSurface surface) : ISoftwareContractDispatcher
{
    public IReadOnlyList<ContractDescriptor> ListContracts() => ContractCatalog.All(includeAuthority: false);

    public async Task<ContractInvocationResult> InvokeAsync(
        ContractInvocationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ContractCatalog.IsAuthority(request.Contract))
        {
            return new ContractInvocationResult(false, null, $"Contract '{request.Contract}' is a restricted authority contract.");
        }

        try
        {
            var result = await surface.Call(
                request.Contract,
                string.IsNullOrWhiteSpace(request.Key) ? "default" : request.Key,
                request.Method,
                string.IsNullOrWhiteSpace(request.ArgumentsJson) ? "{}" : request.ArgumentsJson,
                cancellationToken).ConfigureAwait(false);
            return new ContractInvocationResult(true, result is { } element ? element.GetRawText() : "null");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ContractInvocationResult(false, null, ex.Message);
        }
    }
}
