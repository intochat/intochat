using IntoChat.Sdk.Storage;
using Orleans.Concurrency;

namespace IntoChat.Software.Cloud.Contracts;

public sealed class CloudOptions
{
    public string CloudEndpoint { get; set; } = "https://cloud.intochat.ai/";
}

[GenerateSerializer, Immutable, Alias("cloud.file.entry")]
public sealed record CloudFileEntry(
    [property: Id(0)] string RelativePath,
    [property: Id(1)] string ShardCid,
    [property: Id(2)] string MediaType,
    [property: Id(3)] long SizeBytes);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ICloudDriveStorage : IStorage, INeuron
{
    const string TypeName = "storage.cloud";

    [ReadOnly]
    Task<CloudFileEntry?> GetEntryAsync(string relativePath, CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ICloudIntegrationBroker : INeuron
{
    const string TypeName = "cloud.broker";

    [ReadOnly]
    Task<string[]> SupportedProvidersAsync(CancellationToken ct = default);
}
