namespace IntoChat.OS.Modules;

public sealed record Secret
{
    private Secret(string name) => Name = name;

    public string Name { get; }

    public static Secret Named(string name) => new(Names.Require(name, nameof(name), "secret"));
}
