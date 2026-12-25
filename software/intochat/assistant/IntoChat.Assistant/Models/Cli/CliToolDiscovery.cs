using IntoChat.Modules.AI.Models;

namespace IntoChat.Modules.AI.Agents;

public interface ICliToolEnvironment
{
    bool IsWindows { get; }
    string? GetEnvironmentVariable(string name);
    string GetUserProfileDirectory();
    bool FileExists(string path);
    bool DirectoryExists(string path);
}

public sealed class SystemCliToolEnvironment : ICliToolEnvironment
{
    public static readonly SystemCliToolEnvironment Instance = new();
    public bool IsWindows => OperatingSystem.IsWindows();
    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);
    public string GetUserProfileDirectory() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
}

public sealed record CliToolStatus(
    AiProvider Provider,
    string BinaryName,
    string? ExecutablePath,
    string? ConfigDirectory,
    bool IsInstalled,
    bool HasConfig);

public sealed class CliToolDiscovery(ICliToolEnvironment? environment = null)
{
    private readonly ICliToolEnvironment _env = environment ?? SystemCliToolEnvironment.Instance;

    public static bool IsCliProvider(AiProvider provider)
        => provider is AiProvider.GeminiCli or AiProvider.ClaudeCli or AiProvider.CodexCli or AiProvider.Antigravity;

    public CliToolStatus Probe(AiProvider provider)
    {
        var (binary, configFolder) = GetDescriptor(provider);
        var executable = FindOnPath(binary);
        var configDir = ResolveConfigDirectory(configFolder);
        return new CliToolStatus(provider, binary, executable, configDir, executable is not null, configDir is not null);
    }

    public IReadOnlyList<CliToolStatus> ProbeAll()
        => [Probe(AiProvider.GeminiCli), Probe(AiProvider.Antigravity), Probe(AiProvider.ClaudeCli), Probe(AiProvider.CodexCli)];

    private static (string Binary, string? ConfigFolder) GetDescriptor(AiProvider provider) => provider switch
    {
        AiProvider.GeminiCli => ("gemini", ".gemini"),
        AiProvider.ClaudeCli => ("claude", ".claude"),
        AiProvider.CodexCli => ("codex", ".codex"),
        AiProvider.Antigravity => ("agy", ".antigravity"),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported CLI provider."),
    };

    private string? FindOnPath(string binary)
    {
        var pathVar = _env.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathVar)) { return null; }
        var separator = _env.IsWindows ? ';' : ':';
        ReadOnlySpan<string> extensions = _env.IsWindows ? [".cmd", ".exe", ".bat", ""] : [""];
        foreach (var rawDir in pathVar.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dir = rawDir.Trim('"');
            foreach (var ext in extensions)
            {
                var candidate = Path.Combine(dir, binary + ext);
                if (_env.FileExists(candidate)) { return candidate; }
            }
        }
        return null;
    }

    private string? ResolveConfigDirectory(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) { return null; }
        var home = _env.GetUserProfileDirectory();
        if (string.IsNullOrWhiteSpace(home)) { return null; }
        var path = Path.Combine(home, folder);
        return _env.DirectoryExists(path) ? path : null;
    }
}
