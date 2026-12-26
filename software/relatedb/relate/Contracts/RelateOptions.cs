namespace RelateDb.Software.Relate.Contracts;

public sealed class RelateOptions
{
    public bool Enabled { get; set; } = true;
    public int MaxRowsPerQuery { get; set; } = 1000;
}
