namespace IntoChat.UI;

public sealed record View(string Title, Node Root)
{
    public const string ActRoute = "act";
}
