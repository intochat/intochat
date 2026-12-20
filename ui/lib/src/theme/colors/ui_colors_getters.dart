part of 'ui_colors.dart';

extension UiColorsComputed on UiColors {
  Color get accentCopy => _accentCopy ?? accent;

  Color get accentCopyHover => _accentCopyHover ?? accentHover;

  Color get focus => _focus ?? accent.withValues(alpha: 0.35);

  final Color done;
  final Color doneBg;
  final Color working;
  final Color workingBg;
  final Color error;
  final Color errorBg;

  final Color hairline;
  final Color borderStrong;
  final Color inputBorder;

  final Color? _userBubble;
  final Color? _userText;
  final Color? _assistant;
  final Color? _assistantText;
  final Color? _assistantBorder;
  final Color? _menuHover;

  Color get userBubble =>
      _userBubble ?? (isDark ? const Color(0xFF2A2A2C) : strong);
  Color get userText => _userText ?? (isDark ? const Color(0xFFFFFFFF) : page);
  Color get assistant => _assistant ?? surface;
  Color get assistantText => _assistantText ?? body;
  Color get assistantBorder => _assistantBorder ?? hairline;
  Color get menuHover => _menuHover ?? recessed;

  final double blurSigma;
  final double windowOpacity;
  final Color? _surfaceGlass;
  final Color? _surfaceGlassStrong;
  final Color? _specularBorder;
  final Color? _chrome;
  final Color? _chromeBorder;
  final Color? _titleBarFocused;
  final Color? _titleBarBlurred;
  final Color? _ambientGlow;
  final Color? _secondaryGlow;
  final Color? _chartContext;
  final Color? _idle;
  final Color? _needsYou;
  final Color? _needsYouBg;
  final Color? _hoverOverlay;
  final Color? _windowFocusHalo;
  final Color? _accentOnInk;
  final Color? _barHoverOverlay;

  bool get isGlass => blurSigma > 0 && windowOpacity < 0.99;
  Color get surfaceGlass => _surfaceGlass ?? elevated;
  Color get surfaceGlassStrong => _surfaceGlassStrong ?? surface;
  Color get specularBorder => _specularBorder ?? hairline;
  Color get chrome => _chrome ?? _surfaceGlassStrong ?? elevated;
  Color get chromeBorder => _chromeBorder ?? hairline;
  Color get titleBarFocused => _titleBarFocused ?? elevated;
  Color get titleBarBlurred => _titleBarBlurred ?? recessed;
  Color get ambientGlow => _ambientGlow ?? accent;
  Color get secondaryGlow => _secondaryGlow ?? done;
  Color get chartContext => _chartContext ?? subtle;

  Color get surfacePage => page;
  Color get surfaceSunk => recessed;
  Color get surfaceCard => surface;
  Color get surfaceInk => ink;
  Color get surfaceElevated => elevated;

  Color get textStrong => strong;
  Color get textBody => body;
  Color get textMuted => muted;
  Color get textSubtle => subtle;

  Color get borderHairline => hairline;
  Color get borderInput => inputBorder;
  Color get ring => focus;

  Color get idle => _idle ?? subtle;
  Color get needsYou => _needsYou ?? accent;
  Color get needsYouBg => _needsYouBg ?? accentTint;
  Color get accentOnInk =>
      _accentOnInk ??
      (isDark ? const Color(0xFF82A6FF) : const Color(0xFF8FB0FF));
  Color get windowFocusHalo =>
      _windowFocusHalo ?? accent.withValues(alpha: 0.14);
  Color get bubbleMine => userBubble;
  Color get onBubbleMine => userText;
  Color get scrim => isDark ? const Color(0x80110F0B) : const Color(0x4717140F);

  Color get cardSpecularTop =>
      isDark ? const Color(0x0FFFFFFF) : const Color(0x99FFFFFF);
  Color get cardSpecularBottom => const Color(0x00FFFFFF);
  Color get acrylicSpecularTop =>
      isDark ? const Color(0x14FFFFFF) : const Color(0xB3FFFFFF);
  Color get mixElevatedShadow =>
      isDark ? const Color(0x59000000) : const Color(0x1417140F);
  Color get mixCardShadow =>
      isDark ? const Color(0x33000000) : const Color(0x0D17140F);

  Color get hoverOverlay =>
      _hoverOverlay ??
      (isDark ? const Color(0x14FBFAF7) : const Color(0x0A17140F));
  Color get hoverFill => hoverOverlay;
  Color get barHoverOverlay =>
      _barHoverOverlay ??
      (isDark ? const Color(0x1AFBFAF7) : const Color(0x0F17140F));
  Color get overlayBarHover => barHoverOverlay;
  Color get selectedOverlay =>
      isDark ? const Color(0x1FFBFAF7) : const Color(0x1217140F);

  Color get desktopCream =>
      isDark ? const Color(0xFF1D1914) : const Color(0xFFF2EFE9);
  Color get desktopSand =>
      isDark ? const Color(0xFF231E17) : const Color(0xFFE6DFD2);
  Color get desktopPeat =>
      isDark ? const Color(0xFF17120E) : const Color(0xFF3B3228);
  Color get desktopInk =>
      isDark ? const Color(0xFF0D0B08) : const Color(0xFF2A251E);

  Color desktopTone(DesktopTone tone) => switch (tone) {
    DesktopTone.cream => desktopCream,
    DesktopTone.sand => desktopSand,
    DesktopTone.peat => desktopPeat,
    DesktopTone.ink => desktopInk,
  };

  Brightness get brightness =>
      page.computeLuminance() < 0.5 ? Brightness.dark : Brightness.light;

}
