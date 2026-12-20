using System.Security.Cryptography;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Rules;
using IntoChat.Mesh;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed partial class DevicesSettingsDomain
{
    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> GenerateSovereignMeshInviteAsync(
        SettingsTurn turn, SettingsAppState state, SettingsGenerateSovereignMeshInvite request)
    {
        try
        {
            var brainId = turn.BrainId is { Value.Length: > 0 } b ? b.Value : IntoChatOSNames.DefaultOwnerBrainId;
            var displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? Environment.MachineName : request.DisplayName.Trim();
            var generated = meshPort is not null
                ? await meshPort.GenerateInviteAsync(brainId, displayName, turn.Time.GetUtcNow())
                : GenerateFallbackInvite(brainId, displayName, turn.Time.GetUtcNow());

            var nextDevices = state.Devices with
            {
                SovereignPeerInviteUri = generated.Uri,
                SovereignPeerInviteQrSvg = generated.QrSvg,
                DevicePairingFeedback = "Generated Tailscale-free Sovereign Mesh pairing invite (intochat://peer/v1).",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult("Generated Sovereign Mesh pairing invite."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or CryptographicException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    private static HostGeneratedMeshInvite GenerateFallbackInvite(string brainId, string displayName, DateTimeOffset issuedAtUtc)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var card = new SovereignPeerCard(
            brainId, displayName, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), ["https://127.0.0.1:7443"], IssuedAtUtc: issuedAtUtc);
        var uri = SovereignPeerInviteUri.Encode(card, key);
        return new HostGeneratedMeshInvite(uri, SovereignPeerInviteUri.RenderQrSvg(uri, pixelsPerModule: 4));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> AcceptSovereignMeshInviteAsync(
        SettingsTurn turn, SettingsAppState state, SettingsAcceptSovereignMeshInvite request)
    {
        if (!SovereignPeerInviteUri.TryDecodeAndVerify(request.InviteUri, out var card) || card is null)
        {
            return FailPairing(state, "Invalid or tampered Sovereign Mesh invite URI (expected intochat://peer/v1?…).");
        }

        if (turn.OptionalNeuron<IMesh>(IMesh.DefaultKey) is not { } mesh)
        {
            return FailPairing(state, "Sovereign Mesh neuron is unavailable in this host.");
        }

        try
        {
            var snap = await mesh.RegisterPeer(BuildPeerTarget(card));
            var shouldProbeStun = snap.Peers.Any(static p => Uri.TryCreate(p.EndpointUri, UriKind.Absolute, out var u) && !u.IsLoopback);
            var tunnelSnap = meshPort is not null
                ? await meshPort.ReconcilePeersAsync(snap.Peers, probeStun: shouldProbeStun)
                : state.Devices.MeshTunnelStatus;
            var nextDevices = state.Devices with
            {
                MeshStatus = snap,
                MeshTunnelStatus = tunnelSnap,
                DevicePairingFeedback = $"Paired Sovereign Mesh peer '{card.DisplayName}' ({card.BrainId}) without Tailscale.",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult($"Paired Sovereign Mesh peer '{card.BrainId}'."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    private static MeshPeerTarget BuildPeerTarget(SovereignPeerCard card)
    {
        var httpsHint = card.EndpointHints.FirstOrDefault(static h => Uri.TryCreate(h, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps) ?? "https://127.0.0.1:7443";
        var wgHint = card.EndpointHints.FirstOrDefault(static h => h.StartsWith("wg://", StringComparison.OrdinalIgnoreCase))?["wg://".Length..];
        return new MeshPeerTarget(
            card.BrainId, httpsHint, card.PeerSigningSpkiBase64,
            [MeshScopes.ShardReadWrite, MeshScopes.ShardRead, MeshScopes.EnvelopeRelay, MeshScopes.OwnerEdgeTunnel],
            10L * 1024 * 1024 * 1024, 240, card.WireGuardCurve25519PublicKeyBase64, wgHint);
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConfigureIntoChatCloudModeAsync(
        SettingsTurn turn, SettingsAppState state, SettingsConfigureIntoChatCloudMode request)
    {
        if (turn.OptionalNeuron<IIntoChatCloud>(IIntoChatCloud.DefaultKey) is not { } cloudVfs)
        {
            var fallback = (state.Devices.IntoChatCloud ?? new IntoChatCloudSnapshot(
                request.Mode, request.ReplicaPolicy, 0, 1024L * 1024 * 1024, 0, state.Devices.MeshStatus?.Peers.Length ?? 0, []))
                with
            { Mode = request.Mode, ReplicaPolicy = request.ReplicaPolicy };
            return (state with { Devices = state.Devices with { IntoChatCloud = fallback } },
                new SettingsActionResult($"Configured IntoChat Cloud VFS: {request.Mode} ({request.ReplicaPolicy})."));
        }

        try
        {
            var snap = await cloudVfs.ConfigureMode(request.Mode, request.ReplicaPolicy, request.CacheLimitBytes);
            return (state with { Devices = state.Devices with { IntoChatCloud = snap } },
                new SettingsActionResult($"Configured IntoChat Cloud VFS: {snap.Mode} ({snap.ReplicaPolicy})."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SyncIntoChatCloudAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSyncIntoChatCloud request)
    {
        if (turn.OptionalNeuron<IIntoChatCloud>(IIntoChatCloud.DefaultKey) is not { } cloudVfs)
        {
            return (state, new SettingsActionResult("IntoChat Cloud VFS neuron is unavailable in this host."));
        }

        try
        {
            var synced = await cloudVfs.SyncNow(request.BackendId);
            return (state with { Devices = state.Devices with { IntoChatCloud = await cloudVfs.Status() } },
                new SettingsActionResult($"Synced {synced} item(s) across IntoChat Cloud VFS."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public static string? FormField(IReadOnlyDictionary<string, string>? values, string field)
        => values is not null && values.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static (SettingsAppState Next, SettingsActionResult Outcome) FailPairing(SettingsAppState state, string feedback, string? status = null, bool clearPending = false)
        => (state with { Devices = state.Devices.WithFeedback(feedback, isError: true, clearPending: clearPending) }, new SettingsActionResult(status ?? feedback));

    private static async Task<Rejected?> TryCallDeviceLinkAsync(SettingsTurn turn, Func<IDeviceLink, Task> action)
    {
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link) { return null; }
        try { await action(link); return null; }
        catch (UnauthorizedAccessException refused) { turn.Log.LogWarning(refused, "The device link refused a change from Settings."); return ConsentRefusal; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IDeviceLink call in minimal host."); return null; }
    }

    private bool ResolveIsCloudTopology(DevicesSettingsState devices)
    {
        var raw = configuration?[IntoChatOSNames.TopologyKey];
        return string.IsNullOrWhiteSpace(raw) ? devices.IsCloudTopology : string.Equals(IntoChatOSNames.CanonicalTopology(raw), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal);
    }

    private string ResolveCloudLinkUrl(DevicesSettingsState devices, string? overrideUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideUrl) && DeviceEnrollUri.TryParseServer(overrideUrl, out var parsedOverride, out _))
        {
            return parsedOverride!.AbsoluteUri.TrimEnd('/');
        }

        var configured = configuration?["IntoChatOS:CloudUrl"] ?? configuration?["IntoChatOS:PublicUrl"] ?? devices.CloudLinkUrl;
        return DeviceEnrollUri.TryParseServer(configured, out var parsedConfig, out _) ? parsedConfig!.AbsoluteUri.TrimEnd('/') : DeviceEnrollUri.DefaultCloudUrl;
    }
}
