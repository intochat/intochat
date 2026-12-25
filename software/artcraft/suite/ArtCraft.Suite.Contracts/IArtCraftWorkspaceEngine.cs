namespace ArtCraft.Suite;

public interface IArtCraftWorkspaceEngine
{
    Task<string> ReadStateJsonAsync(
        string brainId,
        string studioId,
        string? workspacePath = null,
        CancellationToken ct = default);
}
