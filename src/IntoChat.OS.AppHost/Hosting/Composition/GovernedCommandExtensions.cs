using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting;

public enum CommandAudience
{
    PersonOnly,
    GuardedConfirmation,
}

public sealed record CommandGovernanceAnnotation(string CommandName, CommandAudience Audience) : IResourceAnnotation;

public static class GovernedCommandExtensions
{
    public static IResourceBuilder<T> WithGovernedCommand<T>(
        this IResourceBuilder<T> builder,
        string name,
        string displayName,
        CommandAudience audience,
        Func<ExecuteCommandContext, Task<ExecuteCommandResult>> executeCommand,
        CommandOptions? commandOptions = null)
        where T : IResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(executeCommand);

        builder.WithAnnotation(new CommandGovernanceAnnotation(name, audience));
        return builder.WithCommand(name, displayName, executeCommand, commandOptions);
    }
}
