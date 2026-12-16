using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Entities;

[GenerateSerializer, Alias("ai.entity.docs-search-hit")]
public sealed record DocumentationSearchHit(
    [property: Id(0)] string Title,
    [property: Id(1)] string Url,
    [property: Id(2)] string Snippet,
    [property: Id(3)] string? Source = null)
{
    public DocumentationSearchHit() : this("", "", "", null) { }
}

[GenerateSerializer, Alias("ai.entity.docs-page")]
public sealed record DocumentationPageSnapshot(
    [property: Id(0)] string Url,
    [property: Id(1)] string Title,
    [property: Id(2)] string Content,
    [property: Id(3)] string? Source = null)
{
    public DocumentationPageSnapshot() : this("", "", "", null) { }
}

/// <summary>
/// Universal entity facade for querying official technical documentation (satisfied dynamically by MS Learn / web / doc adapters).
/// </summary>
[EntityContract("entity.docs.official")]
[NeuronAlias("ai.entity.docs"), DefaultNeuronType("ai.entity.docs"), DefaultNeuronKey(DefaultKey)]
[Description("Universal documentation entity facade for searching and fetching authoritative official documentation.")]
public interface IDocumentationEntity
{
    const string DefaultKey = "main";

    [ReadOnlyCall, Description("Search official documentation pages matching the specified query.")]
    Task<DocumentationSearchHit[]> SearchOfficialDocsAsync(
        string query,
        int maxResults = 5,
        CancellationToken ct = default);

    [ReadOnlyCall, Description("Fetch normalized content of a single official documentation page URL.")]
    Task<DocumentationPageSnapshot> FetchDocPageAsync(
        string url,
        CancellationToken ct = default);
}
