namespace IntoChat.Host.Kernel;

public sealed record Feature(string Name, string Version, string Owner)
{
    public string Provider => $"feature:{Owner}/{Name}";
}
