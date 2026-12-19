using System.Reflection;
using System.Text.Json;
using DigitalBrain.Operations;

namespace DigitalBrain.Capabilities.Storage.Tests.Unit;

public sealed class QuotaFacts
{
    [Fact]
    public void Known_carries_used_and_total()
    {
        var quota = Quota.Known(10, 100);
        Assert.Equal((QuotaState.Known, 10L, 100L, false), (quota.State, quota.Used, quota.Total, quota.Pooled));
    }

    [Fact]
    public void Unlimited_has_no_total()
    {
        var quota = Quota.Unlimited(10);
        Assert.Equal((QuotaState.Unlimited, 10L, null), (quota.State, quota.Used, quota.Total));
    }

    [Fact]
    public void Unknown_is_never_zero()
    {
        Assert.Equal(QuotaState.Unknown, Quota.Unknown.State);
        Assert.Null(Quota.Unknown.Used);
        Assert.Null(Quota.Unknown.Total);
    }

    [Theory]
    [InlineData(101, 100)]
    [InlineData(-1, 100)]
    [InlineData(0, -1)]
    public void Known_rejects_impossible_values(long used, long total)
        => Assert.Throws<ArgumentOutOfRangeException>(() => Quota.Known(used, total));

    [Fact]
    public void States_reject_inconsistent_numbers()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Quota(QuotaState.Unknown, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Quota(QuotaState.Known, null, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Quota(QuotaState.Unlimited, 1, 10));
    }

    [Fact]
    public void Json_round_trip_keeps_state()
    {
        foreach (var quota in new[] { Quota.Known(1, 2, pooled: true), Quota.Unlimited(5), Quota.Unknown })
        {
            Assert.Equal(quota, JsonSerializer.Deserialize<Quota>(JsonSerializer.Serialize(quota)));
        }
        Assert.NotEqual(Quota.Unlimited(0).State, Quota.Unknown.State);
    }
}

public sealed class ItemIdFacts
{
    [Fact]
    public void Equality_is_ordinal_on_value()
    {
        Assert.Equal(new ItemId("a/B"), new ItemId("a/B"));
        Assert.NotEqual(new ItemId("a/B"), new ItemId("a/b"));
    }

    [Fact]
    public void Is_opaque()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        Assert.Equal(["Value"], typeof(ItemId).GetProperties(all).Select(p => p.Name));
        var methods = typeof(ItemId).GetMethods(all)
            .Where(m => !m.IsSpecialName)
            .Select(m => m.Name)
            .Where(n => n is not ("ToString" or "Equals" or "GetHashCode" or "Deconstruct"))
            .ToList();
        Assert.Empty(methods);
    }
}

public sealed class ListQueryFacts
{
    [Fact]
    public void Defaults_are_folder_then_name_hundred()
    {
        var query = new ListQuery();
        Assert.Equal((100, SortKey.FolderThenName, false, null), (query.PageSize, query.Sort, query.Descending, query.Cursor));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(5000, 1000)]
    [InlineData(250, 250)]
    public void Page_size_is_clamped(int asked, int expected)
    {
        Assert.Equal(expected, new ListQuery(PageSize: asked).PageSize);
        Assert.Equal(expected, new SearchQuery("x", PageSize: asked).PageSize);
        Assert.Equal(expected, (new ListQuery() with { PageSize = asked }).PageSize);
    }

    [Fact]
    public void Undefined_sort_is_rejected() => Assert.Throws<ArgumentOutOfRangeException>(() => new ListQuery(Sort: (SortKey)99));

    [Fact]
    public void Search_defaults_to_name_mode_and_rejects_empty_text()
    {
        Assert.Equal(SearchMode.Name, new SearchQuery("x").Mode);
        Assert.Throws<ArgumentException>(() => new SearchQuery(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SearchQuery("x", (SearchMode)7));
    }
}

public sealed class WritePlanFacts
{
    private static readonly ItemId Folder = new("f");
    private static readonly ItemId File = new("x");

    public static TheoryData<WritePlan> Factories() => new()
    {
        WritePlan.CreateFolder(Folder, "n"),
        WritePlan.WriteFile(Folder, "n", new byte[] { 1 }),
        WritePlan.Move(File, Folder),
        WritePlan.Copy(File, Folder),
        WritePlan.Rename(File, "m"),
        WritePlan.Delete(File),
    };

    [Theory]
    [MemberData(nameof(Factories))]
    public void Every_factory_defaults_conflict_to_fail(WritePlan plan)
    {
        Assert.Equal(ConflictPolicy.Fail, plan.Conflict);
        Assert.False(plan.DryRun);
    }

    [Fact]
    public void Delete_defaults_to_trash()
    {
        var plan = WritePlan.Delete(File);
        Assert.Equal((WriteKind.Delete, false), (plan.Kind, plan.Permanent));
        Assert.True(WritePlan.Delete(File, permanent: true).Permanent);
    }

    [Fact]
    public void Overwrite_only_by_explicit_argument()
        => Assert.Equal(ConflictPolicy.Overwrite, WritePlan.Copy(File, Folder, ConflictPolicy.Overwrite).Conflict);

    [Fact]
    public void Is_an_operation_plan_and_dry_run_flows()
    {
        OperationPlan plan = WritePlan.Move(File, Folder) with { DryRun = true };
        Assert.True(plan.DryRun);
        Assert.True(typeof(OperationPlan).IsAssignableFrom(typeof(WritePlan)));
    }
}
