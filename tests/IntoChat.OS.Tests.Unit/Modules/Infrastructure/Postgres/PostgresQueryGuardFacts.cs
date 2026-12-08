namespace IntoChat.OS.Modules.Postgres.Tests.Unit;

public sealed class PostgresQueryGuardFacts
{
    [Fact]
    public void NormalizesSingleReadOnlySelectsAndRejectsUnsafeQueries()
    {
        (string Sql, string Expected)[] valid =
        [
            ("SELECT 1", "SELECT 1"),
            ("  select * from t where a = $1 ;  ", "select * from t where a = $1"),
            ("WITH q AS (SELECT 1) SELECT * FROM q", "WITH q AS (SELECT 1) SELECT * FROM q"),
            ("SELECT 'DROP TABLE t; --' AS note", "SELECT 'DROP TABLE t; --' AS note"),
        ];
        foreach (var (sql, expected) in valid)
        {
            Assert.Equal(expected, PostgresQueryGuard.Normalize(sql));
        }

        string[] invalid =
        [
            "", "DELETE FROM t", "SELECT 1; SELECT 2", "SELECT 1 -- c", "SELECT 1 /* c */",
            "SELECT * INTO t2 FROM t", "SELECT set_config('a', 'b', false)", "SELECT \"pg_sleep\"(5)",
            "SELECT pg_read_file('x')", "SELECT $$x$$", "SELECT E'\\x'", "SELECT 'unterminated",
        ];
        Assert.All(invalid, sql => Assert.Throws<ArgumentException>(() => PostgresQueryGuard.Normalize(sql)));
    }

    [Fact]
    public void MaskingKeepsIdentifiersVisibleAndHidesLiteralText()
        => Assert.Equal("SELECT  ?  FROM  col ", PostgresQueryGuard.MaskQuoted("SELECT 'DROP' FROM \"col\""));

    [Fact]
    public void AnOverlongQueryIsRejectedWithTheReason()
    {
        var error = Assert.Throws<ArgumentException>(() => PostgresQueryGuard.Normalize("SELECT " + new string('1', 20_001)));
        Assert.StartsWith(PostgresQueryGuard.Reason, error.Message, StringComparison.Ordinal);
    }
}
