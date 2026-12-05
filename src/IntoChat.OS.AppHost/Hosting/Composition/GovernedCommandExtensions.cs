using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Declares who may invoke a custom Aspire resource command through the in-OS Aspire bridge.
/// </summary>
public enum CommandAudience
{
    /// <summary>Only a direct human operator may invoke this command; agents are refused with no confirmation.</summary>
    PersonOnly,

    /// <summary>Direct humans run immediately; agents require human confirmation via <c>aspire.command</c>.</summary>
    GuardedConfirmation,
}

/// <summary>
/// Resource annotation pairing an Aspire <see cref="ResourceCommandAnnotation"/> with its governance audience.
/// </summary>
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
