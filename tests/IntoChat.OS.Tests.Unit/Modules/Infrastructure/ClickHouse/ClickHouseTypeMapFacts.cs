namespace IntoChat.OS.Modules.ClickHouse.Tests.Unit;

public sealed class ClickHouseTypeMapFacts
{
    [Fact]
    public void ColumnTypesCollapseOntoTheFourTableTypesAndCategoricals()
    {
        (string ClickHouseType, string Expected)[] mappings =
        [
            ("Int32", "number"), ("UInt64", "number"), ("Float64", "number"), ("Decimal(18, 4)", "number"),
            ("Int128", "text"), ("Bool", "boolean"), ("Date", "date"), ("Date32", "date"),
            ("DateTime", "text"), ("Array(Int32)", "text"), ("Nullable(Int64)", "number"),
            ("LowCardinality(Nullable(String))", "text"),
        ];
        foreach (var (ch, expected) in mappings)
        {
            Assert.Equal(expected, ClickHouseTypeMap.ToTableType(ch));
        }

        (string ClickHouseType, bool Expected)[] categoricals =
        [
            ("LowCardinality(String)", true), ("Nullable(LowCardinality(String))", true),
            ("Enum8('a' = 1, 'b' = 2)", true), ("String", false), ("Array(LowCardinality(String))", false),
        ];
        foreach (var (ch, expected) in categoricals)
        {
            Assert.Equal(expected, ClickHouseTypeMap.IsCategorical(ch));
        }
    }

    [Fact]
    public void ABlankTypeIsRejected()
        => Assert.Throws<ArgumentException>(() => ClickHouseTypeMap.ToTableType(" "));
}
