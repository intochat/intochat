import 'package:flutter/material.dart';

import '../../ui_kit/tokens/ic_theme.dart';
import '../colors/ui_colors.dart';
import '../tokens/ui_shadows.dart';
import '../tokens/ui_tokens.dart';
import '../tokens/ui_type.dart';
import 'mix_tokens.dart' show UiThemeSeeds;

export '../tokens/ui_type.dart';

abstract final class UiTheme {
  static const palettes = [
    'warm-paper',
    'intochat',
    'fluent-acrylic',
    'spatial-glass',
    'cyber-synaptic',
    'fluent-warm-mica',
    'linear-carbon',
    'nordic-tactical',
  ];

  /// Normalizes a stored theme preference into a canonical preset wire ID,
  /// mapping legacy v1 names (`midnight` / `paper` -> `warm-paper`,
  /// `lumen` -> `cyber-synaptic`) strictly at preference ingress.
  static String paletteName(String? stored) => switch (stored) {
    'intochat' => 'intochat',
    'warm-paper' || 'dark' || 'midnight' || 'light' || 'paper' => 'warm-paper',
    'lumen' || 'cyber-synaptic' => 'cyber-synaptic',
    'fluent-acrylic' => 'fluent-acrylic',
    'spatial-glass' => 'spatial-glass',
    'fluent-warm-mica' => 'fluent-warm-mica',
    'linear-carbon' => 'linear-carbon',
    'nordic-tactical' => 'nordic-tactical',
    _ => 'warm-paper',
  };

  static ThemeMode modeFor(String? stored) => switch (stored) {
    'light' || 'paper' => ThemeMode.light,
    'dark' || 'midnight' || 'lumen' => ThemeMode.dark,
    _ => switch (paletteName(stored)) {
      'warm-paper' || 'intochat' => ThemeMode.system,
      _ => ThemeMode.dark,
    },
  };

