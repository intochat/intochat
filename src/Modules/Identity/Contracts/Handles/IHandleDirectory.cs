using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Identity.Contracts.Handles;

public sealed record HandleLandingResponse(string ContentType, string Body, string? ContentSecurityPolicy = null);

[Internal]
public interface IHandleLandingRenderer
{
    Task<HandleLandingResponse> RenderAsync(string normalizedHandle, BrainId brain, bool wantsJson, CancellationToken cancellationToken);
}

[Shareable, NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
[DigitalBrain.Brains.GuestDenied]
[Internal]
public interface IHandleDirectory
{
    const string TypeName = "identity.handles";
    static string BrainOf(string key) => NeuronKeys.SystemShard(key);
    static string Key(string handle) => $"{BrainOf(Normalize(handle))}/handles/{Normalize(handle)}";
    static NeuronId IdOf(string handle)
    {
        var normalized = Normalize(handle);
        return new NeuronId(new BrainId(BrainOf(normalized)), TypeName, $"handles/{normalized}");
    }
    static string Normalize(string handle) => handle.Trim().ToLowerInvariant();
    static bool IsValid(string handle) => Regex.IsMatch(handle, "^[a-z0-9][a-z0-9-]{2,31}$");
    [Shared] Task<bool> Claim(string brainId);            // false if already claimed by another brain
    [Shared] Task Release(string brainId);                // no-op unless owner matches
    [Shared, ReadOnlyCall] Task<string?> Resolve();       // brain id or null
}

[GenerateSerializer, Alias("identity.handle-state")]
public sealed record HandleState
{
    [Id(0)] public string BrainId { get; init; } = "";
    [Id(1)] public DateTimeOffset ClaimedAt { get; init; }
}
