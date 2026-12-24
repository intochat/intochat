namespace IntoChat.Software.Hanzhad.DevContainers;

public sealed class DevContainersOptions
{
    public const string SectionName = "IntoChatOS:Modules:devcontainers:Options";

    public string SocketPath { get; set; } = "/run/devcontainer-orchestrator/orchestrator.sock";

    public string? OrchestratorContainer { get; set; }

    public int ProxyPort { get; set; }
}
