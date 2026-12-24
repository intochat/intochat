namespace IntoChat.Modules.Apps.Scripts;

public interface IBehaviorGrantPort
{
    Task GrantAsync(
        DigitalBrain.BrainId brainId,
        string scriptId,
        string[] scopedContracts,
        CancellationToken ct = default);

    Task RevokeAsync(
        DigitalBrain.BrainId brainId,
        string scriptId,
        CancellationToken ct = default);
}
