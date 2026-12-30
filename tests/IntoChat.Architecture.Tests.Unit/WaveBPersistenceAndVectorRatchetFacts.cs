using System.Reflection;
using System.Xml.Linq;
using IntoChat.Sdk.Memory;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.Storage;
using Sqlite.Software.Sqlite;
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

    private static Type RequireType(string assemblyName, string fullTypeName)
    {
        var assembly = ProductionArchitecture.Assemblies.FirstOrDefault(a =>
            string.Equals(a.GetName().Name, assemblyName, StringComparison.Ordinal));
        Assert.NotNull(assembly);

        var type = ProductionArchitecture.Types.FirstOrDefault(t =>
            t.Assembly == assembly && string.Equals(t.FullName, fullTypeName, StringComparison.Ordinal));
        Assert.NotNull(type);
        return type!;
    }

    private static CompilationUnitSyntax ParseSyntaxRoot(params string[] relativePathSegments)
    {
        var path = Path.Combine([RepoRoot, .. relativePathSegments]);
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path));
        return tree.GetCompilationUnitRoot();
    }

    [Fact]
    public void FakeSqliteVectorIndex_IsPermanentlyDeleted()
    {
        Assert.DoesNotContain(
            ProductionArchitecture.Types,
            static t => string.Equals(t.Name, "SqliteVectorIndex", StringComparison.Ordinal));
    }

    [Fact]
    public void PgVectorHybridStore_ImplementsIVectorIndexWithBoundedFallback()
    {
        var storeType = RequireType("IntoChat.Software.Memory", "IntoChat.Software.Memory.Internal.PgVectorHybridStore");

        Assert.True(
            typeof(IVectorIndex).IsAssignableFrom(storeType),
            "PgVectorHybridStore must implement IVectorIndex.");

        var dimensions = storeType.GetField("Dimensions", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue();
        Assert.Equal(256, dimensions);

        var tableName = storeType.GetField("TableName", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue();
        Assert.Equal("memory_vectors", tableName);

        var maxFallbackScanRows = storeType.GetField("MaxFallbackScanRows", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue();
        Assert.True(maxFallbackScanRows is int rows && rows > 0, "PgVectorHybridStore.MaxFallbackScanRows must be a positive constant.");

        var root = ParseSyntaxRoot("software", "intochat", "memory", "Internal", "PgVectorHybridStore.cs");
        var referencesNotSupported = root.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Any(static id => string.Equals(id.Identifier.ValueText, nameof(NotSupportedException), StringComparison.Ordinal));
        Assert.False(referencesNotSupported, "PgVectorHybridStore must not reference or throw NotSupportedException.");
    }

    [Fact]
    public void PostgresSoftware_ProvidesLocalHostAndNativeAotOrleansStorage()
    {
        _ = RequireType("Postgres.Software.Postgres", "Postgres.Software.Postgres.Internal.LocalPostgresHost");

        var grainStorageType = RequireType("Postgres.Software.Postgres", "Postgres.Software.Postgres.Internal.PostgresGrainStorage");
        Assert.True(
            typeof(IGrainStorage).IsAssignableFrom(grainStorageType),
            "PostgresGrainStorage must implement IGrainStorage.");

        var reminderTableType = RequireType("Postgres.Software.Postgres", "Postgres.Software.Postgres.Internal.PostgresReminderTable");
        Assert.True(
            typeof(IReminderTable).IsAssignableFrom(reminderTableType),
            "PostgresReminderTable must implement IReminderTable.");
    }

    [Fact]
    public void AspireBrainDatabaseHosting_SupportsPostgres18WithPgAdminAndPgRust()
    {
        var hostingType = RequireType("IntoChat.Aspire", "IntoChat.Aspire.Hosting.BrainDatabaseHosting");

        var pgImage = hostingType.GetField("DefaultPostgresImage", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string;
        var pgTag = hostingType.GetField("DefaultPostgresTag", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string;
        var pgRustImage = hostingType.GetField("DefaultPgRustImage", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string;

        Assert.Equal("pgvector/pgvector", pgImage);
        Assert.Equal("pg18", pgTag);
        Assert.NotNull(pgRustImage);
        Assert.Contains("pgrust", pgRustImage, StringComparison.OrdinalIgnoreCase);

        var root = ParseSyntaxRoot("tools", "IntoChat.Aspire", "AppHost", "Hosting", "BrainDatabaseHosting.cs");
        var invokesWithPgAdmin = root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Select(static inv => inv.Expression)
            .OfType<MemberAccessExpressionSyntax>()
            .Any(static ma => string.Equals(ma.Name.Identifier.ValueText, "WithPgAdmin", StringComparison.Ordinal));
        Assert.True(invokesWithPgAdmin, "BrainDatabaseHosting must invoke WithPgAdmin().");
    }

    [Fact]
    public void RelateGraph_UsesBoundedHeaderStateWithoutUnboundedDictionaries()
    {
        var graphType = RequireType("RelateDb.Software.Relate", "RelateDb.Software.Relate.Internal.RelateGraph");
        var headerStateType = RequireType("RelateDb.Software.Relate", "RelateDb.Software.Relate.Internal.RelateGraphHeaderState");

        var baseType = graphType.BaseType;
        Assert.NotNull(baseType);
        Assert.True(
            baseType!.IsGenericType && baseType.GetGenericArguments().Contains(headerStateType),
            "RelateGraph must use RelateGraphHeaderState as its bounded neuron state.");

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var inspectedTypes = new[] { graphType, headerStateType };
        foreach (var inspected in inspectedTypes)
        {
            var memberTypes = inspected.GetFields(flags).Select(static f => f.FieldType)
                .Concat(inspected.GetProperties(flags).Select(static p => p.PropertyType));

            foreach (var memberType in memberTypes)
            {
                if (!memberType.IsGenericType || memberType.GetGenericTypeDefinition() != typeof(Dictionary<,>))
                {
                    continue;
                }

                var args = memberType.GetGenericArguments();
                var isUnboundedGraphMap = args.Length == 2
                    && args[0] == typeof(string)
                    && args[1].Name is "GraphNodeDto" or "GraphEdgeDto";
                Assert.False(isUnboundedGraphMap, $"{inspected.Name} must not hold unbounded Dictionary<string, {args[1].Name}> state.");
            }
        }
    }

    [Fact]
    public void RelateSoftware_ProvidesNativeRelateRlAndPostgresCteFallback()
    {
        var graphStoreType = RequireType("RelateDb.Software.Relate", "RelateDb.Software.Relate.Internal.IGraphStore");
        var nativeType = RequireType("RelateDb.Software.Relate", "RelateDb.Software.Relate.Internal.RelateNativeStore");
        var fallbackType = RequireType("RelateDb.Software.Relate", "RelateDb.Software.Relate.Internal.PostgresGraphFallbackStore");
        var adaptiveType = RequireType("RelateDb.Software.Relate", "RelateDb.Software.Relate.Internal.AdaptiveGraphStore");

        Assert.True(graphStoreType.IsAssignableFrom(nativeType), "RelateNativeStore must implement IGraphStore.");
        Assert.True(graphStoreType.IsAssignableFrom(fallbackType), "PostgresGraphFallbackStore must implement IGraphStore.");
        Assert.True(graphStoreType.IsAssignableFrom(adaptiveType), "AdaptiveGraphStore must implement IGraphStore.");

        var nativeRoot = ParseSyntaxRoot("software", "relatedb", "relate", "Internal", "RelateNativeStore.cs");
        var usesRelateConnection = nativeRoot.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Any(static id => string.Equals(id.Identifier.ValueText, "RelateDbConnection", StringComparison.Ordinal));
        Assert.True(usesRelateConnection, "RelateNativeStore must use RelateDbConnection.");

        var fallbackRoot = ParseSyntaxRoot("software", "relatedb", "relate", "Internal", "PostgresGraphFallbackStore.cs");
        var usesRecursiveCte = fallbackRoot.DescendantNodes()
            .OfType<LiteralExpressionSyntax>()
            .Where(static lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
            .Any(static lit => lit.Token.ValueText.Contains("WITH RECURSIVE", StringComparison.Ordinal));
        Assert.True(usesRecursiveCte, "PostgresGraphFallbackStore must execute a SQL WITH RECURSIVE CTE query.");
    }

    [Fact]
    public void SettingsSoftware_ProvidesAes256GcmBackupExportWorker()
    {
        var workerType = RequireType("IntoChat.Software.Settings", "IntoChat.Software.Settings.Internal.Storage.BackupExportWorker");
        Assert.True(
            typeof(BackgroundService).IsAssignableFrom(workerType),
            "BackupExportWorker must derive from BackgroundService.");

        var root = ParseSyntaxRoot("software", "intochat", "settings", "Internal", "Storage", "BackupExportWorker.cs");

        var constructsAesGcm = root.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Any(static creation => string.Equals(creation.Type.ToString(), "AesGcm", StringComparison.Ordinal)
                || creation.Type.ToString().EndsWith(".AesGcm", StringComparison.Ordinal));
        Assert.True(constructsAesGcm, "BackupExportWorker must encrypt backups using AesGcm.");

        var referencesNotificationsInbox = root.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Any(static id => string.Equals(id.Identifier.ValueText, "INotificationsInbox", StringComparison.Ordinal));
        Assert.True(referencesNotificationsInbox, "BackupExportWorker must deliver milestone notifications via INotificationsInbox.");
    }

    [Fact]
    public void SqliteOrleansStorageProvider_IsPermanentlyDeleted()
    {
        string[] deletedTypeNames =
        [
            "SqliteOrleansStorageProvider",
            "SqliteGrainStorage",
            "SqliteReminderTable",
        ];

        foreach (var deletedName in deletedTypeNames)
        {
            Assert.DoesNotContain(
                ProductionArchitecture.Types,
                t => string.Equals(t.Name, deletedName, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(
            SqliteSoftware.Descriptor.ProvidedCapabilities,
            static cap => string.Equals(cap, "orleans.storage.sqlite", StringComparison.OrdinalIgnoreCase));

        var sqliteAssembly = typeof(SqliteSoftware).Assembly;
        var sqliteTypes = ProductionArchitecture.Types.Where(t => t.Assembly == sqliteAssembly).ToArray();
        Assert.DoesNotContain(sqliteTypes, static t => typeof(IGrainStorage).IsAssignableFrom(t) || typeof(IReminderTable).IsAssignableFrom(t));
        Assert.DoesNotContain(
            sqliteTypes,
            static t => t.GetInterfaces().Any(static i => string.Equals(i.Name, "IOrleansStorageProvider", StringComparison.Ordinal)));
    }

    [Fact]
    public void IntoChatOs_EmbedsAppIconAndUsesDynamicKernelBinding()
    {
        var csprojPath = Path.Combine(RepoRoot, "os", "IntoChat.OS", "IntoChat.OS.csproj");
        var appIcons = XDocument.Load(csprojPath)
            .Descendants("ApplicationIcon")
            .Select(static e => e.Value.Replace('\\', '/'))
            .ToList();
        Assert.Contains(appIcons, static icon => icon.EndsWith("/app_icon.ico", StringComparison.Ordinal)
            || string.Equals(icon, "app_icon.ico", StringComparison.Ordinal));

        var programRoot = ParseSyntaxRoot("os", "IntoChat.OS", "Program.cs");
        var stringLiterals = programRoot.DescendantNodes()
            .OfType<LiteralExpressionSyntax>()
            .Where(static lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
            .Select(static lit => lit.Token.ValueText)
            .ToList();

        Assert.Contains(stringLiterals, static s => string.Equals(s, "ASPNETCORE_URLS", StringComparison.Ordinal));
        Assert.DoesNotContain(stringLiterals, static s => string.Equals(s, "http://localhost:5310", StringComparison.Ordinal));
    }
}
