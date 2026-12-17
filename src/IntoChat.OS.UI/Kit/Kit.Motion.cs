using DigitalBrain.UI;

namespace IntoChat.OS.UI;

/// <summary>
/// Canonical bundled Lottie asset paths for <see cref="Kit.Lottie"/>.
/// </summary>
public static class MotionAssets
{
    public const string InoThinking = "assets/lottie/ino_thinking.json";
    public const string InoListening = "assets/lottie/ino_listening.json";
    public const string InoSpeaking = "assets/lottie/ino_speaking.json";
    public const string StatusSuccess = "assets/lottie/status_success.json";
    public const string LoadingOrbit = "assets/lottie/loading_orbit.json";
    public const string EmptyBrain = "assets/lottie/empty_brain.json";
    public const string SkillMastery = "assets/lottie/skill_mastery.json";
    public const string VaultLock = "assets/lottie/vault_lock.json";
    public const string BrainResonance = "assets/lottie/brain_resonance.json";
}

public static partial class Kit
{
    // ── Motion & Vector Animations ───────────────────────────────────────────

    /// <summary>Declarative Lottie vector animation (<see cref="LottieNode"/>) with reduced-motion fallback icon.</summary>
    [DesignComponent(
        "Media/Lottie",
        flutterSymbol: "UiLottie",
        csharpSnippet: """Lottie(MotionAssets.InoThinking, width: 48, height: 48, fallbackIcon: Icons.Sparkles)""",
        flutterTemplate: """UiLottie(asset: "{Asset}", width: {Width}, height: {Height}, loop: {Loop}, autoplay: {Autoplay}, speed: {Speed})""",
        CatalogKind = "lottie")]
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
