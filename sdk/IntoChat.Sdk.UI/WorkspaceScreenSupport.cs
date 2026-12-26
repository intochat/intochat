using IntoChat.Sdk.UI.Host;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Sdk.UI;

public static class WorkspaceScreenSupport
{
    public static string ResolveDefaultWorkspacePath(IConfiguration? configuration)
    {
        var configured = configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var current = Directory.GetCurrentDirectory();
        for (var dir = new DirectoryInfo(current); dir is not null; dir = dir.Parent)
        {
            var gitPath = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
            {
                return dir.FullName;
            }
        }

        return current;
    }
}
