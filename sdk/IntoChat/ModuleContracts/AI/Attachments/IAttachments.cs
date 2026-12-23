using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI.Attachments;

[Signal("attachments.stored")]
public sealed record AttachmentStored(string AttachmentId, string FileName, string MediaType, string ConversationKey, string? Sha256 = null) : Signal;
