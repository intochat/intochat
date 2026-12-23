using System.ComponentModel;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI.Entities;

[GenerateSerializer, Alias("ai.entity.docs-search-hit")]
public sealed record DocumentationSearchHit([property: Id(0)] string Title, [property: Id(1)] string Url, [property: Id(2)] string Snippet, [property: Id(3)] string? Source = null)
{ public DocumentationSearchHit() : this("", "", "", null) { } }

[GenerateSerializer, Alias("ai.entity.docs-page")]
public sealed record DocumentationPageSnapshot([property: Id(0)] string Url, [property: Id(1)] string Title, [property: Id(2)] string Content, [property: Id(3)] string? Source = null)
{ public DocumentationPageSnapshot() : this("", "", "", null) { } }

[EntityContract("entity.docs.official")]
[NeuronAlias("ai.entity.docs"), DefaultNeuronType("ai.entity.docs"), DefaultNeuronKey(DefaultKey)]
[Description("Universal documentation entity facade for searching and fetching authoritative official documentation.")]
public interface IDocumentationEntity
{
    const string DefaultKey = "main";

    [Orleans.Concurrency.ReadOnly, Description("Search official documentation pages matching the specified query.")]
    Task<DocumentationSearchHit[]> SearchOfficialDocsAsync(string query, int maxResults = 5, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Description("Fetch normalized content of a single official documentation page URL.")]
    Task<DocumentationPageSnapshot> FetchDocPageAsync(string url, CancellationToken ct = default);
}
