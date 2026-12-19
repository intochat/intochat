namespace IntoChat.OS.UI;

/// <summary>
/// Generated design-system token constants aligned 1:1 with <c>DESIGN.md</c>, <c>figcraft_tokens.g.dart</c>, and <c>SPEC.md</c> §4.5.
/// </summary>
public static class DesignTokens
{
    // ── Spacing Scale ────────────────────────────────────────────────────────
    public const double Space2 = 2;
    public const double Space4 = 4;
    public const double Space6 = 6;
    public const double Space8 = 8;
    public const double Space10 = 10;
    public const double Space12 = 12;
    public const double Space14 = 14;
    public const double Space16 = 16;
    public const double Space18 = 18;
    public const double Space20 = 20;
    public const double Space24 = 24;
    public const double Space28 = 28;
    public const double Space32 = 32;
    public const double Space40 = 40;
    public const double Space48 = 48;
    public const double Space56 = 56;

    // ── Radii ────────────────────────────────────────────────────────────────
    public const double RadiusBar = 4;
    public const double RadiusXs = 6;
    public const double RadiusSm = 8;
    public const double RadiusButton = 10;
    public const double RadiusInput = 12;
    public const double RadiusCard = 14;
    public const double RadiusWindow = 16;
    public const double RadiusBubble = 18;
    public const double RadiusPanel = 20;
    public const double RadiusPill = 999;

    // ── Typography Scale (Inter / InterDisplay) ──────────────────────────────
    public const double TypeMicro = 11;
    public const double TypeGroup = 11.5;
    public const double TypeLabelSm = 12;
    public const double TypeCaption = 12.5;
    public const double TypeCompact = 13;
    public const double TypeInput = 13.5;
    public const double TypeBody = 14;
    public const double TypeCardTitle = 15;
    public const double TypeApprovalTitle = 16;
    public const double TypePopoverTitle = 17;
    public const double TypeSheetTitle = 20;
    public const double TypeHeroTitle = 28;
    public const double TypePageTitle = 30;
    public const double TypeDisplayNum = 40;

    // ── OS Chrome & Focus Depth Geometry (SPEC §4.5 / Bug 5) ─────────────────
    public const double OsBarHeight = 48;
    public const double BarButtonHeight = 36;
    public const double DockSlotSize = 40;
    public const double DockIconSize = 26;
    public const double DockFolderBadgeSize = 28;
    public const double TitleBarHeight = 38;
    public const double FocusedWindowBorderWidth = 1.5;
    public const double UnfocusedWindowBorderWidth = 1.0;
    public const double FocusedWindowHaloAlpha = 0.14;
    public const double UnfocusedWindowDimAlpha = 0.94;
    public const double BlurBar = 16;
    public const double BlurChrome = 30;

    // ── Motion Durations (ms) ────────────────────────────────────────────────
    public const int MotionFastMs = 120;
    public const int MotionBaseMs = 200;
    public const int MotionTransitionMs = 220;
    public const int MotionSlowMs = 340;
    public const int MotionSpinnerMs = 900;
    public const int MotionSkeletonMs = 1100;
    public const int MotionPulseMs = 1400;
    public const int MotionHintDelayMs = 350;

    /// <summary>Elevation shadow specifications matching <c>UiShadows</c>.</summary>
    public static class Shadows
    {
        public const double SmAlpha = 0.07;
        public const double SmOffsetY = 1;
        public const double SmBlur = 3;

        public const double MdAlpha = 0.08;
        public const double MdOffsetY = 4;
        public const double MdBlur = 12;

        public const double LgAlpha = 0.10;
        public const double LgOffsetY = 12;
        public const double LgBlur = 32;

        public const double XlAlpha = 0.14;
        public const double XlOffsetY = 24;
        public const double XlBlur = 60;
    }

    /// <summary>Warm Paper Light palette hex tokens.</summary>
    public static class WarmPaperLight
    {
        public const string SurfacePage = "#FBFAF7";
        public const string SurfaceSunk = "#F2EFE9";
        public const string SurfaceCard = "#FFFFFF";
        public const string SurfaceElevated = "#F5F3EE";
        public const string SurfaceInk = "#17140F";
        public const string SurfaceChrome = "#E6FFFFFF";
        public const string SurfaceTitleBarFocused = "#F2EFE9";
        public const string SurfaceTitleBarBlurred = "#FBFAF7";

        public const string InkStrong = "#17140F";
        public const string InkBody = "#2A251E";
        public const string InkMuted = "#7C7264";
        public const string InkSubtle = "#9C9182";
        public const string InkOnInk = "#FBFAF7";
        public const string InkOnAccent = "#FFFFFF";

        public const string BorderHairline = "#E4DFD5";
        public const string BorderInput = "#C2B9AB";
        public const string BorderStrong = "#17140F";
        public const string BorderSpecular = "#E4DFD5";
        public const string BorderChrome = "#E4DFD5";

        public const string AccentPrimary = "#1F5EFF";
        public const string AccentHover = "#1541C7";
        public const string AccentCopy = "#1F5EFF";
        public const string AccentTint = "#E7EEFF";
        public const string AccentRing = "#591F5EFF";

        public const string StatusDone = "#12A150";
        public const string StatusDoneBg = "#E1F6EA";
        public const string StatusWorking = "#E8A317";
        public const string StatusWorkingBg = "#FCF1DA";
        public const string StatusError = "#E0402F";
        public const string StatusErrorBg = "#FCE7E3";
        public const string StatusIdle = "#9C9182";
        public const string ChartContext = "#9C9182";
        public const string OverlayHover = "#0A17140F";
        public const string OverlaySelected = "#1217140F";
    }

    /// <summary>Warm Paper Dark palette hex tokens.</summary>
    public static class WarmPaperDark
    {
        public const string SurfacePage = "#17140F";
        public const string SurfaceSunk = "#110F0B";
        public const string SurfaceCard = "#2A251E";
        public const string SurfaceElevated = "#332D25";
        public const string SurfaceInk = "#110F0B";
        public const string SurfaceChrome = "#E62A251E";
        public const string SurfaceTitleBarFocused = "#332D25";
        public const string SurfaceTitleBarBlurred = "#2A251E";

        public const string InkStrong = "#FBFAF7";
        public const string InkBody = "#F0ECE4";
        public const string InkMuted = "#9C9182";
        public const string InkSubtle = "#7C7264";
        public const string InkOnInk = "#FBFAF7";
        public const string InkOnAccent = "#FFFFFF";

        public const string BorderHairline = "#423B31";
        public const string BorderInput = "#5E554A";
        public const string BorderStrong = "#F0ECE4";
        public const string BorderSpecular = "#14FFFFFF";
        public const string BorderChrome = "#423B31";

        public const string AccentPrimary = "#4B7DFF";
        public const string AccentHover = "#1F5EFF";
        public const string AccentCopy = "#FBFAF7";
        public const string AccentTint = "#294B7DFF";
        public const string AccentRing = "#734B7DFF";

        public const string StatusDone = "#8FE0AF";
        public const string StatusDoneBg = "#2912A150";
        public const string StatusWorking = "#F6D28A";
        public const string StatusWorkingBg = "#29E8A317";
        public const string StatusError = "#F3A99F";
        public const string StatusErrorBg = "#29E0402F";
        public const string StatusIdle = "#7C7264";
        public const string ChartContext = "#9C9182";
        public const string OverlayHover = "#14FBFAF7";
        public const string OverlaySelected = "#1FFBFAF7";
    }
}
