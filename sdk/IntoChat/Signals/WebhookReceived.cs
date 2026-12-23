using DigitalBrain;

namespace IntoChat.Signals;

public sealed record WebhookReceived(
    string Provider,
    string HookId,
    string EventName,
    string DeliveryId,
    ReadOnlyMemory<byte> Payload) : Signal;
