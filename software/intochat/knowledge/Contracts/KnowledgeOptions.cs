namespace IntoChat.Software.Knowledge.Contracts;

public sealed class KnowledgeOptions
{
    public bool Enabled { get; set; } = true;
    public int AutoRecompileThreshold { get; set; } = 8;
    public double MaxVennIntervalWidth { get; set; } = 0.12;
}
