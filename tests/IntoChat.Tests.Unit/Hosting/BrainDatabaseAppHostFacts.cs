using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Aspire.Hosting;
using Xunit;

namespace IntoChat.Tests.Unit.Hosting;

public sealed class BrainDatabaseAppHostFacts
{
    [Fact]
    public void TryAddBrainDatabase_DefaultUnconfigured_ReturnsNullAndAddsNoContainers()
    {
        var builder = DistributedApplication.CreateBuilder([]);
        var handle = BrainDatabaseHosting.TryAddBrainDatabase(builder, []);

        Assert.Null(handle);
        Assert.Empty(builder.Resources.OfType<ContainerResource>());
    }

    [Fact]
    public void TryAddBrainDatabase_PostgresFlag_AddsPgVector18AndPgAdmin()
    {
        var builder = DistributedApplication.CreateBuilder([]);
        var handle = BrainDatabaseHosting.TryAddBrainDatabase(builder, ["--db", "postgres"]);

        Assert.NotNull(handle);
        Assert.Equal("postgres", handle.Mode);
        Assert.NotNull(handle.PostgresDatabase);
        Assert.Contains(builder.Resources, r => r.Name == "postgres");
        Assert.Contains(builder.Resources, r => r.Name == BrainDatabaseHosting.DatabaseName);
        Assert.Contains(builder.Resources, r => r.Name.Contains("pgadmin", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TryAddBrainDatabase_PgRustFlag_AddsPgRustContainer()
    {
        var builder = DistributedApplication.CreateBuilder([]);
        var handle = BrainDatabaseHosting.TryAddBrainDatabase(builder, ["--db", "pgrust"]);

        Assert.NotNull(handle);
        Assert.Equal("pgrust", handle.Mode);
        Assert.NotNull(handle.PgRustContainer);
        Assert.Contains(builder.Resources, r => r.Name == "pgrust");
    }
}
