using IntoChat.Contracts;
using Orleans;

namespace IntoChat.Sdk.AI.Agents;

[GenerateSerializer, Alias("os.ai.chat-search-scope")]
public enum ChatSearchScope
{
    Active = 0,
    Archived = 1,
    All = 2,
}

[GenerateSerializer, Alias("os.ai.chat-search-hit")]
public sealed record ChatSearchHitDto(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string ThreadTitle,
    [property: Id(2)] string? EntryId,
    [property: Id(3)] string? Role,
    [property: Id(4)] string Snippet,
    [property: Id(5)] DateTimeOffset MatchedAt,
    [property: Id(6)] bool Archived,
    [property: Id(7)] double Score);

[GenerateSerializer, Alias("os.ai.chat-search-result")]
public sealed record ChatSearchResultDto(
    [property: Id(0)] string Query,
    [property: Id(1)] ChatSearchScope Scope,
    [property: Id(2)] ChatSearchHitDto[] Hits,
    [property: Id(3)] int TotalHits);

[NeuronAlias("os.ai.chat-search"), DefaultNeuronType(ChatDefaults.HistoryNeuronType), DefaultNeuronKey(ChatDefaults.HistoryDefaultKey)]
public interface IChatSearch : INeuron
{
    const string TypeName = ChatDefaults.HistoryNeuronType;
    const string DefaultKey = ChatDefaults.HistoryDefaultKey;

    Task<ChatSearchResultDto> SearchAsync(
        string query,
        ChatSearchScope scope = ChatSearchScope.Active,
        int limit = 20,
        CancellationToken ct = default);
}
