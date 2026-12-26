using IntoChat.Sdk.Sandbox.Install;
namespace IntoChat.Sdk.Sandbox.Host;

public sealed record SynapseDiagnostic(string File, string Id, int Line, string Message);
