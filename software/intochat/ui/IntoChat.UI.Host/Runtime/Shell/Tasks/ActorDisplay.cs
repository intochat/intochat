namespace IntoChat.Apps.Tasks;

internal static class ActorDisplay
{
    public const string You = "You", Guest = "You (Guest)", Ino = "@Ino", Unassigned = "Unassigned";
    private const string OwnerPlaceholder = "owner", GuestPrefix = "try-";

    public static string Name(string? principal, string? ownerPrincipal = null)
    {
        var who = principal?.Trim();
        if (string.IsNullOrEmpty(who)) { return Unassigned; }
        if (who.StartsWith(GuestPrefix, StringComparison.Ordinal)) { return Guest; }
        if (string.Equals(who, OwnerPlaceholder, StringComparison.Ordinal)
            || (ownerPrincipal is { Length: > 0 } && string.Equals(who, ownerPrincipal.Trim(), StringComparison.Ordinal)))
        {
            return You;
        }
        return string.Equals(who, "ino", StringComparison.OrdinalIgnoreCase) || string.Equals(who, "app.ino", StringComparison.Ordinal)
            ? Ino
            : who;
    }
}
