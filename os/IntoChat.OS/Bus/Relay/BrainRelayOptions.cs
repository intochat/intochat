using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Runtime.Relay;

public sealed class BrainRelayOptions
{
    public const string SectionName = "IntoChatOS:BrainRelay";

    public Uri? RelayBaseUri { get; set; }
    public string? LocalBrainId { get; set; }
    public bool? EnablePollLoop { get; set; }
    public bool AutoBindDeviceCredentials { get; set; } = true;
    public bool PreferWebSocket { get; set; } = true;
    public TimeSpan MaxClockSkew { get; set; } = BrainEnvelopeSealer.DefaultMaxClockSkew;
    public int ReplayCacheCapacity { get; set; } = BrainEnvelopeReplayCache.DefaultCapacity;
    public TimeSpan EnrollmentWatchInterval { get; set; } = TimeSpan.FromSeconds(5);
}
