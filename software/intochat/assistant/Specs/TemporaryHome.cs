using IntoChat.Sdk.AI;
using IntoChat.Software.Assistant.Specs;
using Xunit;

[assembly: AssemblyFixture(typeof(TemporaryHome))]

namespace IntoChat.Software.Assistant.Specs;

/// <summary>
/// Gives the whole test run its own home and keeps it off the local network. Cluster discovery and the local
/// model runtime otherwise use the person's ~/.intochat and look for a cluster by broadcast.
/// </summary>
public sealed class TemporaryHome : IDisposable
{
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("intochat-assistant-specs-");
    private readonly List<(string Name, string? Value)> _before = [];

    public TemporaryHome()
    {
        Set("IntoChatOS__Home", _home.FullName);
        Set("INTOCHAT_DISABLE_LOCAL_DISCOVERY", "1");
        Set("INTOCHAT_SPARK_STATE_FILE", null);
        if (!OperatingSystem.IsWindows())
        {
            Set("HOME", _home.FullName);
        }
    }

    public string Path => _home.FullName;

    public void Dispose()
    {
        foreach (var (name, value) in _before)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        _home.Delete(recursive: true);
    }

    private void Set(string name, string? value)
    {
        _before.Add((name, Environment.GetEnvironmentVariable(name)));
        Environment.SetEnvironmentVariable(name, value);
    }
}

/// <summary>Facts that move the cluster file for the whole process. They never run beside another test.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SparkStateFile
{
    public const string Name = "spark-state-file";
}

[Collection(SparkStateFile.Name)]
public sealed class TemporaryHomeFacts(TemporaryHome home)
{
    [Fact]
    public async Task ASpecNeitherReadsThePersonsHomeNorSearchesTheNetwork()
    {
        Assert.Equal(home.Path, System.IO.Path.GetDirectoryName(SparkClusterStore.ResolveStateFilePath(home.Path)));
        Assert.Null(SparkClusterStore.TryRead(home.Path));
        Assert.True(SparkClusterStore.IsIsolatedTestEnvironment(home.Path));
        Assert.Null(await SparkClusterStore.DiscoverLanAsync(home.Path, ct: TestContext.Current.CancellationToken));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(home.Path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }
    }
}
