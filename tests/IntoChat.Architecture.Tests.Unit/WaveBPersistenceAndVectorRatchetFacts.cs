using Xunit;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class WaveBPersistenceAndVectorRatchetFacts
{
    private static string RepoRoot => FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate IntoChat.slnx from AppContext.BaseDirectory.");
    }

    [Fact]
    public void FakeSqliteVectorIndex_IsPermanentlyDeleted()
    {
        var deletedPath = Path.Combine(RepoRoot, "software", "intochat", "memory", "Internal", "SqliteVectorIndex.cs");
        Assert.False(File.Exists(deletedPath), $"Legacy fake vector index must stay deleted: {deletedPath}");
    }

    [Fact]
    public void PgVectorHybridStore_ImplementsMevdVectorStoreAndIVectorIndex()
    {
        var path = Path.Combine(RepoRoot, "software", "intochat", "memory", "Internal", "PgVectorHybridStore.cs");
        Assert.True(File.Exists(path), $"Expected MEVD PgVectorHybridStore at {path}");

        var source = File.ReadAllText(path);
        Assert.Contains("VectorStore, IVectorIndex", source, StringComparison.Ordinal);
        Assert.Contains("memory_vectors", source, StringComparison.Ordinal);
        Assert.Contains("Dimensions = 256", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PostgresSoftware_ProvidesLocalHostAndNativeAotOrleansStorage()
    {
        var internalDir = Path.Combine(RepoRoot, "software", "postgres", "postgres", "Internal");
        Assert.True(File.Exists(Path.Combine(internalDir, "LocalPostgresHost.cs")));
        Assert.True(File.Exists(Path.Combine(internalDir, "PostgresGrainStorage.cs")));
        Assert.True(File.Exists(Path.Combine(internalDir, "PostgresReminderTable.cs")));
    }

    [Fact]
    public void AspireBrainDatabaseHosting_SupportsPostgres18WithPgAdminAndPgRust()
    {
        var path = Path.Combine(RepoRoot, "tools", "IntoChat.Aspire", "AppHost", "Hosting", "BrainDatabaseHosting.cs");
        Assert.True(File.Exists(path), $"Expected Aspire BrainDatabaseHosting at {path}");

        var source = File.ReadAllText(path);
        Assert.Contains("WithPgAdmin()", source, StringComparison.Ordinal);
        Assert.Contains("pgvector/pgvector", source, StringComparison.Ordinal);
        Assert.Contains("pgrust", source, StringComparison.Ordinal);
    }
}
