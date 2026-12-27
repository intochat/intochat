using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.UI.Screens;

[NeuronAlias("synapse.view")]
public interface IViewReader
{
    [ReadOnly]
    Task<PublishedView?> Read(string alias);
}
