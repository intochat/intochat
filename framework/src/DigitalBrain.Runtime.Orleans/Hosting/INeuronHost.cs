using System.Text.Json;
using DigitalBrain.Invocation;
using Orleans;
using Orleans.CodeGeneration;
using Orleans.Concurrency;

namespace DigitalBrain.Runtime.Orleans.Hosting;

[Alias("neuron.host")]
[Version(1)]
public interface INeuronHost : IGrainWithStringKey
{
    [AlwaysInterleave, Alias("is-interleaved")]
    Task<bool> IsInterleaved(RuntimeInvocation call);

    [Alias("invoke")]
    Task<JsonElement?> Invoke(RuntimeInvocation call, CancellationToken cancellationToken = default);

    [AlwaysInterleave, Alias("invoke-interleaved")]
    Task<JsonElement?> InvokeInterleaved(RuntimeInvocation call, CancellationToken cancellationToken = default);

    [OneWay, Alias("post")]
    Task Post(RuntimeInvocation call);

    [AlwaysInterleave, OneWay, Alias("post-interleaved")]
    Task PostInterleaved(RuntimeInvocation call);

    [Alias("stream")]
    IAsyncEnumerable<JsonElement> Stream(RuntimeInvocation call, CancellationToken cancellationToken = default);

    [AlwaysInterleave, Alias("inspect-state")]
    Task<JsonElement?> InspectState(CancellationToken cancellationToken = default);
}
