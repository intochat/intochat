part of 'mix_tokens.dart';

final class UiThemeSeeds {
  const UiThemeSeeds({
    required this.accent,
    this.preset = IcStylePreset.warmPaper,
    this.brightness = Brightness.light,
    this.density = UiDensity.comfortable,
    this.radiusScale = UiRadiusScale.fluent,
    this.motion = UiMotionMode.spring,
  });

  factory UiThemeSeeds.forPreset(
    IcStylePreset preset, {
    Brightness brightness = Brightness.dark,
    Color? accent,
    UiDensity density = UiDensity.comfortable,
    UiRadiusScale radiusScale = UiRadiusScale.fluent,
    UiMotionMode motion = UiMotionMode.spring,
  }) {
    final base = UiColors.forPreset(
      preset,
      dark: brightness == Brightness.dark,
    );
    return UiThemeSeeds(
      preset: preset,
      accent: accent ?? base.accent,
      brightness: brightness,
      density: density,
      radiusScale: radiusScale,
      motion: motion,
    );
  }

  factory UiThemeSeeds.fromStoredTheme(
    String? stored, {
    required Brightness brightness,
    UiDensity density = UiDensity.comfortable,
    UiRadiusScale radiusScale = UiRadiusScale.fluent,
    UiMotionMode motion = UiMotionMode.spring,
  }) {
    final base = UiColors.forStoredTheme(stored, brightness: brightness);
    return UiThemeSeeds(
      preset: base.preset,
      accent: base.accent,
      brightness: base.brightness,
      density: density,
      radiusScale: radiusScale,
      motion: motion,
    );
  }

  final IcStylePreset preset;
  final Color accent;
  final Brightness brightness;
  final UiDensity density;
  final UiRadiusScale radiusScale;
  final UiMotionMode motion;

  static const warmPaper = UiThemeSeeds(
    preset: IcStylePreset.warmPaper,
    accent: Color(0xFF1F5EFF),
    brightness: Brightness.light,
    density: UiDensity.comfortable,
    radiusScale: UiRadiusScale.fluent,
    motion: UiMotionMode.spring,
  );

  static const warmDark = UiThemeSeeds(
    preset: IcStylePreset.warmPaper,
    accent: Color(0xFF4B7DFF),
    brightness: Brightness.dark,
    density: UiDensity.comfortable,
    radiusScale: UiRadiusScale.fluent,
    motion: UiMotionMode.spring,
  );

  static const fluentBlue = UiThemeSeeds(
    preset: IcStylePreset.fluentAcrylic,
    accent: Color(0xFF0078D4),
    brightness: Brightness.light,
    density: UiDensity.comfortable,
    radiusScale: UiRadiusScale.fluent,
    motion: UiMotionMode.snappy,
  );

  static const emeraldStudio = UiThemeSeeds(
    preset: IcStylePreset.cyberSynaptic,
    accent: Color(0xFF10B981),
    brightness: Brightness.dark,
    density: UiDensity.comfortable,
    radiusScale: UiRadiusScale.fluent,
    motion: UiMotionMode.spring,
  );

  static const compactPro = UiThemeSeeds(
    preset: IcStylePreset.linearCarbon,
    accent: Color(0xFFC96442),
    brightness: Brightness.dark,
    density: UiDensity.compact,
    radiusScale: UiRadiusScale.sharp,
    motion: UiMotionMode.snappy,
  );

  static const List<({String label, UiThemeSeeds seeds})> presets = [
    (label: 'Warm Paper', seeds: warmPaper),
    (label: 'Warm Dark', seeds: warmDark),
    (label: 'Fluent Blue', seeds: fluentBlue),
    (label: 'Emerald', seeds: emeraldStudio),
    (label: 'Compact Pro', seeds: compactPro),
  ];

  UiColors get _baseColors =>
      UiColors.forPreset(preset, dark: brightness == Brightness.dark);

