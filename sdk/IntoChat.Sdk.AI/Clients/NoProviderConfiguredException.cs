using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
namespace IntoChat.Sdk.AI.Clients;

public sealed class NoProviderConfiguredException : InvalidOperationException
{
    public NoProviderConfiguredException()
        : base("No AI provider is configured.") { }

    public NoProviderConfiguredException(string message)
        : base(message) { }

    public NoProviderConfiguredException(string message, Exception innerException)
        : base(message, innerException) { }
}
