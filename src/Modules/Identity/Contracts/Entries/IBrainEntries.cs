using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;

namespace IntoChat.OS.Modules.Identity.Contracts.Entries;

// A variable's value is readable; a secret is write-only and leaves only through Release.
[JsonConverter(typeof(EntryKindJson))]
public enum EntryKind
{
    Variable,
    Secret,
}

public sealed class EntryKindJson() : JsonStringEnumConverter<EntryKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false);

// Value is set for variables only. A secret never shows its value; Tail is its last four characters,
// set only for secrets of eight or more characters.
[GenerateSerializer, Alias("brain.entry-summary")]
public sealed record EntrySummary(
    [property: Id(0)] string Name,
    [property: Id(1)] EntryKind Kind,
    [property: Id(2)] bool IsSet,
    [property: Id(3)] string? Value,
    [property: Id(4)] string? Tail,
    [property: Id(5)] DateTimeOffset UpdatedAt);

// One per brain, keyed by the brain scope id. Not a neuron, so no script or app proxy can address it;
// the Authority's owner-only HTTP edge is its only external door.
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

    // The value itself, for trusted platform code only: the caller must carry the Platform stamp,
    // as IIntegration.Release requires. Never mapped to HTTP.
    Task<string?> Release(string name);

    // A counter that moves on every Put and Remove: a cheap change marker for caches of what Release
    // would return. Carries no name or value.
    [Orleans.Concurrency.ReadOnly]
    Task<long> Version();
}

// The AI module's door to a brain's provider key: Authority holds the Platform stamp Release needs,
// so a module never constructs one. Only provider:{id} entries are reachable; null when none is set.
// Public SPI: IntoChat.OS.Authority implements it, IntoChat.OS.Modules.AI calls it. Registering it is the host's job.
[Internal]
public interface IBrainProviderKeys
{
    Task<string?> Release(string brainId, string providerId, CancellationToken cancellationToken = default);
}

// Which provider keys the caller's own brain holds, as provider ids (KeyedProviderIds and WebSearchKeyIds) and nothing more:
// no value, tail or length. The brain is the stamped caller's; a brainId naming any other brain is refused. Settings
// reads it to show key status; IBrainProviderKeys stays the only door to a key itself.
[Internal]
public interface IBrainProviderKeyStatus
{
    Task<string[]> Configured(string brainId, CancellationToken cancellationToken = default);
}

public static partial class BrainEntries
{
    // API keys are secrets named provider:{integrationId}; no other entry may take the prefix.
    public const string ProviderPrefix = "provider:";

    // The key-based AI providers whose keys a brain may hold; IBrainProviderKeys releases no other entry.
    public static IReadOnlyList<string> KeyedProviderIds { get; } = ["openai", "anthropic", "google", "xai", "openrouter", "azure-foundry"];
    public static IReadOnlyList<string> WebSearchKeyIds { get; } = ["brave", "tavily"];
    public const int MaxVariableBytes = 4 * 1024;
    public const int MaxSecretBytes = 8 * 1024;

    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    public static string ProviderEntry(string providerId) => ProviderPrefix + providerId;

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.:-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
