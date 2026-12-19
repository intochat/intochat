using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Kernel.Platform;

public sealed class BrainRelayOptions
{
    public const string SectionName = "IntoChatOS:BrainRelay";

    public Uri? RelayBaseUri { get; set; }
    public string? LocalBrainId { get; set; }
    public string? BearerToken { get; set; }
    public Func<HttpRequestMessage, byte[], CancellationToken, ValueTask<string?>>? MachineProofFactory { get; set; }
    public TimeSpan MaxClockSkew { get; set; } = BrainEnvelopeSealer.DefaultMaxClockSkew;
    public int ReplayCacheCapacity { get; set; } = BrainEnvelopeReplayCache.DefaultCapacity;
    public bool EnablePollLoop { get; set; }
    public bool AutoBindDeviceCredentials { get; set; } = true;
    public bool PreferWebSocket { get; set; } = true;
    public TimeSpan EnrollmentWatchInterval { get; set; } = TimeSpan.FromSeconds(5);

    internal bool EnablePollLoopExplicitlyConfigured { get; set; }
}
