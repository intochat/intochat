using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace Microsoft.Software.Orleans.Contracts;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SiloSummary))]
[JsonSerializable(typeof(SiloSummary[]))]
[JsonSerializable(typeof(ClusterInfo))]
[JsonSerializable(typeof(ClusterChanged))]
internal sealed partial class OrleansContractsJsonContext : JsonSerializerContext;

internal static class OrleansContractsProtocolRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        RuntimeProtocol.Register(OrleansContractsJsonContext.Default);
    }
}
