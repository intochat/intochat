using System.Collections.Concurrent;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal sealed partial class ShellTempDirectoryRegistry(
    ILogger<ShellTempDirectoryRegistry> logger,
    IHostApplicationLifetime lifetime) : IDistributedApplicationEventingSubscriber
{
    private readonly ConcurrentBag<string> _directories = [];
    private int _registered;

    public void Track(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directories.Add(directory);
    }

    public Task SubscribeAsync(IDistributedApplicationEventing eventing, DistributedApplicationExecutionContext executionContext, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            lifetime.ApplicationStopped.Register(CleanupAll);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => CleanupAll();
        }

        return Task.CompletedTask;
    }

    private void CleanupAll()
    {
        foreach (var directory in _directories)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Warn_cleaning_up_a_temporary_shell_direct(logger, error);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "cleaning up a temporary shell directory")]
    private static partial void Warn_cleaning_up_a_temporary_shell_direct(ILogger logger, Exception exception);
}
