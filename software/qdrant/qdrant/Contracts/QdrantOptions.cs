namespace Qdrant.Software.Qdrant.Contracts;

public sealed class QdrantOptions
{
    public bool Enabled { get; set; }
    public string BaseUrl { get; set; } = "http://localhost:6333";
    public string Collection { get; set; } = "intochat_memories";
}
