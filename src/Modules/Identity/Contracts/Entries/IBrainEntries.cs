using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Identity.Contracts.Entries;

[JsonConverter(typeof(EntryKindJson))]
public enum EntryKind
{
    Variable,
    Secret,
}

public sealed class EntryKindJson() : JsonStringEnumConverter<EntryKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false);

[GenerateSerializer, Alias("brain.entry-summary")]
public sealed record EntrySummary(
    [property: Id(0)] string Name,
    [property: Id(1)] EntryKind Kind,
    [property: Id(2)] bool IsSet,
    [property: Id(3)] string? Value,
    [property: Id(4)] string? Tail,
    [property: Id(5)] DateTimeOffset UpdatedAt);

[Alias("brain.entries"), Orleans.Metadata.DefaultGrainType("brain.entries")]
[Internal]
public interface IBrainEntries : IGrainWithStringKey
{
    [PersonOnly("Installed apps cannot use brain entries.")]
    Task<EntrySummary[]> List();

    [PersonOnly("Installed apps cannot use brain entries.")]
    Task Put(string name, EntryKind kind, string value);

    [PersonOnly("Installed apps cannot use brain entries.")]
    Task Remove(string name);

    Task<string?> Release(string name);

    [Orleans.Concurrency.ReadOnly]
    Task<long> Version();
}

[Internal]
public interface IBrainProviderKeys
{
    Task<string?> Release(string brainId, string providerId, CancellationToken cancellationToken = default);
}

[Internal]
public interface IBrainProviderKeyStatus
{
    Task<string[]> Configured(string brainId, CancellationToken cancellationToken = default);
}

public static partial class BrainEntries
{
    public const string ProviderPrefix = "provider:";

    public static IReadOnlyList<string> KeyedProviderIds { get; } = ["openai", "anthropic", "google", "xai", "openrouter", "azure-foundry"];
    public static IReadOnlyList<string> WebSearchKeyIds { get; } = ["brave", "tavily"];
    public const int MaxVariableBytes = 4 * 1024;
    public const int MaxSecretBytes = 8 * 1024;

    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    public static string ProviderEntry(string providerId) => ProviderPrefix + providerId;

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.:-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
