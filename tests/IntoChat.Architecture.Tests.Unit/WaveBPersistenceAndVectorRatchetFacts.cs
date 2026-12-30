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
    public void PgVectorHybridStore_ImplementsIVectorIndexWithBoundedFallback()
    {
        var path = Path.Combine(RepoRoot, "software", "intochat", "memory", "Internal", "PgVectorHybridStore.cs");
        Assert.True(File.Exists(path), $"Expected PgVectorHybridStore at {path}");

        var source = File.ReadAllText(path);
        Assert.Contains(": IVectorIndex", source, StringComparison.Ordinal);
        Assert.Contains("memory_vectors", source, StringComparison.Ordinal);
        Assert.Contains("Dimensions = 256", source, StringComparison.Ordinal);
        Assert.Contains("MaxFallbackScanRows", source, StringComparison.Ordinal);
        Assert.DoesNotContain("NotSupportedException", source, StringComparison.Ordinal);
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

    [Fact]
    public void RelateGraph_UsesBoundedHeaderStateWithoutUnboundedDictionaries()
    {
        var path = Path.Combine(RepoRoot, "software", "relatedb", "relate", "Internal", "RelateGraph.cs");
        Assert.True(File.Exists(path), $"Expected RelateGraph at {path}");

        var source = File.ReadAllText(path);
        Assert.Contains("RelateGraphHeaderState", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Dictionary<string, GraphNodeDto>", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Dictionary<string, GraphEdgeDto>", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RelateSoftware_ProvidesNativeRelateRlAndPostgresCteFallback()
    {
        var internalDir = Path.Combine(RepoRoot, "software", "relatedb", "relate", "Internal");
        var nativePath = Path.Combine(internalDir, "RelateNativeStore.cs");
        var fallbackPath = Path.Combine(internalDir, "PostgresGraphFallbackStore.cs");
        var adaptivePath = Path.Combine(internalDir, "AdaptiveGraphStore.cs");

        Assert.True(File.Exists(nativePath));
        Assert.True(File.Exists(fallbackPath));
        Assert.True(File.Exists(adaptivePath));
        Assert.Contains("RelateDbConnection", File.ReadAllText(nativePath), StringComparison.Ordinal);
        Assert.Contains("WITH RECURSIVE", File.ReadAllText(fallbackPath), StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsSoftware_ProvidesAes256GcmBackupExportWorker()
    {
        var workerPath = Path.Combine(RepoRoot, "software", "intochat", "settings", "Internal", "Storage", "BackupExportWorker.cs");
        Assert.True(File.Exists(workerPath), $"Expected BackupExportWorker at {workerPath}");

        var source = File.ReadAllText(workerPath);
        Assert.Contains("AesGcm", source, StringComparison.Ordinal);
        Assert.Contains("INotificationsInbox", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SqliteOrleansStorageProvider_IsPermanentlyDeleted()
    {
        var internalDir = Path.Combine(RepoRoot, "software", "sqlite", "sqlite", "Internal");
        Assert.False(File.Exists(Path.Combine(internalDir, "SqliteOrleansStorageProvider.cs")));
        Assert.False(File.Exists(Path.Combine(internalDir, "SqliteGrainStorage.cs")));
        Assert.False(File.Exists(Path.Combine(internalDir, "SqliteReminderTable.cs")));

        var sqliteSoftware = File.ReadAllText(Path.Combine(RepoRoot, "software", "sqlite", "sqlite", "SqliteSoftware.cs"));
        Assert.DoesNotContain("orleans.storage.sqlite", sqliteSoftware, StringComparison.Ordinal);
        Assert.DoesNotContain("IOrleansStorageProvider", sqliteSoftware, StringComparison.Ordinal);
    }

    [Fact]
    public void IntoChatOs_EmbedsAppIconAndUsesDynamicKernelBinding()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot, "os", "IntoChat.OS", "IntoChat.OS.csproj"));
        Assert.Contains("app_icon.ico", csproj, StringComparison.Ordinal);

        var program = File.ReadAllText(Path.Combine(RepoRoot, "os", "IntoChat.OS", "Program.cs"));
        Assert.Contains("ASPNETCORE_URLS", program, StringComparison.Ordinal);
        Assert.DoesNotContain("\"http://localhost:5310\"", program, StringComparison.Ordinal);
    }
}
