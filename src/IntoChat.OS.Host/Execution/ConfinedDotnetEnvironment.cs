namespace IntoChat.OS.Host.Execution;

public static class ConfinedDotnetEnvironment
{
    public static IReadOnlyDictionary<string, string> Variables { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_NOLOGO"] = "1",
        ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "0",
        ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "0",
    };

    public static void ApplyTo(IDictionary<string, string> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        foreach (var (key, value) in Variables)
        {
            environment[key] = value;
        }
    }
}
