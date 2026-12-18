// ignore_for_file: prefer_initializing_formals

import 'dart:ui' show lerpDouble;

import 'package:flutter/material.dart';

import '../tokens/ui_tokens.dart';

part 'warm_paper_palette.dart';
part 'preset_palettes.dart';

/// Semantic colour tokens carried on [ThemeData.extensions].
///
/// Single authoritative palette registry for all 7 OS UI Identities
/// (`fluent-acrylic`, `spatial-glass`, `cyber-synaptic`, `warm-paper`,
/// `fluent-warm-mica`, `linear-carbon`, `nordic-tactical`).
final class UiColors extends ThemeExtension<UiColors> {
  /// Nothing drawn: the fill of a row that is neither hovered nor selected.
  static const transparent = Color(0x00000000);

  const UiColors({
    required this.page,
    required this.elevated,
    required this.surface,
    required this.recessed,
    required this.ink,
    required this.strong,
    required this.body,
    required this.muted,
    required this.subtle,
    required this.onInk,
    required this.accent,
    required this.accentHover,
    required this.accentTint,
    required this.accentBorder,
    required this.onAccent,
    Color? accentCopy,
    Color? accentCopyHover,
    Color? focus,
    required this.done,
    required this.doneBg,
    required this.working,
    required this.workingBg,
    required this.error,
    required this.errorBg,
    required this.hairline,
    required this.borderStrong,
    required this.inputBorder,
    Color? userBubble,
    Color? userText,
    Color? assistant,
    Color? assistantText,
    Color? assistantBorder,
    Color? menuHover,
    this.preset = IcStylePreset.warmPaper,
    this.blurSigma = 0.0,
    this.windowOpacity = 1.0,
    Color? surfaceGlass,
    Color? surfaceGlassStrong,
    Color? specularBorder,
    Color? chrome,
    Color? chromeBorder,
    Color? titleBarFocused,
    Color? titleBarBlurred,
    Color? ambientGlow,
    Color? secondaryGlow,
    Color? chartContext,
    Color? idle,
    Color? needsYou,
    Color? needsYouBg,
    Color? hoverOverlay,
    Color? windowFocusHalo,
    Color? accentOnInk,
    Color? barHoverOverlay,
  }) : _accentCopy = accentCopy,
       _accentCopyHover = accentCopyHover,
       _focus = focus,
       _userBubble = userBubble,
       _userText = userText,
       _assistant = assistant,
       _assistantText = assistantText,
       _assistantBorder = assistantBorder,
       _menuHover = menuHover,
       _surfaceGlass = surfaceGlass,
       _surfaceGlassStrong = surfaceGlassStrong,
       _specularBorder = specularBorder,
       _chrome = chrome,
       _chromeBorder = chromeBorder,
       _titleBarFocused = titleBarFocused,
       _titleBarBlurred = titleBarBlurred,
       _ambientGlow = ambientGlow,
       _secondaryGlow = secondaryGlow,
       _chartContext = chartContext,
       _idle = idle,
       _needsYou = needsYou,
       _needsYouBg = needsYouBg,
       _hoverOverlay = hoverOverlay,
       _windowFocusHalo = windowFocusHalo,
       _accentOnInk = accentOnInk,
       _barHoverOverlay = barHoverOverlay;

  final IcStylePreset preset;
  final Color page;
  final Color elevated;
  final Color surface;
  final Color recessed;
  final Color ink;

  final Color strong;
  final Color body;
  final Color muted;
  final Color subtle;
  final Color onInk;

  final Color accent;
  final Color accentHover;
  final Color accentTint;
  final Color accentBorder;
  final Color onAccent;
  final Color? _accentCopy;
  final Color? _accentCopyHover;
  final Color? _focus;

  /// Text-contrast accent (`--color-accent-text`). Defaults to [accent].
  Color get accentCopy => _accentCopy ?? accent;

