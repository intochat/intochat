using IntoChat.Modules.ArtCraft.Backends;

namespace IntoChat.Modules.Apps;

public interface IStudioDocumentNotifier
{
    void PublishDocumentUpdated(string brain, string studioId, string documentPath, string? revision = null);
}

internal sealed class ArtCraftStudioDocumentNotifier : IStudioDocumentNotifier, IStudio3dDocumentSink
{
    public void PublishDocumentUpdated(string brain, string studioId, string documentPath, string? revision = null)
        => ArtCraftWebEndpoints.PublishStudioDocumentUpdated(brain, studioId, documentPath, revision);

    public void OnDocumentExported(string brain, string studioId, string documentPath, string? revision = null)
        => ArtCraftWebEndpoints.PublishStudioDocumentUpdated(brain, studioId, documentPath, revision);
}