  /// Light theme for a stored palette, built directly from its [UiColors]
  /// palette so every preset renders its exact identity colors.
  static ThemeData light(
    String? stored, {
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    UiColors.forStoredTheme(stored, brightness: Brightness.light),
    density: density,
  );

  /// Dark theme for a stored palette, built directly from its [UiColors]
  /// palette.
  static ThemeData dark(
    String? stored, {
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    UiColors.forStoredTheme(stored, brightness: Brightness.dark),
    density: density,
  );

  /// Builds a complete Material 3 [ThemeData] directly from a [UiColors]
  /// palette and [UiTokens] scale (or [density] preset when [tokens] is omitted).
  static ThemeData fromColors(
    UiColors c, {
    UiTokens? tokens,
    UiDensity density = UiDensity.comfortable,
  }) {
    final resolvedTokens = tokens ?? UiTokens.forDensity(density);
    final brightness = c.brightness;
    final scheme = ColorScheme(
      brightness: brightness,
      primary: c.accent,
      onPrimary: c.onAccent,
      primaryContainer: c.accentTint,
      onPrimaryContainer: c.strong,
      secondary: c.accent,
      onSecondary: c.onAccent,
      error: c.error,
      onError: c.onAccent,
      errorContainer: c.errorBg,
      onErrorContainer: c.error,
      surface: c.surface,
      onSurface: c.body,
      onSurfaceVariant: c.muted,
      surfaceContainerLowest: c.surface,
      surfaceContainerLow: c.chrome,
      surfaceContainer: c.recessed,
      surfaceContainerHigh: c.elevated,
      surfaceContainerHighest: c.recessed,
      outline: c.inputBorder,
      outlineVariant: c.hairline,
    );
    final base = ThemeData(
      useMaterial3: true,
      brightness: brightness,
      fontFamily: UiType.sans,
    ).textTheme.apply(bodyColor: c.body, displayColor: c.strong);
    TextStyle? head(TextStyle? t) =>
        t == null ? null : UiType.intochatHeading(t);
    TextStyle? w(TextStyle? t) => t == null ? null : UiType.withWeightAxis(t);
    final textTheme = TextTheme(
      displayLarge: w(head(base.displayLarge)),
      displayMedium: w(head(base.displayMedium)),
      displaySmall: w(head(base.displaySmall)),
      headlineLarge: w(head(base.headlineLarge)),
      headlineMedium: w(head(base.headlineMedium)),
      headlineSmall: w(head(base.headlineSmall)),
      titleLarge: w(head(base.titleLarge)),
      titleMedium: w(base.titleMedium),
      titleSmall: w(base.titleSmall),
      bodyLarge: w(base.bodyLarge?.copyWith(fontSize: 15, height: 1.5)),
      bodyMedium: w(base.bodyMedium?.copyWith(fontSize: 14, height: 1.5)),
      bodySmall: w(base.bodySmall),
      labelLarge: w(base.labelLarge),
      labelMedium: w(base.labelMedium),
      labelSmall: w(base.labelSmall),
    );
    final border = OutlineInputBorder(
      borderRadius: BorderRadius.circular(resolvedTokens.input),
      borderSide: BorderSide(color: c.inputBorder),
    );
    return ThemeData(
      useMaterial3: true,
      brightness: brightness,
      extensions: [resolvedTokens, c, IcTheme.fromLegacy(c, resolvedTokens)],
      colorScheme: scheme,
      fontFamily: UiType.sans,
      scaffoldBackgroundColor: c.page,
      canvasColor: c.page,
      dividerColor: c.hairline,
      textTheme: textTheme,
      appBarTheme: AppBarTheme(
        backgroundColor: c.page,
        foregroundColor: c.strong,
        surfaceTintColor: Colors.transparent,
        elevation: 0,
        scrolledUnderElevation: 0,
        shape: Border(bottom: BorderSide(color: c.hairline)),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          minimumSize: Size(
            resolvedTokens.buttonHeight,
            resolvedTokens.buttonHeight,
          ),
          padding: EdgeInsets.symmetric(
            horizontal: resolvedTokens.controlPadXMd,
            vertical: 8,
          ),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(resolvedTokens.button),
          ),
          textStyle: const TextStyle(
            fontFamily: UiType.sans,
            fontFamilyFallback: UiType.bodyFallback,
            fontSize: 13,
            fontWeight: FontWeight.w600,
          ),
        ),
      ),
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          minimumSize: Size(
            resolvedTokens.buttonHeight,
            resolvedTokens.buttonHeight,
          ),
          padding: EdgeInsets.symmetric(
            horizontal: resolvedTokens.controlPadXMd,
            vertical: 8,
          ),
          backgroundColor: c.surface,
          foregroundColor: c.strong,
          side: BorderSide(color: c.inputBorder),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(resolvedTokens.button),
          ),
          textStyle: const TextStyle(
            fontFamily: UiType.sans,
            fontFamilyFallback: UiType.bodyFallback,
            fontSize: 13,
            fontWeight: FontWeight.w600,
          ),
        ),
      ),
      cardTheme: CardThemeData(
        color: c.surface,
        surfaceTintColor: Colors.transparent,
        elevation: 0,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(resolvedTokens.card),
          side: BorderSide(color: c.hairline),
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: c.surface,
        contentPadding: EdgeInsets.symmetric(
          horizontal: resolvedTokens.controlPadXMd,
          vertical: 8,
        ),
        border: border,
        enabledBorder: border,
        focusedBorder: border.copyWith(
          borderSide: BorderSide(color: c.accent, width: 2),
        ),
      ),
      dialogTheme: DialogThemeData(
        backgroundColor: c.surface,
        surfaceTintColor: Colors.transparent,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(resolvedTokens.card),
          side: BorderSide(color: c.hairline),
        ),
      ),
      tooltipTheme: TooltipThemeData(
        waitDuration: resolvedTokens.hintDelay,
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        decoration: BoxDecoration(
          color: c.isDark ? c.surface : c.ink,
          borderRadius: BorderRadius.circular(resolvedTokens.xs),
          border: c.isDark ? Border.all(color: c.hairline) : null,
          boxShadow: UiShadows.sm(c.ink),
        ),
        textStyle: TextStyle(
          fontFamily: UiType.sans,
          fontFamilyFallback: UiType.bodyFallback,
          color: c.isDark ? c.strong : c.onInk,
          fontSize: 12,
          fontWeight: FontWeight.w500,
        ),
      ),
    );
  }

  /// IntoChat (Warm Ink & Paper) theme.
  static ThemeData intochat(
    Brightness brightness, {
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    brightness == Brightness.dark
        ? UiColors.intochatDark
        : UiColors.intochatLight,
    density: density,
  );

  /// Canonical theme for one of the 7 OS [IcStylePreset] identities.
  static ThemeData forPreset(
    IcStylePreset preset, {
    Brightness brightness = Brightness.dark,
    UiTokens? tokens,
    UiDensity density = UiDensity.comfortable,
  }) => fromColors(
    UiColors.forPreset(preset, dark: brightness == Brightness.dark),
    tokens: tokens,
    density: density,
  );

  static ThemeData baseLight() => fromColors(UiColors.intochatLight);
}

/// Installs the transparent Material surface foundation below MaterialApp.
final class UiThemeScope extends StatelessWidget {
  const UiThemeScope({super.key, required this.child, this.brightness});

  final Widget child;
  final Brightness? brightness;

  @override
  Widget build(BuildContext context) {
    return Material(type: MaterialType.transparency, child: child);
  }
}

/// Inherited controller allowing any desktop button, settings panel, or
/// studio widget to inspect and live-morph the active [UiThemeSeeds] across
/// the entire Desktop OS shell in real time.
class UiThemeSeedsController extends InheritedWidget {
  const UiThemeSeedsController({
    super.key,
    required this.seeds,
    required this.setSeeds,
    required this.resetSeeds,
    required super.child,
  });

  final UiThemeSeeds seeds;
  final ValueChanged<UiThemeSeeds> setSeeds;
  final VoidCallback resetSeeds;

  static UiThemeSeedsController? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<UiThemeSeedsController>();

  static UiThemeSeedsController of(BuildContext context) {
    final controller = maybeOf(context);
    assert(
      controller != null,
      'No UiThemeSeedsController found in widget tree.',
    );
    return controller!;
  }

  @override
  bool updateShouldNotify(UiThemeSeedsController oldWidget) =>
      seeds != oldWidget.seeds;
}