  /// Hover partner for [accentCopy]. Defaults to [accentHover].
  Color get accentCopyHover => _accentCopyHover ?? accentHover;

  /// Translucent focus ring fill (`--color-accent-focus`).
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
  Color get userText =>
      _userText ?? (isDark ? const Color(0xFFFFFFFF) : page);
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

  // --- Authoritative DESIGN.md §2 canonical token aliases & status/overlay pairs ---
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

  /// Top-edge specular sheen stops & card/elevated Mix shadows so primitives
  /// and nodes never need literal `Color(0x...)` values outside `src/theme/`.
  Color get cardSpecularTop =>
      isDark ? const Color(0x0FFFFFFF) : const Color(0x99FFFFFF);
  Color get cardSpecularBottom => const Color(0x00FFFFFF);
  Color get acrylicSpecularTop =>
      isDark ? const Color(0x14FFFFFF) : const Color(0xB3FFFFFF);
  Color get mixElevatedShadow =>
      isDark ? const Color(0x59000000) : const Color(0x1417140F);
  Color get mixCardShadow =>
      isDark ? const Color(0x33000000) : const Color(0x0D17140F);

  /// Overlay hover & selection fills (`DESIGN.md` §2.8).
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

  /// Desktop background tones (`DESIGN.md` §2.7).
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

  /// Inferred brightness from [page] luminance.
  Brightness get brightness =>
      page.computeLuminance() < 0.5 ? Brightness.dark : Brightness.light;

  bool get isDark => brightness == Brightness.dark;

  static UiColors of(BuildContext context) {
    final theme = Theme.of(context);
    final ext = theme.extension<UiColors>();
    if (ext != null) return ext;
    return theme.brightness == Brightness.dark ? intochatDark : intochatLight;
  }

  /// Resolves the canonical palette for an [IcStylePreset] in light or dark mode.
  static UiColors forPreset(
    IcStylePreset preset, {
    bool dark = true,
  }) => switch (preset) {
    IcStylePreset.fluentAcrylic =>
      dark ? fluentAcrylicDark : fluentAcrylicLight,
    IcStylePreset.spatialGlass => dark ? spatialGlassDark : spatialGlassLight,
    IcStylePreset.cyberSynaptic =>
      dark ? cyberSynapticDark : cyberSynapticLight,
    IcStylePreset.warmPaper => dark ? warmPaperDark : warmPaperLight,
    IcStylePreset.fluentWarmMica =>
      dark ? fluentWarmMicaDark : fluentWarmMicaLight,
    IcStylePreset.linearCarbon => dark ? linearCarbonDark : linearCarbonLight,
    IcStylePreset.nordicTactical =>
      dark ? nordicTacticalDark : nordicTacticalLight,
  };

  /// Resolves a stored theme preference string (including legacy v1 names
  /// mapped strictly at preference ingress) into its canonical [UiColors]
  /// palette for [brightness].
  static UiColors forStoredTheme(
    String? stored, {
    required Brightness brightness,
  }) {
    final dark = brightness == Brightness.dark;
    return switch (stored) {
      'fluent-acrylic' => dark ? fluentAcrylicDark : fluentAcrylicLight,
      'spatial-glass' => dark ? spatialGlassDark : spatialGlassLight,
      'cyber-synaptic' => dark ? cyberSynapticDark : cyberSynapticLight,
      'warm-paper' || 'intochat' => dark ? warmPaperDark : warmPaperLight,
      'fluent-warm-mica' => dark ? fluentWarmMicaDark : fluentWarmMicaLight,
      'linear-carbon' => dark ? linearCarbonDark : linearCarbonLight,
      'nordic-tactical' => dark ? nordicTacticalDark : nordicTacticalLight,
      'lumen' => cyberSynapticDark,
      'dark' || 'midnight' => warmPaperDark,
      'light' || 'paper' => warmPaperLight,
      _ => dark ? warmPaperDark : warmPaperLight,
    };
  }

