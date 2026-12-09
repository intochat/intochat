using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Attachments;

/// <summary>
/// Published for every attachment stored on a conversation. It carries no import shape: a behavior script
/// decides from the media type and the attachment's own schema whether and how to handle it.
/// </summary>
[Signal("attachments.stored")]
public sealed record AttachmentStored(
    string AttachmentId,
    string FileName,
    string MediaType,
    string ConversationKey,
    string? Sha256 = null) : Signal;
