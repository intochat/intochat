using DigitalBrain.UI;

namespace IntoChat.Features.Studios.Shared;

internal static class StudioWindowIntent
{
    public static Intent OpenApp(string app, string? input = null)
        => new(
            IntentKind.OpenWindow,
            $"os://window/open?app={app}" + (string.IsNullOrEmpty(input) ? string.Empty : $"&input={Uri.EscapeDataString(input)}"));
}
