using DigitalBrain;
using IntoChat.OS.Modules.Flutter.Conversations;
using static IntoChat.OS.UI.Kit;

// First-party UI Kit v2 ready: AdaptiveToolbar, OverflowSafeActionRow, ErrorBoundaryCard, CodeFeatureBlock,
// MasteryBadge, MetricTile, VaultCustodyPrompt, Lottie(MotionAssets.*), SoftButton, DangerPrimaryButton,
// InlineSaveField, KeyCap, .Shortcut("⌘K"), StatusChip(StatusKind.*, label), and locked toggles.
await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))
{
    var posted = ev.Signal;
    await Brain.Publish(
        new DirectAssistantReplyRequested(posted.Id, posted.EntryId, posted.Text, "You are a helpful assistant."),
        ct);
}
