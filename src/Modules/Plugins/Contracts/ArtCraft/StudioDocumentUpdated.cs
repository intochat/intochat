namespace IntoChat.OS.Modules.ArtCraft;

/// <summary>
/// Live studio document mutation signal emitted across all 17 ArtCraft studios
/// (e.g. DeckCraft .pptx, VectorCraft .svg, PhotoCraft) so open Split-Stage Canvas
/// and WebView surfaces reload/apply updates in real time.
/// </summary>
public sealed record StudioDocumentUpdated(
    string StudioId,
    string VfsPath,
    string ActorHandle,
    long Revision,
    DateTimeOffset UpdatedAt);
