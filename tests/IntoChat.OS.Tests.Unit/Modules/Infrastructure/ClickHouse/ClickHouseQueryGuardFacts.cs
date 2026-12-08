namespace IntoChat.OS.Modules.ClickHouse.Tests.Unit;

public sealed class ClickHouseQueryGuardFacts
{
    [Fact]
    public void ValidatesSingleReadOnlySelectsAndRejectsMutationsOrExternalFunctions()
    {
        string[] accepted = ["SELECT 1", "  select a, b from t where a = 'x; y' limit 5", "WITH q AS (SELECT 1 AS n) SELECT n FROM q", "SELECT format('{}', a) FROM t"];
        Assert.All(accepted, ClickHouseQueryGuard.Validate);

        string[] rejected =
        [
            "", "   ", "INSERT INTO t VALUES (1)", "SELECT 1; SELECT 2", "SELECT 1 -- trailing", "SELECT 1 /* c */",
            "SELECT 1 FORMAT JSON", "SELECT 1 SETTINGS max_threads = 1", "SELECT 1 INTO OUTFILE 'x'",
            "SELECT * FROM url('http://example.test', CSV)", "SELECT * FROM s3Cluster('c', 'u')", "SELECT 'unterminated",
        ];
        Assert.All(rejected, sql => Assert.Throws<ArgumentException>(() => ClickHouseQueryGuard.Validate(sql)));

        Assert.Equal("String", ClickHouseTypeMap.Unwrap(" Nullable(LowCardinality(String)) "));
        Assert.Equal("Array(Nullable(Int8))", ClickHouseTypeMap.Unwrap("Array(Nullable(Int8))"));
    }

    [Fact]
    public void TextInsideLiteralsNeverTripsTheTokenChecks()
    {
        ClickHouseQueryGuard.Validate("SELECT 'DROP TABLE t', \"INSERT\" FROM t");
        Assert.Equal("SELECT '?', \"?\" FROM t", ClickHouseQueryGuard.MaskQuoted("SELECT 'DROP TABLE t', \"INSERT\" FROM t"));
    }

    [Fact]
    public void AnOverlongQueryIsRejectedWithTheLengthInTheMessage()
    {
        var error = Assert.Throws<ArgumentException>(() => ClickHouseQueryGuard.Validate("SELECT " + new string('1', 20_001)));
        Assert.Contains("20000", error.Message, StringComparison.Ordinal);
    }
}
