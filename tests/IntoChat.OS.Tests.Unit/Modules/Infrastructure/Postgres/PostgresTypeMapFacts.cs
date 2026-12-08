namespace IntoChat.OS.Modules.Postgres.Tests.Unit;

public sealed class PostgresTypeMapFacts
{
    [Fact]
    public void DatabaseAndTableTypesCollapseOntoCanonicalTableTypes()
    {
        (string Type, string Expected)[] pairs =
        [
            ("bool", "boolean"), ("int4", "number"), ("bigint", "number"), ("double precision", "number"),
            ("numeric", "number"), ("money", "number"), ("uuid", "text"), ("jsonb", "text"), ("timestamptz", "text"),
            ("text", "text"), ("number", "number"), ("date", "date"), ("boolean", "boolean"),
        ];
        foreach (var (type, expected) in pairs)
        {
            Assert.Equal(expected, PostgresTypeMap.ToTableType(type));
        }
    }
}
