namespace IntoChat.OS.UI;

// The one name an app shows for who did or owns something: a guest visitor is "You (Guest)", the brain's owner "You", Ino "@Ino".
public static class ActorDisplay
{
    public const string You = "You", Guest = "You (Guest)", Ino = "@Ino", Unassigned = "Unassigned";

    // "owner" is the placeholder apps store for the brain's own person; the guest prefix matches GuestSurface.BrainPrefix.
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
