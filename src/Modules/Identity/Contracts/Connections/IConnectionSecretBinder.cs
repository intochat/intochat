using System.Buffers;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Identity.Contracts.Connections;

/// <summary>
/// Opens a vault secret reference without exposing plaintext to callers, binds it to a connection neuron
/// via <see cref="IConnection.Connect"/> or <see cref="IConnectionInbound.AcceptGrant"/>, and optionally probes it.
/// </summary>
[Internal]
public interface IConnectionSecretBinder
{
    Task<ConnectionView> BindAsync(
        BrainId brain,
        string connectorId,
        string connectionKey,
        string authMethodId,
        string secretRef,
        Func<string, string>? formatValue = null,
        bool probe = true,
        CancellationToken ct = default);

    Task<ConnectionView> BindGrantAsync(
        BrainId brain,
        string connectorId,
        string connectionKey,
        string authMethodId,
        string secretRef,
        string? target,
        string? scopes = null,
        Func<string, string>? formatValue = null,
        bool probe = true,
        CancellationToken ct = default);

    Task<ConnectionView> BindGrantAsync(
        BrainId brain,
        string connectorId,
        string connectionKey,
        string authMethodId,
        string secretRef,
        string? target,
        string? scopes,
        IReadOnlyDictionary<string, string>? responseMetadata,
        bool probe = true,
        CancellationToken ct = default)
        => BindGrantAsync(brain, connectorId, connectionKey, authMethodId, secretRef, target, scopes, formatValue: null, probe, ct);

    Task<ConnectionView> BindBearerEndpointAsync(
        BrainId brain,
        string connectorId,
        string connectionKey,
        string url,
        string title,
        string secretRef,
        bool probe = true,
        CancellationToken ct = default)
        => BindAsync(
            brain,
            connectorId,
            connectionKey,
            "bearer-token",
            secretRef,
            token => FormatBearerEndpointJson(url, title, token),
            probe,
            ct);

    private static string FormatBearerEndpointJson(string url, string title, string bearerToken)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("url", url);
            writer.WriteString("title", title);
            writer.WriteString("token", bearerToken);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