  Color get onAccent {
    final base = _baseColors;
    return accent.toARGB32() == base.accent.toARGB32()
        ? base.onAccent
        : deriveOnAccent(accent);
  }

  double get accentContrastRatio => contrastRatio(accent, onAccent);

  String get accentContrastGrade => wcagContrastGrade(accentContrastRatio);

  UiThemeSeeds copyWith({
    IcStylePreset? preset,
    Color? accent,
    Brightness? brightness,
    UiDensity? density,
    UiRadiusScale? radiusScale,
    UiMotionMode? motion,
  }) => UiThemeSeeds(
    preset: preset ?? this.preset,
    accent: accent ?? this.accent,
    brightness: brightness ?? this.brightness,
    density: density ?? this.density,
    radiusScale: radiusScale ?? this.radiusScale,
    motion: motion ?? this.motion,
  );

  UiColors toUiColors() {
    final base = _baseColors;
    if (accent.toARGB32() == base.accent.toARGB32()) {
      return base;
    }

    final isDark = brightness == Brightness.dark;
    final hsl = HSLColor.fromColor(accent);
    final hoverLightness = isDark
        ? (hsl.lightness + 0.08).clamp(0.0, 1.0)
        : (hsl.lightness - 0.09).clamp(0.0, 1.0);
    final accentHover = hsl.withLightness(hoverLightness).toColor();
    final accentTint = isDark
        ? accent.withValues(alpha: 0.18)
        : Color.lerp(Colors.white, accent, 0.12)!;
    final accentBorder = accent.withValues(alpha: isDark ? 0.45 : 0.35);
    final derivedOnAccent = deriveOnAccent(accent);

    return base.copyWith(
      accent: accent,
      accentHover: accentHover,
      accentTint: accentTint,
      accentBorder: accentBorder,
      onAccent: derivedOnAccent,
      accentCopy: isDark ? Color.lerp(Colors.white, accent, 0.35)! : accent,
      accentCopyHover: accentHover,
      focus: accentBorder,
      ambientGlow: accent,
      needsYou: accent,
      needsYouBg: accentTint,
    );
  }

  UiTokens toUiTokens() {
    final base = UiTokens.forDensity(density);
    if (radiusScale == UiRadiusScale.fluent &&
        motion == UiMotionMode.spring &&
        density == UiDensity.comfortable) {
      return base;
    }
    final d = density.factor;
    final r = radiusScale.factor;
    final m = motion.durationFactor;

    double sp(double value) => (value * d).roundToDouble();
    double rad(double value) =>
        r == 1.0 ? value : (value * r).clamp(2.0, 28.0).roundToDouble();
    Duration dur(Duration value) => m == 1.0
        ? value
        : m == 0.0
        ? Duration.zero
        : Duration(milliseconds: (value.inMilliseconds * m).round());

    return base.copyWith(
      p4: sp(UiTokens.defaults.p4),
      p6: sp(UiTokens.defaults.p6),
      p8: sp(UiTokens.defaults.p8),
      p10: sp(UiTokens.defaults.p10),
      p12: sp(UiTokens.defaults.p12),
      p14: sp(UiTokens.defaults.p14),
      p16: sp(UiTokens.defaults.p16),
      p18: sp(UiTokens.defaults.p18),
      p20: sp(UiTokens.defaults.p20),
      p24: sp(UiTokens.defaults.p24),
      spaceSmall: base.spaceSmall,
      spaceMedium: base.spaceMedium,
      spaceLarge: base.spaceLarge,
      bar: rad(base.bar),
      xs: rad(base.xs),
      sm: rad(base.sm),
      button: rad(base.button),
      input: rad(base.input),
      card: rad(base.card),
      window: rad(base.window),
      panel: rad(base.panel),
      bubble: rad(base.bubble),
      controlRadius: rad(base.controlRadius),
      surfaceRadius: rad(base.surfaceRadius),
      radiusSmall: rad(base.radiusSmall),
      fieldRadius: rad(base.fieldRadius),
      panelRadius: rad(base.panelRadius),
      modalRadius: rad(base.modalRadius),
      fast: dur(base.fast),
      base: dur(base.base),
      slow: dur(base.slow),
      quick: dur(base.quick),
      standard: dur(base.standard),
    );
  }

