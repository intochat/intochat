using Orleans;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

// The system-brain index entries of GitHub installations (installationId) and direct-auth repositories (-repositoryId), changed
// as the GitHub module; hook ownership goes through the shared hooks kit (GitHubHookKeys.Owners).
internal static class GitHubRepositoryIndexCoordinator
{
    public static async Task RemoveStaleAsync(
        IServiceProvider? services,
        string connectionKey,
        long currentInstallationId,
        long currentRepositoryId,
        long nextInstallationId,
        long nextRepositoryId)
    {
        var removeOldInstallation = currentInstallationId > 0 && currentInstallationId != nextInstallationId;
        var removeOldRepoIndex = currentRepositoryId > 0 && (currentRepositoryId != nextRepositoryId || nextInstallationId > 0);
        if (!removeOldInstallation && !removeOldRepoIndex)
        {
            return;
        }

        await WithSystemBrainAuthorityAsync(services, async () =>
        {
            if (removeOldInstallation && ResolveIndex(services, currentInstallationId) is { } oldInstIndex)
            {
                await oldInstIndex.Remove(connectionKey).ConfigureAwait(true);
            }

            if (removeOldRepoIndex && ResolveIndex(services, -currentRepositoryId) is { } oldRepoIndex)
            {
                await oldRepoIndex.Remove(connectionKey).ConfigureAwait(true);
            }
        }).ConfigureAwait(true);
    }

    public static async Task RegisterConnectedAsync(
        IServiceProvider? services,
        string connectionKey,
        long installationId,
        long repositoryId,
        bool isDirectAuth)
    {
        if (installationId <= 0 && (!isDirectAuth || repositoryId <= 0))
        {
            return;
        }

        await WithSystemBrainAuthorityAsync(services, async () =>
        {
            if (installationId > 0 && ResolveIndex(services, installationId) is { } instIndex)
            {
                await instIndex.Add(connectionKey).ConfigureAwait(true);
            }

            if (isDirectAuth && repositoryId > 0 && ResolveIndex(services, -repositoryId) is { } repoIndex)
            {
                await repoIndex.Add(connectionKey).ConfigureAwait(true);
            }
        }).ConfigureAwait(true);
    }

    public static async Task UnregisterDisconnectedAsync(
        IServiceProvider? services,
        string connectionKey,
        long installationId,
        long repositoryId)
    {
        if (installationId <= 0 && repositoryId <= 0)
        {
            return;
        }

        await WithSystemBrainAuthorityAsync(services, async () =>
        {
            if (installationId > 0 && ResolveIndex(services, installationId) is { } instIndex)
            {
                await instIndex.Remove(connectionKey).ConfigureAwait(true);
            }

            if (repositoryId > 0 && ResolveIndex(services, -repositoryId) is { } repoIndex)
            {
                await repoIndex.Remove(connectionKey).ConfigureAwait(true);
            }
        }).ConfigureAwait(true);
    }

    // The installation/repository index is a plain neuron in the system brain (06-06d); negative ids index PAT repositories.
    private static IGitHubRepositoryIndex? ResolveIndex(IServiceProvider? services, long installationOrNegRepoId)
    {
        if (services?.GetService(typeof(Func<long, IGitHubRepositoryIndex>)) is Func<long, IGitHubRepositoryIndex> resolver
            && services.GetService(typeof(IGrainFactory)) is null)
        {
            return resolver(installationOrNegRepoId);
        }

        return GitHubHookKeys.Owners.Index(services, IGitHubRepositoryIndex.Key(installationOrNegRepoId));
    }

    private static async Task WithSystemBrainAuthorityAsync(IServiceProvider? services, Func<Task> action)
    {
        using (GitHubHookKeys.Owners.AsModule(services, IGitHubRepositoryIndex.SystemBrain))
        {
            await action().ConfigureAwait(true);
        }
    }
}