  /// Warm Paper Light (Figma / FigCraft IcSemantic · WarmPaperLight).
  static const intochatLight = _WarmPaperPalettes.intochatLight;

  /// Warm Paper Dark (IcSemantic · WarmPaperDark — DESIGN.md §2.1).
  static const intochatDark = _WarmPaperPalettes.intochatDark;

  static const warmPaperLight = _WarmPaperPalettes.warmPaperLight;
  static const warmPaperDark = _WarmPaperPalettes.warmPaperDark;
  static const fluentAcrylicDark = _PresetPalettes.fluentAcrylicDark;
  static const fluentAcrylicLight = _PresetPalettes.fluentAcrylicLight;
  static const spatialGlassDark = _PresetPalettes.spatialGlassDark;
  static const spatialGlassLight = _PresetPalettes.spatialGlassLight;
  static const cyberSynapticDark = _PresetPalettes.cyberSynapticDark;
  static const cyberSynapticLight = _PresetPalettes.cyberSynapticLight;
  static const fluentWarmMicaDark = _PresetPalettes.fluentWarmMicaDark;
  static const fluentWarmMicaLight = _PresetPalettes.fluentWarmMicaLight;
  static const linearCarbonDark = _PresetPalettes.linearCarbonDark;
  static const linearCarbonLight = _PresetPalettes.linearCarbonLight;
  static const nordicTacticalDark = _PresetPalettes.nordicTacticalDark;
  static const nordicTacticalLight = _PresetPalettes.nordicTacticalLight;
  @override
  UiColors copyWith({
    IcStylePreset? preset,
    Color? page,
    Color? elevated,
    Color? surface,
    Color? recessed,
    Color? ink,
    Color? strong,
    Color? body,
    Color? muted,
    Color? subtle,
    Color? onInk,
    Color? accent,
    Color? accentHover,
    Color? accentTint,
    Color? accentBorder,
    Color? onAccent,
    Color? accentCopy,
    Color? accentCopyHover,
    Color? focus,
    Color? done,
    Color? doneBg,
    Color? working,
    Color? workingBg,
    Color? error,
    Color? errorBg,
    Color? hairline,
    Color? borderStrong,
    Color? inputBorder,
    Color? userBubble,
    Color? userText,
    Color? assistant,
    Color? assistantText,
    Color? assistantBorder,
    Color? menuHover,
    double? blurSigma,
    double? windowOpacity,
    Color? surfaceGlass,
    Color? surfaceGlassStrong,
    Color? specularBorder,
    Color? chrome,
    Color? chromeBorder,
    Color? titleBarFocused,
    Color? titleBarBlurred,
    Color? ambientGlow,
    Color? secondaryGlow,
    Color? chartContext,
    Color? idle,
    Color? needsYou,
    Color? needsYouBg,
    Color? hoverOverlay,
    Color? windowFocusHalo,
    Color? accentOnInk,
    Color? barHoverOverlay,
  }) => UiColors(
    preset: preset ?? this.preset,
    page: page ?? this.page,
    elevated: elevated ?? this.elevated,
    surface: surface ?? this.surface,
    recessed: recessed ?? this.recessed,
    ink: ink ?? this.ink,
    strong: strong ?? this.strong,
    body: body ?? this.body,
    muted: muted ?? this.muted,
    subtle: subtle ?? this.subtle,
    onInk: onInk ?? this.onInk,
    accent: accent ?? this.accent,
    accentHover: accentHover ?? this.accentHover,
    accentTint: accentTint ?? this.accentTint,
    accentBorder: accentBorder ?? this.accentBorder,
    onAccent: onAccent ?? this.onAccent,
    accentCopy: accentCopy ?? _accentCopy,
    accentCopyHover: accentCopyHover ?? _accentCopyHover,
    focus: focus ?? _focus,
    done: done ?? this.done,
    doneBg: doneBg ?? this.doneBg,
    working: working ?? this.working,
    workingBg: workingBg ?? this.workingBg,
    error: error ?? this.error,
    errorBg: errorBg ?? this.errorBg,
    hairline: hairline ?? this.hairline,
    borderStrong: borderStrong ?? this.borderStrong,
    inputBorder: inputBorder ?? this.inputBorder,
    userBubble: userBubble ?? _userBubble,
    userText: userText ?? _userText,
    assistant: assistant ?? _assistant,
    assistantText: assistantText ?? _assistantText,
    assistantBorder: assistantBorder ?? _assistantBorder,
    menuHover: menuHover ?? _menuHover,
    blurSigma: blurSigma ?? this.blurSigma,
    windowOpacity: windowOpacity ?? this.windowOpacity,
    surfaceGlass: surfaceGlass ?? _surfaceGlass,
    surfaceGlassStrong: surfaceGlassStrong ?? _surfaceGlassStrong,
    specularBorder: specularBorder ?? _specularBorder,
    chrome: chrome ?? _chrome,
    chromeBorder: chromeBorder ?? _chromeBorder,
    titleBarFocused: titleBarFocused ?? _titleBarFocused,
    titleBarBlurred: titleBarBlurred ?? _titleBarBlurred,
    ambientGlow: ambientGlow ?? _ambientGlow,
    secondaryGlow: secondaryGlow ?? _secondaryGlow,
    chartContext: chartContext ?? _chartContext,
    idle: idle ?? _idle,
    needsYou: needsYou ?? _needsYou,
    needsYouBg: needsYouBg ?? _needsYouBg,
    hoverOverlay: hoverOverlay ?? _hoverOverlay,
    windowFocusHalo: windowFocusHalo ?? _windowFocusHalo,
    accentOnInk: accentOnInk ?? _accentOnInk,
    barHoverOverlay: barHoverOverlay ?? _barHoverOverlay,
  );