  Map<MixToken<Object?>, Object> toMixTokens() {
    final c = toUiColors();
    final t = toUiTokens();
    return <MixToken<Object?>, Object>{
      UiMixTokens.accent: c.accent,
      UiMixTokens.accentHover: c.accentHover,
      UiMixTokens.accentTint: c.accentTint,
      UiMixTokens.accentCopy: c.accentCopy,
      UiMixTokens.onAccent: c.onAccent,
      UiMixTokens.focus: c.focus,
      UiMixTokens.page: c.page,
      UiMixTokens.elevated: c.elevated,
      UiMixTokens.surface: c.surface,
      UiMixTokens.recessed: c.recessed,
      UiMixTokens.strong: c.strong,
      UiMixTokens.body: c.body,
      UiMixTokens.muted: c.muted,
      UiMixTokens.subtle: c.subtle,
      UiMixTokens.ink: c.ink,
      UiMixTokens.onInk: c.onInk,
      UiMixTokens.hairline: c.hairline,
      UiMixTokens.borderInput: c.inputBorder,
      UiMixTokens.borderStrong: c.borderStrong,
      UiMixTokens.hoverOverlay: c.hoverOverlay,
      UiMixTokens.selectedOverlay: c.selectedOverlay,
      UiMixTokens.done: c.done,
      UiMixTokens.doneBg: c.doneBg,
      UiMixTokens.working: c.working,
      UiMixTokens.workingBg: c.workingBg,
      UiMixTokens.error: c.error,
      UiMixTokens.errorBg: c.errorBg,
      UiMixTokens.spaceSmall: t.spaceSmall,
      UiMixTokens.spaceMedium: t.spaceMedium,
      UiMixTokens.spaceLarge: t.spaceLarge,
      UiMixTokens.controlHeightSm: t.buttonSmallHeight,
      UiMixTokens.controlHeightMd: t.buttonHeight,
      UiMixTokens.controlHeightLg: t.buttonLargeHeight,
      UiMixTokens.iconButtonMd: t.iconButtonSize,
      UiMixTokens.iconButtonSm: t.iconButtonSmallSize,
      UiMixTokens.rowHeight: t.rowHeight,
      UiMixTokens.rowTableHeight: t.rowTableHeight,
      UiMixTokens.controlPadXSm: t.controlPadXSm,
      UiMixTokens.controlPadXMd: t.controlPadXMd,
      UiMixTokens.cardPad: t.cardPad,
      UiMixTokens.sheetPad: t.sheetPad,
      UiMixTokens.smallRadius: Radius.circular(t.radiusSmall),
      UiMixTokens.controlRadius: Radius.circular(t.controlRadius),
      UiMixTokens.fieldRadius: Radius.circular(t.fieldRadius),
      UiMixTokens.cardRadius: Radius.circular(t.card),
      UiMixTokens.surfaceRadius: Radius.circular(t.surfaceRadius),
      UiMixTokens.pillRadius: Radius.circular(t.pill),
      UiMixTokens.fastDuration: t.fast,
      UiMixTokens.baseDuration: t.base,
      UiMixTokens.slowDuration: t.slow,
    };
  }

  ThemeData toThemeData() =>
      UiTheme.fromColors(toUiColors(), tokens: toUiTokens());

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is UiThemeSeeds &&
          other.preset == preset &&
          other.accent == accent &&
          other.brightness == brightness &&
          other.density == density &&
          other.radiusScale == radiusScale &&
          other.motion == motion;

  @override
  int get hashCode =>
      Object.hash(preset, accent, brightness, density, radiusScale, motion);
}

