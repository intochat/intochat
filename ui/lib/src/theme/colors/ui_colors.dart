// ignore_for_file: prefer_initializing_formals

import 'dart:ui' show lerpDouble;

import 'package:flutter/material.dart';

import '../tokens/ui_tokens.dart';

part 'warm_paper_palette.dart';
part 'preset_palettes.dart';
part 'preset_palettes_extra.dart';
part 'ui_colors_getters.dart';
part 'ui_colors_ops.dart';

final class UiColors extends ThemeExtension<UiColors> {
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

  bool get isDark => brightness == Brightness.dark;

  static UiColors of(BuildContext context) {
    final theme = Theme.of(context);
    final ext = theme.extension<UiColors>();
    if (ext != null) return ext;
    return theme.brightness == Brightness.dark ? intochatDark : intochatLight;
  }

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

  static const intochatLight = _WarmPaperPalettes.intochatLight;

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
  UiColors lerp(ThemeExtension<UiColors>? other, double t) => _lerp(other, t);

  @override
  bool operator ==(Object other) => _equals(other);

  @override
  int get hashCode => _hash;
}
