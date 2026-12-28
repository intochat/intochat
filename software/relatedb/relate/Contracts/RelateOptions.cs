namespace RelateDb.Software.Relate.Contracts;

public sealed class RelateOptions
{
    public const string BackendAuto = "auto";
    public const string BackendRelateRl = "relate-rl";
    public const string BackendPostgresCte = "postgres-cte";

    public bool Enabled { get; set; } = true;
    public int MaxRowsPerQuery { get; set; } = 1000;
    public string Backend { get; set; } = BackendAuto;
    public string? StorageDirectory { get; set; }
}
