namespace IntoChat.Sdk.Secrets;

public interface ISecretStatus
{
    ValueTask<bool> IsConfiguredAsync(BrainId brain, string secretKey, CancellationToken ct = default);
}
