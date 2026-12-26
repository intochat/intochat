namespace IntoChat.Relate;

public sealed class RelateOptions
{
    public bool Enabled { get; set; } = true;
    public int MaxRowsPerQuery { get; set; } = 1000;
}
