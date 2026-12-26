using IntoChat.Software.Settings.Internal.Settings.Contracts;
using System.Security.Cryptography;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Link;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Devices;

internal sealed partial class DevicesSettingsDomain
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