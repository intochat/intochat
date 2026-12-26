using IntoChat.Sdk.Sandbox.Install;
namespace IntoChat.Sdk.Sandbox.Host;

public sealed record SynapseSource(
    string SourceKey,
    IReadOnlyDictionary<string, string> Files,
    byte[]? Icon,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Bindings = null);
