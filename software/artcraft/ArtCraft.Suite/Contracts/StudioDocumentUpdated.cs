namespace ArtCraft.Suite;

public sealed record StudioDocumentUpdated(
    string StudioId,
    string VfsPath,
    string ActorHandle,
    long Revision,
    DateTimeOffset UpdatedAt);