  @override
  UiColors lerp(ThemeExtension<UiColors>? other, double t) {
    if (other is! UiColors) return this;
    Color c(Color a, Color b) => Color.lerp(a, b, t)!;
    return UiColors(
      preset: t < 0.5 ? preset : other.preset,
      page: c(page, other.page),
      elevated: c(elevated, other.elevated),
      surface: c(surface, other.surface),
      recessed: c(recessed, other.recessed),
      ink: c(ink, other.ink),
      strong: c(strong, other.strong),
      body: c(body, other.body),
      muted: c(muted, other.muted),
      subtle: c(subtle, other.subtle),
      onInk: c(onInk, other.onInk),
      accent: c(accent, other.accent),
      accentHover: c(accentHover, other.accentHover),
      accentTint: c(accentTint, other.accentTint),
      accentBorder: c(accentBorder, other.accentBorder),
      onAccent: c(onAccent, other.onAccent),
      accentCopy: c(accentCopy, other.accentCopy),
      accentCopyHover: c(accentCopyHover, other.accentCopyHover),
      focus: c(focus, other.focus),
      done: c(done, other.done),
      doneBg: c(doneBg, other.doneBg),
      working: c(working, other.working),
      workingBg: c(workingBg, other.workingBg),
      error: c(error, other.error),
      errorBg: c(errorBg, other.errorBg),
      hairline: c(hairline, other.hairline),
      borderStrong: c(borderStrong, other.borderStrong),
      inputBorder: c(inputBorder, other.inputBorder),
      userBubble: c(userBubble, other.userBubble),
      userText: c(userText, other.userText),
      assistant: c(assistant, other.assistant),
      assistantText: c(assistantText, other.assistantText),
      assistantBorder: c(assistantBorder, other.assistantBorder),
      menuHover: c(menuHover, other.menuHover),
      blurSigma: lerpDouble(blurSigma, other.blurSigma, t)!,
      windowOpacity: lerpDouble(windowOpacity, other.windowOpacity, t)!,
      surfaceGlass: c(surfaceGlass, other.surfaceGlass),
      surfaceGlassStrong: c(surfaceGlassStrong, other.surfaceGlassStrong),
      specularBorder: c(specularBorder, other.specularBorder),
      chrome: c(chrome, other.chrome),
      chromeBorder: c(chromeBorder, other.chromeBorder),
      titleBarFocused: c(titleBarFocused, other.titleBarFocused),
      titleBarBlurred: c(titleBarBlurred, other.titleBarBlurred),
      ambientGlow: c(ambientGlow, other.ambientGlow),
      secondaryGlow: c(secondaryGlow, other.secondaryGlow),
      chartContext: c(chartContext, other.chartContext),
      idle: c(idle, other.idle),
      needsYou: c(needsYou, other.needsYou),
      needsYouBg: c(needsYouBg, other.needsYouBg),
      hoverOverlay: c(hoverOverlay, other.hoverOverlay),
      windowFocusHalo: c(windowFocusHalo, other.windowFocusHalo),
      accentOnInk: c(accentOnInk, other.accentOnInk),
      barHoverOverlay: c(barHoverOverlay, other.barHoverOverlay),
    );
  }

