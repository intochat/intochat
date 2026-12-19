namespace IntoChat.OS.Modules.AI;

public sealed class SystemOneOptions
{
    public string Endpoint { get; set; } = "https://api.typesafe.ai";
    public string Model { get; set; } = "jev-latest";
    public bool FastPath { get; set; } = true;
    public double FastPathConfidence { get; set; } = 0.92;
}
