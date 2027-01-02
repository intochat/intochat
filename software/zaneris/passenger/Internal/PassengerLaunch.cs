using IntoChat.Sdk.Tools;

namespace Zaneris.Software.Passenger.Internal;

internal static class PassengerLaunch
{
    public static McpConnectionConfig Over(string executable, string workspace) => new(
        Url: $"stdio://passenger/{Uri.EscapeDataString(executable)}/{Uri.EscapeDataString(workspace)}",
        Title: "Passenger IDE",
        Command: executable,
        Arguments: ["--mcp", workspace],
        WorkingDirectory: workspace);

    public static string Workspace(params IEnumerable<string?> candidates)
    {
        var named = candidates.FirstOrDefault(static folder => !string.IsNullOrWhiteSpace(folder))?.Trim()
            ?? throw new InvalidOperationException(
                "Passenger has no folder to work in. Set IntoChatOS:Software:zaneris:passenger:DefaultWorkspaceRoot to a solution folder.");
        return Directory.Exists(named)
            ? Path.GetFullPath(named)
            : throw new DirectoryNotFoundException($"Passenger's workspace '{named}' does not exist.");
    }
}
