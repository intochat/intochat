using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Neurons;
using IntoChat.Sdk.Storage;
using Orleans.Concurrency;

namespace IntoChat.Sdk.UI.WebView;

[GenerateSerializer, Immutable, Alias("ui.webview.rpc-envelope")]
public sealed record WebViewRpcEnvelope(
    [property: Id(0)] string CorrelationId,
    [property: Id(1)] string Method,
    [property: Id(2)] string StudioId,
    [property: Id(3)] string ParamsJson);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WebViewRpcEnvelope))]
public sealed partial class WebViewBridgeJsonContext : JsonSerializerContext;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IWebViewBridge : INeuron
{
    const string TypeName = "ui.webview-bridge";
    const string DefaultKey = "default";

    [ReadOnly]
    Task<bool> HasActiveSessionAsync(string studioId, CancellationToken ct = default);

    Task OpenStudioWindowAsync(string appTarget, CancellationToken ct = default);

    Task<bool> WaitForReadyAsync(string studioId, TimeSpan timeout, CancellationToken ct = default);

    Task<string> InvokeDomToolAsync(string studioId, string tool, string paramsJson, TimeSpan timeout, CancellationToken ct = default);

    Task NotifyDocumentUpdatedAsync(string studioId, StorageRef documentRef, CancellationToken ct = default);
}
