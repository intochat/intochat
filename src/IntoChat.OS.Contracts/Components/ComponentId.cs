namespace IntoChat.OS.Components;

public readonly record struct ComponentId(string Value)
{
    public override string ToString() => Value ?? string.Empty;
}
