namespace IntoChat.Modules.Devices;

public interface IClientEngineeringConsent
{
    event Action<bool>? Changed;

    bool AllowConnectedEngineering { get; }

    void SetAllowConnectedEngineering(bool allow);
}

public interface ILocalEngineeringExecutor
{
    Task<ConnectedEngineeringResponse> ExecuteAsync(
        ConnectedEngineeringRequest request,
        CancellationToken ct = default);
}

public interface IStreamingLocalEngineeringExecutor : ILocalEngineeringExecutor
{
    IAsyncEnumerable<EngineeringStreamChunk> ExecuteStreamingAsync(
        ConnectedEngineeringRequest request,
        CancellationToken ct = default);
}
