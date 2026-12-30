namespace IntoChat.Software.Settings.Internal.Panes;

internal sealed record MascotEntry(string Id, string DefaultName, string Tagline)
{
    public string LottieAsset => $"assets/lottie/mascots/{Id}/{Id}.lottie";
}

internal static class MascotCatalog
{
    public static readonly MascotEntry[] All =
    [
        new("ino", "Ino", "Orbital guide · expressive & focused"),
        new("sizzy", "Sizzy", "Playful spark · energetic"),
        new("yasya", "Yasya", "Warm studio companion"),
        new("ember", "Ember", "Solar kinetic · driven"),
        new("mochi", "Mochi", "Soft pastel · gentle"),
        new("nyx", "Nyx", "Midnight owl · analytical"),
        new("pip", "Pip", "Swift sprite · concise"),
        new("bramble", "Bramble", "Woodland sage · steady"),
        new("kumo", "Kumo", "Cloud drifter · serene"),
        new("vex", "Vex", "Tactical pulse · sharp"),
    ];

    public static MascotEntry Find(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var trimmed = id.Trim();
            foreach (var m in All)
            {
                if (string.Equals(m.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return m;
                }
            }
        }

        return All[0];
    }

    public static MascotEntry Step(string? currentId, int delta)
    {
        var idx = 0;
        if (!string.IsNullOrWhiteSpace(currentId))
        {
            for (var i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, currentId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
        }

        var next = ((idx + delta) % All.Length + All.Length) % All.Length;
        return All[next];
    }
}
