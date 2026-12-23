namespace IntoChat.UI;

public static partial class Kit
{
    public static LottieNode Lottie(
        string asset,
        double width = 48,
        double height = 48,
        bool loop = true,
        bool autoplay = true,
        double speed = 1.0,
        string? fallbackIcon = null,
        string automationName = "")
        => new(asset ?? string.Empty, width, height, loop, autoplay, speed, fallbackIcon, automationName);
}