  @override
  bool operator ==(Object other) =>
      other is UiColors &&
      other.preset == preset &&
      other.page == page &&
      other.elevated == elevated &&
      other.surface == surface &&
      other.recessed == recessed &&
      other.ink == ink &&
      other.strong == strong &&
      other.body == body &&
      other.muted == muted &&
      other.subtle == subtle &&
      other.onInk == onInk &&
      other.accent == accent &&
      other.accentHover == accentHover &&
      other.accentTint == accentTint &&
      other.accentBorder == accentBorder &&
      other.onAccent == onAccent &&
      other.accentCopy == accentCopy &&
      other.accentCopyHover == accentCopyHover &&
      other.focus == focus &&
      other.done == done &&
      other.doneBg == doneBg &&
      other.working == working &&
      other.workingBg == workingBg &&
      other.error == error &&
      other.errorBg == errorBg &&
      other.hairline == hairline &&
      other.borderStrong == borderStrong &&
      other.inputBorder == inputBorder &&
      other.userBubble == userBubble &&
      other.userText == userText &&
      other.assistant == assistant &&
      other.assistantText == assistantText &&
      other.assistantBorder == assistantBorder &&
      other.menuHover == menuHover &&
      other.blurSigma == blurSigma &&
      other.windowOpacity == windowOpacity &&
      other.surfaceGlass == surfaceGlass &&
      other.surfaceGlassStrong == surfaceGlassStrong &&
      other.specularBorder == specularBorder &&
      other.chrome == chrome &&
      other.chromeBorder == chromeBorder &&
      other.titleBarFocused == titleBarFocused &&
      other.titleBarBlurred == titleBarBlurred &&
      other.ambientGlow == ambientGlow &&
      other.secondaryGlow == secondaryGlow &&
      other.chartContext == chartContext;

  @override
  int get hashCode => Object.hashAll([
    preset,
    page,
    elevated,
    surface,
    recessed,
    ink,
    strong,
    body,
    muted,
    subtle,
    onInk,
    accent,
    accentHover,
    accentTint,
    accentBorder,
    onAccent,
    accentCopy,
    accentCopyHover,
    focus,
    done,
    doneBg,
    working,
    workingBg,
    error,
    errorBg,
    hairline,
    borderStrong,
    inputBorder,
    userBubble,
    userText,
    assistant,
    assistantText,
    assistantBorder,
    menuHover,
    blurSigma,
    windowOpacity,
    surfaceGlass,
    surfaceGlassStrong,
    specularBorder,
    chrome,
    chromeBorder,
    titleBarFocused,
    titleBarBlurred,
    ambientGlow,
    secondaryGlow,
    chartContext,
  ]);
}
